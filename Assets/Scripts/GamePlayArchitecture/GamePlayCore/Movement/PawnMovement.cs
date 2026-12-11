using UnityEngine;

namespace GamePlayArchitecture
{
    /// <summary>
    /// Pawn 的移动执行器，只接收世界空间意图，不读取键盘、手柄或 AI。
    /// 不实现 Unity Update/FixedUpdate，由 Pawn 转发 World 的对应阶段，避免重复驱动。
    /// </summary>
    [DisallowMultipleComponent]
    public abstract class PawnMovement : MonoBehaviour
    {
        // 世界单位/秒；输入方向只提供 0..1 的幅度，速度由执行器统一乘入。
        [SerializeField, Min(0f)]
        private float _moveSpeed = 5f;
        private APawn _pawn;
        // 缓存最近一次有效意图，供物理阶段使用；不是逐帧累加的力或位移。
        private Vector3 _inputDirection;
        private bool _initialized;
        private bool _initializing;
        private bool _initiallyEnabled;

        /// <summary>移动速度；运行时赋值过滤负数、NaN 和无穷值，避免污染刚体状态。</summary>
        public float MoveSpeed
        {
            get => _moveSpeed;
            set => _moveSpeed = IsFinite(value) ? Mathf.Max(0f, value) : 0f;
        }

        /// <summary>已限幅的世界空间输入；长度保留摇杆推力，不累计，也不乘 deltaTime。</summary>
        public Vector3 InputDirection => _inputDirection;

        /// <summary>具体执行器需要的更新阶段；同一输入只在该阶段应用，不重复模拟。</summary>
        public abstract TickPhases RequiredTickPhase
        {
            get;
        }

        protected APawn Pawn => _pawn;

        protected virtual bool CanDrive => true;

        /// <summary>绑定 Pawn 并初始化具体运动后端；重入保护避免属性访问再次触发初始化。</summary>
        internal void Initialize(APawn pawn)
        {
            if (_initialized || _initializing)
            {
                return;
            }

            _pawn = pawn;
            _initiallyEnabled = enabled;
            _initializing = true;
            try
            {
                InitializeBackend();
                _initialized = true;
            }
            finally
            {
                _initializing = false;
            }
            EnableRequiredPhase();
        }

        protected virtual void OnEnable()
        {
            var pawn = GetComponent<APawn>();
            if (pawn != null)
            {
                Initialize(pawn);
            }

            EnableRequiredPhase();
        }

        private void EnableRequiredPhase()
        {
            // 只在绑定、启用和复用时补齐阶段，不在 Tick 中覆盖用户主动关闭阶段的选择。
            if (_pawn != null && enabled)
            {
                _pawn.EnabledTickPhases |= RequiredTickPhase;
            }
        }

        /// <summary>验证权限、投影到运动平面并限制长度；成功后只保存意图，不在此处移动。</summary>
        internal bool SetInput(Vector3 worldDirection)
        {
            if (_pawn == null || !_pawn.CanMove || !isActiveAndEnabled || !CanDrive ||
                !IsFinite(worldDirection.x) || !IsFinite(worldDirection.y) || !IsFinite(worldDirection.z))
            {
                StopMovement();
                return false;
            }
            _inputDirection = Vector3.ClampMagnitude(ProjectInput(worldDirection), 1f);
            return true;
        }

        /// <summary>由 Pawn 转发 World 阶段；执行前再次检查权限，避免使用失效的旧输入。</summary>
        internal void Simulate(TickPhases phase, float deltaTime)
        {
            if (phase != RequiredTickPhase)
            {
                return;
            }

            if (_pawn == null || !_pawn.CanMove || !isActiveAndEnabled || !CanDrive ||
                            deltaTime <= 0f || !IsFinite(deltaTime))
            {
                StopMovement();
                return;
            }
            ApplyMovement(_inputDirection, deltaTime);
        }

        /// <summary>生命周期停止：清空意图以及执行器持有的速度，区别于普通松键的零输入。</summary>
        public void StopMovement()
        {
            _inputDirection = Vector3.zero;
            StopBackend();
        }

        /// <summary>
        /// 每次池借出时清除旧运动，并恢复首次初始化时的 enabled 状态。
        /// 此处不恢复 MoveSpeed；敌人默认速度等玩法参数由 AEnemyPawn 自己重置。
        /// </summary>
        internal void ResetForReuse()
        {
            StopMovement();
            // 恢复工厂/Prefab 初次绑定时的启用状态；每次租用的 configure 仍可重新设置。
            enabled = _initiallyEnabled;
            EnableRequiredPhase();
        }

        protected virtual void OnDisable() => StopMovement();

        protected virtual void OnDestroy() => StopMovement();

        protected virtual void InitializeBackend()
        {
        }

        protected virtual Vector3 ProjectInput(Vector3 input) => input;

        protected abstract void ApplyMovement(Vector3 input, float deltaTime);

        protected virtual void StopBackend()
        {
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
