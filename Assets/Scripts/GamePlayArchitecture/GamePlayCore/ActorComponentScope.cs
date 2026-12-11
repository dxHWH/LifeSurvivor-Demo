using System;
using System.Collections.Generic;

namespace GamePlayArchitecture
{
    /// <summary>一次出生或一局所需的初始化数据；具体玩法扩展它，框架不依赖战斗系统。</summary>
    public abstract class ActorComponentContext
    {
    }

    public enum ActorComponentStopReason
    {
        ContextEnded,
        Reinitialized,
        Retired,
        Disabled,
        PoolReleased,
        Destroyed,
        StartFailed
    }

    /// <summary>ActorComponent 的内部适配口；生命周期顺序由 Scope 维护，技能不直接调用它。</summary>
    internal interface IActorComponentLifecycle
    {
        int InitializationOrder
        {
            get;
        }
        bool CanStart
        {
            get;
        }
        void Initialize();
        void Start(ActorComponentContext context);
        void Stop(ActorComponentStopReason reason);
        void PoolAcquire();
        void PoolRelease();
        void Destroy();
    }

    /// <summary>
    /// 管理所属 Actor 的组件集合，按依赖正序启动、逆序清理。
    /// 回调前先更新运行状态，使死亡和归还过程中再次调用 Stop 仍能完成清理。
    /// </summary>
    internal sealed class ActorComponentScope : IDisposable
    {
        private sealed class Entry
        {
            internal IActorComponentLifecycle Component;
            internal int Index;
            internal bool Initialized;
            internal bool Running;
            internal bool Acquired;
            internal bool Destroyed;
        }

        private readonly List<Entry> _entries = new List<Entry>();
        private readonly Action<Exception> _report;
        private ActorComponentContext _context;
        private bool _initializing;
        private bool _initializationFailed;
        private bool _starting;
        private bool _stopping;
        private bool _disposed;
        private bool _pooling;
        private bool _destroying;
        private bool _stoppingComponent;
        private int _version;

        internal bool IsStarting => _starting && !_stopping && !_disposed;

        internal ActorComponentScope(IEnumerable<IActorComponentLifecycle> components, Action<Exception> report)
        {
            _report = report ?? throw new ArgumentNullException(nameof(report));
            foreach (var component in components)
            {
                if (component == null)
                {
                    throw new ArgumentException("Actor 组件不能为空。", nameof(components));
                }

                if (_entries.Exists(entry => ReferenceEquals(entry.Component, component)))
                {
                    throw new ArgumentException("同一 Actor 组件不能重复登记。", nameof(components));
                }

                _entries.Add(new Entry
                {
                    Component = component,
                    Index = _entries.Count
                });
            }
            // 相同优先级保持 Inspector 中的顺序；依赖应使用明确的不同优先级。
            _entries.Sort((a, b) => a.Component.InitializationOrder != b.Component.InitializationOrder
                ? a.Component.InitializationOrder.CompareTo(b.Component.InitializationOrder) : a.Index.CompareTo(b.Index));
        }

        internal bool IsRunning(IActorComponentLifecycle component)
        {
            // 战斗有效性与表现采样会频繁读取；直接遍历，避免为捕获参数分配闭包。
            for (int i = 0; i < _entries.Count; ++i)
            {
                if (ReferenceEquals(_entries[i].Component, component))
                {
                    return _entries[i].Running;
                }
            }

            return false;
        }

        internal void Initialize()
        {
            ThrowIfDisposed();
            if (_initializationFailed)
            {
                throw new InvalidOperationException("Actor 组件一次性初始化已失败，不能再次使用该实例。");
            }

            if (_initializing)
            {
                throw new InvalidOperationException("Actor 组件不能重入初始化。");
            }

            _initializing = true;
            try
            {
                foreach (var entry in _entries)
                {
                    if (entry.Initialized || entry.Destroyed)
                    {
                        continue;
                    }
                    // 即使初始化中途抛错，销毁仍要清理已创建的实例资源。
                    entry.Initialized = true;
                    entry.Component.Initialize();
                    if (_disposed)
                    {
                        return;
                    }
                }
            }
            catch
            {
                _initializationFailed = true;
                throw;
            }
            finally
            {
                _initializing = false;
            }
        }

