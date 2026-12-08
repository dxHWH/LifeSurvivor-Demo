using System;
using UnityEngine;

namespace GamePlayArchitecture
{
    /// <summary>Actor 希望接收的 World 更新阶段；可用按位或组合多个阶段。</summary>
    [Flags]
    public enum TickPhases
    {
        None = 0,
        Update = 1,
        Fixed = 2,
        Late = 4,
        All = Update | Fixed | Late
    }

    /// <summary>
    /// 框架中可被 World 调度的基础对象，统一管理注册、一次性开局、停止和对象池钩子。
    /// Unity 的激活/停用负责通知 World；具体玩法在 Tick / FixedTick / LateTick 中推进。
    /// </summary>
    public class AActor : MonoBehaviour
    {
        private bool _isTickEnabled = true;
        private bool _isBeginningPlay;
        private TickPhases _enabledTickPhases = TickPhases.Update;
        // 对象池在每次借出时绑定本次租约的归还请求，参数是退出玩法后保留实例的延迟秒数。
        // 玩法通过 Despawn 使用它，不直接持有和操作底层池租约。
        internal Action<float> PoolReturnRequested;
        internal bool HasFailedBeginPlay { get; private set; }

        /// <summary>同一个物理实例仅成功执行一次 BeginPlay；对象池复用不会重新开局。</summary>
        public bool HasBegunPlay { get; private set; }
        /// <summary>已开始退出玩法，不再接收 Tick；不代表已隐藏、已归还或已销毁。</summary>
        public bool IsRetiring { get; private set; }
        /// <summary>是否绑定池的归还入口；空闲库存也保留过期入口，因此不等于当前正在租用。</summary>
        public bool IsPoolManaged => PoolReturnRequested != null;
        /// <summary>调度阶段掩码；移除阶段时同时停止持续运动，避免不再 Tick 但刚体还在移动。</summary>
        public TickPhases EnabledTickPhases
        {
            get => _enabledTickPhases;
            set
            {
                bool removedPhase = (_enabledTickPhases & ~value) != 0;
                _enabledTickPhases = value;
                if (removedPhase) StopSimulation();
            }
        }

        /// <summary>所有更新阶段的总开关；关闭时同时清理输入、速度等持续模拟状态。</summary>
        public bool IsTickEnabled
        {
            get => _isTickEnabled;
            set
            {
                if (_isTickEnabled == value) return;
                _isTickEnabled = value;
                if (!value) StopSimulation();
            }
        }

        protected virtual void OnEnable()
        {
            if (!IsRetiring) World.RegisterAActor(this);
        }

        protected virtual void Start()
        {
            // 给早于 World 存在时已启用的对象补注册；World 会拒绝重复登记，避免重复 Tick。
            if (!IsRetiring) World.RegisterAActor(this);
        }

        protected virtual void OnDisable()
        {
            World.UnregisterAActor(this);
            StopSimulation();
        }

        protected virtual void OnDestroy()
        {
            World.UnregisterAActor(this);
        }

        /// <summary>
        /// World 在接纳注册对象时调用。正在初始化、已成功或已失败的实例都不再次初始化。
        /// 失败标记供 World 和对象池识别，避免下次借用一个只初始化了一半的对象。
        /// </summary>
        internal void EnsureBeginPlay()
        {
            if (HasBegunPlay || _isBeginningPlay || HasFailedBeginPlay) return;
            _isBeginningPlay = true;
            try
            {
                BeginPlay();
                HasBegunPlay = true;
            }
            catch
            {
                HasBegunPlay = false;
                HasFailedBeginPlay = true;
                throw;
            }
            finally { _isBeginningPlay = false; }
        }

        /// <summary>实例的一次性玩法初始化；每次池借出都要做的重置应放在 OnPoolAcquire。</summary>
        public virtual void BeginPlay()
        {
            HasBegunPlay = true;
        }

        /// <summary>普通更新阶段，适合输入、AI 决策和生成计时；参数为游戏时间步长。</summary>
        public virtual void Tick(float deltaTime) { }
        /// <summary>固定物理阶段，由 Unity 的物理步进频率驱动。</summary>
        public virtual void FixedTick(float fixedDeltaTime) { }
        /// <summary>帧后段更新，适合镜头等显示跟随；World 随后处理延迟操作。</summary>
        public virtual void LateTick(float deltaTime) { }

        /// <summary>停止调度时清除输入、速度、力等持续状态；带物理或平滑状态的子类负责覆写。</summary>
        public virtual void StopSimulation() { }

        /// <summary>
        /// 立即退出玩法：标记、注销调度、停止模拟、执行退出钩子。
        /// 此方法本身不会把对象放回池；正常由 Despawn 的归还流程调用，之后才排队完成归还。
        /// </summary>
        public void Retire()
        {
            if (IsRetiring) return;
            IsRetiring = true;
            World.UnregisterAActor(this);
            StopSimulation();
            OnRetire();
        }

        /// <summary>
        /// 玩法统一的移除入口。有池时请求归还，没池时退出玩法后交给 Unity 销毁。
        /// 即使 delay 为零，池归还仍会等待 World 的安全边界，不能立刻把同一实例再次借出。
        /// </summary>
        /// <param name="delay">退出玩法后保留实例的游戏时间秒数，例如显示残骸；不是继续参与玩法的时间。</param>
        public void Despawn(float delay = 0f)
        {
            if (float.IsNaN(delay) || float.IsInfinity(delay) || delay < 0f)
                throw new ArgumentOutOfRangeException(nameof(delay));
            if (PoolReturnRequested != null)
            {
                PoolReturnRequested(delay);
                return;
            }
            Retire();
            Destroy(gameObject, delay);
        }

        /// <summary>池在对象仍非激活时调用：恢复 Actor 调度开关，再执行本次租用的专属重置。</summary>
        internal void PrepareForPoolAcquire()
        {
            IsRetiring = false;
            enabled = true;
            IsTickEnabled = true;
            OnPoolAcquire();
        }

        internal void PrepareForPoolRelease()
        {
            OnPoolRelease();
        }

        /// <summary>退出玩法的即时清理点，适合解绑控制器和关闭碰撞；此时对象尚不一定隐藏。</summary>
        protected virtual void OnRetire() { }

        /// <summary>每次借出重置：对象非激活，后续还会执行配置回调和激活。</summary>
        protected virtual void OnPoolAcquire() { }

        /// <summary>每次归还清理：已到安全边界且对象已经停用，随后进入可再次借用的库存。</summary>
        protected virtual void OnPoolRelease() { }

        public void SetActorTickEnabled(bool enabled)
        {
            IsTickEnabled = enabled;
        }
    }
}
