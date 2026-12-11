using System;
using System.Collections.Generic;
using UnityEngine;

namespace GamePlayArchitecture
{
    /// <summary>
    /// 场景拥有的 Actor 对象池，在通用对象池之上管理 Unity 激活状态和复用生命周期。
    /// 工厂必须返回组件齐全、尚未激活的 Actor；每次借出先重置、配置，再激活。
    /// BeginPlay 对成功初始化的实例只执行一次，复用钩子则每次租用都会执行。
    /// 归还请求会立即使 Actor 退休，真正放回库存要等到 World.LateUpdate 末尾。
    /// 原始 Actor 引用不能标识某次租用，不能跨租用继续操作；本池的延迟回收会校验原租约。
    /// LifeSurvivor 的 AEnemySpawner 分别持有身体池和 AI 池；两个池不隐式互相依赖，
    /// 成对退出由 AEnemyPawn / AEnemyAIController 的控制权解绑回调完成。
    /// </summary>
    public sealed class ActorPool<T> : IDisposable where T : AActor
    {
        // 包装一个可长期复用的实体，让通用 ObjectPool 无需了解 Unity 或 Actor 生命周期。
        private sealed class Entry : IPoolable
        {
            private readonly ActorPool<T> _owner;
            internal readonly T Actor;

            internal Entry(ActorPool<T> owner, T actor)
            {
                _owner = owner;
                Actor = actor;
            }

            public void OnSpawn()
            {
                // 在通用池的回调内报告外部 Destroy，通用池便会丢弃这个包装对象，
                // 下次使用槽位时重新创建，避免反复借出已经销毁的 Actor。
                if (Actor == null)
                {
                    throw new InvalidOperationException("A pooled Actor was destroyed externally. Use Despawn instead.");
                }
            }

            public void OnRecycle()
            {
                if (Actor == null)
                {
                    return;
                }

                ++_owner._callbackDepth;
                try
                {
                    // 先禁用再清理本次租用；OnDisable 会注销 World 调度并停止模拟。
                    Actor.gameObject.SetActive(false);
                    Actor.PrepareForPoolRelease();
                }
                finally
                {
                    // 空闲时保留已过期租约的归还委托。此时重复调用 Despawn 会被校验拒绝，
                    // 而不会误走“非池对象”的 Unity Destroy 分支；下次借出再替换委托。
                    --_owner._callbackDepth;
                }
            }
        }

        // 记录“一次租用”，与可反复复用的 Entry 不同；延迟回调捕获它来识别原来的租约。
        // Entry 表示“长期存在的那个对象”，Rental 表示“这一次借出去”。同一 Entry 可有多次 Rental。
        // 例如旧租用的延迟回调到达时，即便实例已再次借出，也不能误归还新的 Rental。
        private sealed class Rental
        {
            internal PoolObject<Entry> Lease;
            internal T Actor;
            internal bool Returning;
            internal TimerHandle Timer = TimerHandle.Invalid;
        }

        private readonly ObjectPool<Entry> _pool;
        private readonly World _world;
        // 只保存尚未完成归还的租用，包含已经退休、仍在等待延迟或安全边界的 Actor。
        private readonly Dictionary<T, Rental> _rentals = new Dictionary<T, Rental>();
        // 记录工厂及生命周期回调的嵌套深度，防止回调执行到一半时 Dispose 整个池。
        private int _callbackDepth;
        private bool _disposed;

        // 固定绑定创建时的 World，场景切换后不能借用新 World 继续处理旧场景的对象。
        private bool HasWorld => _world != null && World.HasInstance && World.Instance == _world;

        /// <summary>已分配的槽位总数。</summary>
        public int Capacity => _pool.Capacity;

        /// <summary>尚未归还的槽位数，包含等待回收的退休对象，不等于激活的 GameObject 数量。</summary>
        public int CountActive => _pool.CountActive;

        /// <summary>可以再次借用的空闲槽位数。</summary>
        public int CountInactive => _pool.CountInactive;

