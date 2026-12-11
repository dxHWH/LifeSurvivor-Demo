using System;
using System.Collections.Generic;

namespace GamePlayArchitecture
{
    /// <summary>可复用对象的生命周期接口；构造负责一次性初始化，这两个回调负责每次借出和归还。</summary>
    public interface IPoolable
    {
        /// <summary>借出时重置本次使用的状态。此时租约尚未交给调用者，不应在这里尝试归还自身。</summary>
        void OnSpawn();

        /// <summary>归还时清理本次使用的资源、订阅等。回调结束前，该对象不会重新进入空闲库存。</summary>
        void OnRecycle();
    }

    /// <summary>
    /// 标识对象“某一次借出”的只读租约，而不只是对象所在的槽位。
    /// 所属池、索引和代次共同确定有效性；归还后，复制出去的所有旧租约也会失效。
    /// </summary>
    public readonly struct PoolObject<T> where T : class, IPoolable
    {
        // 防止不同池恰好使用相同索引和代次时，相互接受对方的租约。
        internal readonly ObjectPool<T> Owner;

        /// <summary>池内槽位索引；同一个索引可以先后服务于多次借出。</summary>
        public int Index
        {
            get;
        }

        /// <summary>该槽位的借出代次，每次借出递增，用于拒绝“归还后又借出”的旧票据。</summary>
        public ulong Generation
        {
            get;
        }

        /// <summary>默认值没有所属池且代次为零，因此不会误指向有效对象。</summary>
        public static PoolObject<T> Invalid => default;

        public bool IsValid => Owner != null && Owner.IsValid(this);

        /// <summary>仅在租约仍有效时返回对象，否则返回 null；原始对象引用本身不具备租约校验能力。</summary>
        public T Value => Owner != null && Owner.TryGet(this, out T value) ? value : null;

        // 保留旧调用代码的字段名称，但改为只读属性，禁止调用者伪造或修改租约。
        public T elem => Value;

        public int index => Index;

        internal PoolObject(ObjectPool<T> owner, int index, ulong generation)
        {
            Owner = owner;
            Index = index;
            Generation = generation;
        }
    }

    /// <summary>
    /// 仅供主线程使用的对象池，不提供并发同步。
    /// 工厂每次必须返回新的非空实例；Acquire 完成 OnSpawn 后才交出租约，调用者随后配置、激活对象。
    /// 生命周期回调失败时丢弃对应实例并归还空槽位，下次使用重新创建，避免复用半初始化的对象。
    /// </summary>
    public sealed class ObjectPool<T> : IDisposable where T : class, IPoolable
    {
        // 空闲 → 借出回调中 → 使用中 → 归还回调中 → 空闲。
        // 只有 InUse 接受访问与归还，过渡状态用于阻止回调重入时重复归还同一对象。
        private enum EntryState
        {
            Available,
            Acquiring,
            InUse,
            Releasing
        }

        // 数组连续存储的是槽位元数据与对象引用，T 实例本身仍是独立的引用类型对象。
        private struct Entry
        {
            public T Value;
            public ulong Generation;
            public EntryState State;
        }

        private readonly Func<T> _factory;
        private readonly Action<T> _onDestroy;
        private readonly int _maxCapacity;
        private Entry[] _entries = Array.Empty<Entry>();
        // 保存可借用槽位的索引；被丢弃实例的空槽位也会入栈，借出时再创建实例。
        private Stack<int> _available = new Stack<int>();
        private int _countActive;
        // 允许回调操作其他租约，但回调尚未结束时禁止 Dispose 整个池。
        private int _callbackDepth;
        // 扩容在临时存储中构建；期间禁止工厂重入修改池，避免提交时覆盖新状态。
        private bool _growing;
        private bool _disposed;

        /// <summary>已分配的槽位总数，包含借出、空闲及等待重建实例的槽位。</summary>
        public int Capacity => _entries.Length;

        /// <summary>尚未归还的槽位数，包含正在执行借出或归还回调的槽位。</summary>
        public int CountActive => _countActive;

        /// <summary>可借出的空闲槽位数；其中被丢弃过实例的槽位会在下次借出时重新创建实例。</summary>
        public int CountInactive => _available.Count;

        public bool IsDisposed => _disposed;

        /// <summary>创建并预热对象池；初始容量为零时，第一次借出才扩容。</summary>
        /// <param name="initialCapacity">预先创建的实例数量，不得超过容量上限。</param>
        /// <param name="factory">实例工厂；未提供时，T 必须具有可访问的公共无参构造函数。</param>
        /// <param name="onDestroy">永久销毁实例的回调；未提供时尝试调用实例的 IDisposable.Dispose。</param>
        /// <param name="maxCapacity">总槽位数量上限，包含已借出对象，并非仅限制空闲库存。</param>
        public ObjectPool(int initialCapacity, Func<T> factory = null,
            Action<T> onDestroy = null, int maxCapacity = int.MaxValue)
        {
            if (initialCapacity < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(initialCapacity));
            }