        internal bool Start(ActorComponentContext context)
        {
            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            ThrowIfDisposed();
            if (_starting || _stopping || _stoppingComponent || _initializing || _pooling || _destroying)
            {
                throw new InvalidOperationException("Actor 组件不能在生命周期回调中重新开始。");
            }

            if (ReferenceEquals(_context, context))
            {
                return true;
            }

            Stop(ActorComponentStopReason.Reinitialized);
            _starting = true;
            int version = _version;
            try
            {
                Initialize();
                if (_disposed || version != _version)
                {
                    return false;
                }

                _context = context;
                foreach (var entry in _entries)
                {
                    if (_disposed || version != _version)
                    {
                        return false;
                    }

                    if (entry.Destroyed || !entry.Component.CanStart)
                    {
                        continue;
                    }
                    // 先标为运行中，Start 内失败或同步死亡也能清理半初始化资源。
                    entry.Running = true;
                    entry.Component.Start(context);
                }
                return !_disposed && version == _version;
            }
            catch
            {
                Stop(ActorComponentStopReason.StartFailed);
                throw;
            }
            finally
            {
                _starting = false;
            }
        }

        internal void Stop(ActorComponentStopReason reason)
        {
            ++_version;
            _context = null;
            if (_stopping)
            {
                return;
            }

            _stopping = true;
            try
            {
                for (int i = _entries.Count - 1; i >= 0; --i)
                {
                    StopEntry(_entries[i], reason);
                }
            }
            finally
            {
                _stopping = false;
            }
        }

        internal void StopComponent(IActorComponentLifecycle component, ActorComponentStopReason reason)
        {
            var entry = _entries.Find(item => ReferenceEquals(item.Component, component));
            // 单组件清理可能触发整个 Actor 退休；不能用全体停止的重入锁吞掉该请求。
            bool wasStopping = _stoppingComponent;
            _stoppingComponent = true;
            try
            {
                if (entry != null)
                {
                    StopEntry(entry, reason);
                }
            }
            finally
            {
                _stoppingComponent = wasStopping;
            }
        }

        private void StopEntry(Entry entry, ActorComponentStopReason reason)
        {
            if (!entry.Running)
            {
                return;
            }

            entry.Running = false;
            Cleanup(() => entry.Component.Stop(reason));
        }

        internal void PoolAcquire()
        {
            ThrowIfDisposed();
            if (_pooling || _starting || _stopping || _stoppingComponent || _initializing || _destroying)
            {
                throw new InvalidOperationException("Actor 组件不能重入池借出。");
            }

            _pooling = true;
            int version = _version;
            try
            {
                Initialize();
                foreach (var entry in _entries)
                {
                    if (_disposed || version != _version)
                    {
                        return;
                    }

                    if (entry.Destroyed || entry.Acquired)
                    {
                        continue;
                    }

                    entry.Acquired = true;
                    entry.Component.PoolAcquire();
                }
            }
            finally
            {
                _pooling = false;
            }
        }

        internal void PoolRelease()
        {
            if (_pooling)
            {
                throw new InvalidOperationException("Actor 组件不能重入池归还。");
            }

            _pooling = true;
            try
            {
                Stop(ActorComponentStopReason.PoolReleased);
                for (int i = _entries.Count - 1; i >= 0; --i)
                {
                    ReleaseEntry(_entries[i]);
                }
            }
            finally
            {
                _pooling = false;
            }
        }

        private void ReleaseEntry(Entry entry)
        {
            if (!entry.Acquired)
            {
                return;
            }

            entry.Acquired = false;
            Cleanup(entry.Component.PoolRelease);
        }

        internal void DestroyComponent(IActorComponentLifecycle component)
        {
            var entry = _entries.Find(item => ReferenceEquals(item.Component, component));
            bool wasDestroying = _destroying;
            _destroying = true;
            try
            {
                if (entry != null)
                {
                    DestroyEntry(entry);
                }
            }
            finally
            {
                _destroying = wasDestroying;
            }
        }

        private void DestroyEntry(Entry entry)
        {
            if (entry.Destroyed)
            {
                return;
            }

            entry.Destroyed = true;
            StopEntry(entry, ActorComponentStopReason.Destroyed);
            ReleaseEntry(entry);
            if (entry.Initialized)
            {
                Cleanup(entry.Component.Destroy);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Stop(ActorComponentStopReason.Destroyed);
            for (int i = _entries.Count - 1; i >= 0; --i)
            {
                DestroyEntry(_entries[i]);
            }
        }

        private void Cleanup(Action callback)
        {
            try
            {
                callback();
            }
            catch (Exception error)
            {
                _report(error);
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(ActorComponentScope));
            }
        }
    }
}