        /// <summary>创建并预分配对象池，由场景拥有者在结束时调用 Dispose。</summary>
        /// <param name="initialCapacity">初始槽位数，可为零。</param>
        /// <param name="factory">每次返回一个新 Actor，其 GameObject.activeSelf 必须为 false。</param>
        /// <param name="maxCapacity">槽位总数上限，包含正在使用与空闲的对象。</param>
        public ActorPool(int initialCapacity, Func<T> factory, int maxCapacity = int.MaxValue)
        {
            if (factory == null)
            {
                throw new ArgumentNullException(nameof(factory));
            }

            _world = World.Instance;
            if (_world == null)
            {
                throw new InvalidOperationException("Cannot create an Actor pool without a World.");
            }

            _pool = new ObjectPool<Entry>(initialCapacity, () =>
            {
                ++_callbackDepth;
                try
                {
                    T actor = factory();
                    if (actor == null)
                    {
                        throw new InvalidOperationException("Actor factory returned null.");
                    }

                    if (actor.gameObject.activeSelf)
                    {
                        UnityEngine.Object.Destroy(actor.gameObject);
                        throw new InvalidOperationException("Actor factory must return an inactive GameObject.");
                    }
                    return new Entry(this, actor);
                }
                finally
                {
                    --_callbackDepth;
                }
            }, DestroyEntry, maxCapacity);
        }