            if (maxCapacity < 1 || initialCapacity > maxCapacity)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCapacity));
            }

            _factory = factory ?? (() => Activator.CreateInstance<T>());
            _onDestroy = onDestroy;
            _maxCapacity = maxCapacity;
            if (initialCapacity > 0)
            {
                Grow(initialCapacity);
            }
        }

        /// <summary>
        /// 借出一个对象并执行 OnSpawn；无空闲槽位时尝试扩容，达到容量上限则返回 false。
        /// 工厂或生命周期回调的异常会继续抛出，失败调用不会交出有效租约。
        /// </summary>
        public bool Acquire(out PoolObject<T> obj)
        {
            obj = default;
            ThrowIfUnavailable();
            if (_available.Count == 0)
            {
                if (Capacity == _maxCapacity)
                {
                    return false;
                }
                // 从零容量也能增长；使用 long 计算翻倍，避免 int 乘法溢出。
                int nextCapacity = (int)Math.Min(_maxCapacity, Math.Max(1L, (long)Capacity * 2));
                Grow(nextCapacity);
            }

            int index = _available.Peek();
            // 先检查代次溢出再弹出索引；即使溢出抛错，也不会丢失空闲槽位。
            ulong generation = checked(_entries[index].Generation + 1);
            _available.Pop();
            _entries[index].Generation = generation;
            _entries[index].State = EntryState.Acquiring;
            ++_countActive;
            try
            {
                if (_entries[index].Value == null)
                {
                    // Discard 或失败回调留下的是空槽位，此处补建实例。
                    T value = CreateInstance();
                    _entries[index].Value = value;
                }
                ++_callbackDepth;
                try
                {
                    _entries[index].Value.OnSpawn();
                }
                finally
                {
                    --_callbackDepth;
                }

                // 回调可能借出其他对象并触发扩容，所以回调后必须重新按索引访问当前数组。
                _entries[index].State = EntryState.InUse;
                obj = new PoolObject<T>(this, index, generation);
                return true;
            }
            catch (Exception error)
            {
                DiscardAndReturn(index, error);
                throw;
            }
        }

        /// <summary>同时校验池归属、索引、使用状态和代次，拒绝默认、跨池、重复归还及过期租约。</summary>
        public bool IsValid(PoolObject<T> obj)
        {
            return !_disposed && ReferenceEquals(obj.Owner, this) &&
                obj.Index >= 0 && obj.Index < Capacity && obj.Generation != 0 &&
                _entries[obj.Index].State == EntryState.InUse &&
                _entries[obj.Index].Generation == obj.Generation;
        }

        /// <summary>安全取得租约当前对应的对象；租约失效时返回 false 和 null。</summary>
        public bool TryGet(PoolObject<T> obj, out T value)
        {
            value = IsValid(obj) ? _entries[obj.Index].Value : null;
            return value != null;
        }

        /// <summary>
        /// 归还有效租约，并在调用清理回调前清空调用者的变量。
        /// ref 只能清空这一份变量，其他副本由池内状态和代次校验统一判定为失效。
        /// </summary>
        public bool Recycle(ref PoolObject<T> obj)
        {
            if (_growing || !IsValid(obj))
            {
                return false;
            }

            PoolObject<T> lease = obj;
            obj = default;
            return Recycle(lease);
        }

        /// <summary>按值归还租约；无效租约返回 false，OnRecycle 失败时丢弃实例并抛出异常。</summary>
        public bool Recycle(PoolObject<T> obj)
        {
            if (_growing || !IsValid(obj))
            {
                return false;
            }

            int index = obj.Index;
            // 先让所有租约副本失效，再调用用户代码，防止 OnRecycle 重入归还同一槽位。
            _entries[index].State = EntryState.Releasing;
            try
            {
                ++_callbackDepth;
                try
                {
                    _entries[index].Value.OnRecycle();
                }
                finally
                {
                    --_callbackDepth;
                }
            }
            catch (Exception error)
            {
                DiscardAndReturn(index, error);
                throw;
            }
            ReturnSlot(index);
            return true;
        }

        /// <summary>跳过 OnRecycle，永久销毁异常实例并清空租约；保留空槽位供下次借出时重建实例。</summary>
        public bool Discard(ref PoolObject<T> obj)
        {
            if (_growing || !IsValid(obj))
            {
                return false;
            }

            PoolObject<T> lease = obj;
            obj = default;
            return Discard(lease);
        }

        /// <summary>按值丢弃实例；销毁回调即使抛出异常，空槽位仍会归还，原租约保持失效。</summary>
        public bool Discard(PoolObject<T> obj)
        {
            if (_growing || !IsValid(obj))
            {
                return false;
            }

            int index = obj.Index;
            _entries[index].State = EntryState.Releasing;
            T value = _entries[index].Value;
            _entries[index].Value = null;
            try
            {
                DestroyInstance(value);
            }
            finally
            {
                ReturnSlot(index);
            }
            return true;
        }

        // 将工厂也视为用户回调，统一禁止其在执行过程中销毁整个池。
        private T CreateInstance()
        {
            ++_callbackDepth;
            try
            {
                return _factory() ?? throw new InvalidOperationException("Pool factory returned null.");
            }
            finally
            {
                --_callbackDepth;
            }
        }

        // 只在本轮回调和清理结束后归还索引，确保同一槽位不会提前被再次借出。
        private void ReturnSlot(int index)
        {
            _entries[index].State = EntryState.Available;
            --_countActive;
            _available.Push(index);
        }

        // 回调异常后的统一收尾；清理再次失败时保留两份异常，finally 始终归还槽位。
        private void DiscardAndReturn(int index, Exception error)
        {
            T value = _entries[index].Value;
            _entries[index].Value = null;
            _entries[index].State = EntryState.Releasing;
            try
            {
                DestroyInstance(value);
            }
            catch (Exception cleanupError)
            {
                throw new AggregateException(error, cleanupError);
            }
            finally
            {
                ReturnSlot(index);
            }
        }

        /// <summary>先完整构建新存储，再一次提交；工厂失败时保持旧数组和空闲栈不变。</summary>
        private void Grow(int newCapacity)
        {
            int oldCapacity = Capacity;
            Entry[] expanded = new Entry[newCapacity];
            _growing = true;
            int created = oldCapacity;
            try
            {
                // 复制槽位元数据和已有对象引用，不复制对象本身，也不改变已有租约的索引。
                Array.Copy(_entries, expanded, oldCapacity);
                for (; created < newCapacity; ++created)
                {
                    expanded[created].Value = CreateInstance();
                }

                // 全部工厂调用成功后才构建并发布新空闲栈，防止栈中出现旧数组尚未拥有的索引。
                int[] oldIndices = _available.ToArray();
                var available = new Stack<int>(newCapacity);
                // ToArray 按栈顶到栈底输出，反向压入以保留原有空闲槽位的借出顺序。
                for (int i = oldIndices.Length - 1; i >= 0; --i)
                {
                    available.Push(oldIndices[i]);
                }

                for (int i = oldCapacity; i < newCapacity; ++i)
                {
                    available.Push(i);
                }

                _entries = expanded;
                _available = available;
            }
            catch (Exception error)
            {
                // 仅销毁本次扩容已创建的实例，旧池中的对象和仍有效的租约不受影响。
                List<Exception> errors = null;
                for (int i = oldCapacity; i < created; ++i)
                {
                    try
                    {
                        DestroyInstance(expanded[i].Value);
                    }
                    catch (Exception cleanupError)
                    {
                        if (errors == null)
                        {
                            errors = new List<Exception>
                            {
                                error
                            };
                        }

                        errors.Add(cleanupError);
                    }
                }
                if (errors != null)
                {
                    throw new AggregateException(errors);
                }

                throw;
            }
            finally
            {
                _growing = false;
            }
        }

        // 普通对象池不依赖 Unity；GameObject 的实际销毁由 ActorPool 提供的回调负责。
        private void DestroyInstance(T value)
        {
            if (value == null)
            {
                return;
            }

            ++_callbackDepth;
            try
            {
                if (_onDestroy != null)
                {
                    _onDestroy(value);
                }
                else if (value is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
            finally
            {
                --_callbackDepth;
            }
        }

        private void ThrowIfUnavailable()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(GetType().Name);
            }

            if (_growing)
            {
                throw new InvalidOperationException("Cannot acquire while the pool factory is expanding storage.");
            }
        }

        /// <summary>
        /// 永久关闭对象池，使所有租约失效，并销毁空闲和借出的实例；不会额外调用 OnRecycle。
        /// 重复调用无效果；单个销毁回调失败不会中断其余实例的清理，最后统一抛出汇总异常。
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            if (_callbackDepth != 0 || _growing)
            {
                throw new InvalidOperationException("Cannot dispose a pool from one of its callbacks.");
            }
            // 先关闭池并移走存储，再逐个执行销毁回调，回调无法继续借用正在销毁的对象。
            _disposed = true;
            Entry[] entries = _entries;
            _entries = Array.Empty<Entry>();
            _available.Clear();
            _countActive = 0;
            List<Exception> errors = null;
            foreach (Entry entry in entries)
            {
                try
                {
                    DestroyInstance(entry.Value);
                }
                catch (Exception error)
                {
                    if (errors == null)
                    {
                        errors = new List<Exception>();
                    }

                    errors.Add(error);
                }
            }
            if (errors != null)
            {
                throw new AggregateException(errors);
            }
        }
    }
}
