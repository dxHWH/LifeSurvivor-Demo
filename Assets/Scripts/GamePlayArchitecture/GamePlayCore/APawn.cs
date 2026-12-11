using UnityEngine;

namespace GamePlayArchitecture
{
    /// <summary>
    /// 可被 Controller 控制的游戏身体。接收移动意图，并将 World 的更新阶段转交给移动组件。
    /// 本类不读取键盘，也不决定 AI 目标；玩家和敌人通过同一套权限检查与运动入口移动。
    /// </summary>
    public class APawn : AActor
    {
        private PawnMovement _movement;

        /// <summary>当前控制者；引用由 AController 的控制权转移流程维护。</summary>
        public AController Controller
        {
            get;
            private set;
        }

        /// <summary>是否允许建立控制关系；玩法子类可以保留基类条件并追加死亡等限制。</summary>
        public virtual bool CanBePossessed => isActiveAndEnabled && !IsRetiring;

        /// <summary>移动权限集中在 Pawn；子类可追加死亡、眩晕、比赛结束等玩法条件。</summary>
        public virtual bool CanMove => CanBePossessed && IsTickEnabled && Controller != null
            && Controller.ControlledPawn == this && Controller.CanSubmitMovement;

        /// <summary>
        /// 懒获取同物体上的移动组件，并完成一次性初始化。
        /// 池工厂返回的对象可能尚未执行 Awake，所以不能只依赖 Unity 回调准备移动组件。
        /// </summary>
        public PawnMovement Movement
        {
            get
            {
                if (_movement == null)
                {
                    _movement = GetComponent<PawnMovement>();
                }

                if (_movement != null)
                {
                    _movement.Initialize(this);
                }

                return _movement;
            }
        }

        /// <summary>设置本次移动意图：世界空间方向，长度 0..1；会覆盖旧值，松键时必须提交零。</summary>
        public bool SetMovementInput(Vector3 worldDirection)
        {
            var movement = Movement;
            return movement != null && movement.SetInput(worldDirection);
        }

        public override void BeginPlay()
        {
            base.BeginPlay();
            // 兼容非激活工厂：移动组件可能尚未执行过 Unity 的 Awake/OnEnable。
            _ = Movement;
        }

        /// <summary>派生 Pawn 若覆写 Tick，需调用 base 才会驱动对应的移动组件。</summary>
        public override void Tick(float deltaTime)
        {
            base.Tick(deltaTime);
            Movement?.Simulate(TickPhases.Update, deltaTime);
        }

        /// <summary>把物理阶段交给执行器；Rigidbody2DPawnMovement 仅在此阶段应用最新输入。</summary>
        public override void FixedTick(float fixedDeltaTime)
        {
            base.FixedTick(fixedDeltaTime);
            Movement?.Simulate(TickPhases.Fixed, fixedDeltaTime);
        }

        /// <summary>清除输入和执行器的持续运动，防止失去控制后刚体继续沿旧方向滑行。</summary>
        public override void StopSimulation()
        {
            Movement?.StopMovement();
            base.StopSimulation();
        }

        /// <summary>每次借出时重置移动状态；派生 Pawn 覆写后必须保留此基类调用。</summary>
        protected override void OnPoolAcquire()
        {
            base.OnPoolAcquire();
            Movement?.ResetForReuse();
        }

        // 对外入口统一交给 Controller，不能绕过它只写 Pawn.Controller，破坏双向关系。
        public void PossessedBy(AController newController) => newController?.Possess(this);

        public void UnPossessed() => Controller?.UnPossess();

        internal void BindController(AController controller) => Controller = controller;

        internal void NotifyPossessed(AController controller) => OnPossess(controller);

        internal void NotifyUnPossessed(AController previousController) => OnUnPossess(previousController);

        protected virtual void OnPossess(AController newController)
        {
        }

        /// <summary>通知到达时双方引用已经清空；如需访问旧控制器，使用参数而不是 Controller 属性。</summary>
        protected virtual void OnUnPossess(AController previousController) => OnUnPossess();

        // 保留无参数钩子，兼容不关心旧控制器的现有 Pawn 子类。
        protected virtual void OnUnPossess()
        {
        }

        // 退出玩法立即解绑；归还和销毁时重复做幂等兜底，避免控制器继续驱动不可用身体。
        protected override void OnRetire()
        {
            Controller?.UnPossess();
            base.OnRetire();
        }

        protected override void OnPoolRelease()
        {
            Controller?.UnPossess();
            base.OnPoolRelease();
        }

        protected override void OnDestroy()
        {
            Controller?.UnPossess();
            base.OnDestroy();
        }
    }
}