        /// <summary>
        /// 借出并激活一个 Actor；容量已满或回调中取消激活时返回 null。
        /// OnPoolAcquire 在非激活状态下重置本次租用，再执行 configure，最后激活并注册 World。
        /// 非激活工厂不保证 Awake 已执行，子类的复用钩子应确保组件缓存可用。
        /// </summary>
        /// <param name="configure">激活前设置位置、类型参数等；不能跨租用保存原始 Actor 引用继续操作。</param>
        /// <returns>已激活且仍有效的 Actor，或容量/生命周期检查未通过时的 null。</returns>
        public T Acquire(Action<T> configure = null)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(ActorPool<T>));
            }

            if (!HasWorld)
            {
                throw new InvalidOperationException("This Actor pool belongs to a World that has been destroyed.");
            }

            if (!_pool.Acquire(out var lease))
            {
                return null;
            }

            T actor = lease.Value.Actor;

            var rental = new Rental
            {
                Actor = actor,
                Lease = lease
            };
            _rentals.Add(actor, rental);
            // Despawn 绑定本次租用，而不是到回调执行时再按 Actor 查找可能已变化的租约。
            actor.PoolReturnRequested = delay => RequestReturn(rental, delay);
            try
            {
                ++_callbackDepth;
                try
                {
                    // 顺序不可交换：先让子类恢复默认状态，再写本次配置，最后才触发 OnEnable 注册。
                    // 例如 AEnemyPawn 先恢复速度和碰撞，configure 设置出生点，激活后才允许 Possess。
                    actor.PrepareForPoolAcquire();
                    if (!CanActivate(rental))
                    {
                        return AbandonActivation(rental);
                    }

                    configure?.Invoke(actor);
                    if (!CanActivate(rental))
                    {
                        return AbandonActivation(rental);
                    }

                    actor.gameObject.SetActive(true);
                    // 每个用户回调后都需重新校验；OnEnable 本身也可能让 Actor 退休。
                    return CanActivate(rental) ? actor : AbandonActivation(rental);
                }
                finally
                {
                    --_callbackDepth;
                }
            }
            catch (Exception error)
            {
                // 借出过程抛异常时也统一发起安全归还；若清理再次失败，同时保留两次异常。
                try
                {
                    RequestReturn(rental, 0f);
                }
                catch (Exception cleanupError)
                {
                    throw new AggregateException(error, cleanupError);
                }
                throw;
            }
        }

        private bool CanActivate(Rental rental)
        {
            return IsCurrent(rental) && !rental.Returning && rental.Actor != null &&
                !rental.Actor.IsRetiring && HasWorld;
        }

        /// <summary>激活过程中被回调取消，也按正常退出流程清理，不能把半激活对象直接塞回库存。</summary>
        private T AbandonActivation(Rental rental)
        {
            RequestReturn(rental, 0f);
            return null;
        }

        /// <summary>
        /// 请求归还当前持有的 Actor，返回 true 只表示请求被接受，并非已经进入空闲库存。
        /// 原始引用无法区分历史租用；需要延迟归还时使用 delay，避免自行定时调用 Release 误伤新租用。
        /// </summary>
        /// <param name="delay">退休后保留实例的游戏时间秒数，例如用于显示尸体；零也会等待 World 的安全边界。</param>
        public bool Release(T actor, float delay = 0f)
        {
            return !_disposed && actor != null && _rentals.TryGetValue(actor, out var rental)
                && RequestReturn(rental, delay);
        }

        private bool IsCurrent(Rental rental)
        {
            // 通用租约校验所属池、槽位和代次；字典中的记录还必须是同一次租用。
            return !_disposed && _pool.IsValid(rental.Lease)
                && _rentals.TryGetValue(rental.Actor, out var current) && ReferenceEquals(current, rental);
        }

        /// <summary>归还第一阶段：验证租约并立即退出玩法；实例暂时仍占用池槽位。</summary>
        private bool RequestReturn(Rental rental, float delay)
        {
            if (float.IsNaN(delay) || float.IsInfinity(delay) || delay < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(delay));
            }

            if (!IsCurrent(rental) || rental.Returning)
            {
                return false;
            }
            // 先标记再调用退休钩子，钩子里重入 Despawn/Release 时不会重复排队。
            rental.Returning = true;
            ++_callbackDepth;
            try
            {
                if (rental.Actor != null)
                {
                    rental.Actor.Retire();
                }
            }
            finally
            {
                --_callbackDepth;
                // 退休钩子抛异常也需安排归还；World 已销毁时不新建调度器，由池的 Dispose 统一清理。
                if (HasWorld)
                {
                    if (delay > 0f && TimerSystem.Instance != null)
                    {
                        rental.Timer = TimerSystem.Instance.CreateTimer(delay, () =>
{
    rental.Timer = TimerHandle.Invalid;
    QueueReturn(rental);
});
                    }
                    else
                    {
                        QueueReturn(rental);
                    }
                }
            }
            return true;
        }

        private void QueueReturn(Rental rental)
        {
            // 延迟到期后仍不能立即复用：先退出当前 Tick、计时器和物理碰撞回调，再放回库存。
            if (HasWorld && IsCurrent(rental))
            {
                World.Defer(() => CompleteReturn(rental));
            }
        }

        /// <summary>归还第二阶段：在 World 延迟队列中停用并重置；成功后槽位才可再次借出。</summary>
        private void CompleteReturn(Rental rental)
        {
            if (!IsCurrent(rental))
            {
                return;
            }

            try
            {
                // 已销毁或 BeginPlay 失败的实例不能再次复用；丢弃后下次借用会重新创建。
                if (rental.Actor == null || rental.Actor.HasFailedBeginPlay)
                {
                    _pool.Discard(ref rental.Lease);
                }
                else
                {
                    _pool.Recycle(ref rental.Lease);
                }
            }
            finally
            {
                // 即使归还钩子抛异常，通用池也会使租约失效并丢弃实例，此时仍需移除租用记录。
                if (!_pool.IsValid(rental.Lease))
                {
                    _rentals.Remove(rental.Actor);
                }
            }
        }

        // 永久销毁路径，供丢弃失败实例或销毁整个池使用，不执行普通的 OnPoolRelease。
        private void DestroyEntry(Entry entry)
        {
            T actor = entry.Actor;
            if (actor == null)
            {
                return;
            }

            ++_callbackDepth;
            try
            {
                actor.PoolReturnRequested = null;
                try
                {
                    actor.Retire();
                }
                finally
                {
                    actor.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(actor.gameObject);
                }
            }
            finally
            {
                --_callbackDepth;
            }
        }

        /// <summary>
        /// 取消待执行的延迟归还，销毁全部借出和空闲实例；重复调用无效。
        /// 必须在生命周期回调外调用，避免破坏尚未完成的借出或归还操作。
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            if (_callbackDepth != 0)
            {
                throw new InvalidOperationException("Cannot dispose an Actor pool from one of its callbacks.");
            }
            // 先使所有租用失效，后续已经排入 World 的旧回调也就只能退出。
            _disposed = true;
            foreach (Rental rental in _rentals.Values)
            {
                if (rental.Timer != TimerHandle.Invalid && TimerSystem.HasInstance)
                {
                    TimerSystem.Instance.StopTimer(rental.Timer);
                }
            }
            _rentals.Clear();
            _pool.Dispose();
        }
    }
}
