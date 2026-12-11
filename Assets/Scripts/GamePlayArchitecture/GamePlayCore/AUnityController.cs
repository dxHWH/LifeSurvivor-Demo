using UnityEngine;
using UnityEngine.InputSystem;

namespace GamePlayArchitecture
{
    /// <summary>把二维操作方向映射到世界平面；不决定角色使用哪种移动方式。</summary>
    public enum MovementInputPlane
    {
        XZ,
        XY
    }

    /// <summary>
    /// 采集输入并向 Pawn 提交移动意图，不直接修改 Transform 或刚体。
    /// 输入源负责设备读取，Pawn 的移动组件负责速度、碰撞和实际位移。
    /// </summary>
    [RequireComponent(typeof(UnityMovementInputSource))]
    public class AUnityController : AController
    {
        [SerializeField, Tooltip("可选：实现 IMovementInputSource 的组件。留空使用同物体的默认输入源。")]
        private MonoBehaviour _inputSourceComponent;
        // 通用框架默认 XZ；LifeSurvivor 在 ATopDownGameMode.StartPlay 中明确改为 XY。
        [SerializeField]
        private MovementInputPlane _inputPlane = MovementInputPlane.XZ;

        // 输入优先级：运行时注入 → Inspector 指定组件 → 同物体的默认 Unity 输入源。
        private IMovementInputSource _runtimeInputSource;
        private UnityMovementInputSource _defaultInputSource;
        private UnityMovementInputSource _observedInputSource;
        // 读取输入期间可能发生切换；版本号改变就丢弃刚读出的旧样本，避免发给新的 Pawn。
        private uint _inputRevision;

        /// <summary>当前解析出的输入源；不表示它一定启用或可读取。</summary>
        public IMovementInputSource MovementInputSource => ResolveInputSource();

        /// <summary>二维输入映射到的世界平面；改变映射前先停止旧方向，防止沿另一平面继续移动。</summary>
        public MovementInputPlane InputPlane
        {
            get => _inputPlane;
            set
            {
                if (_inputPlane == value)
                {
                    return;
                }

                StopSimulation();
                _inputPlane = value;
                ++_inputRevision;
            }
        }

        // 保留旧诊断代码的读取入口；Action 生命周期属于输入源，不再由控制器持有。
        public InputAction _moveAction => (MovementInputSource as UnityMovementInputSource)?.MovementAction;

        /// <summary>继承控制器的通用权限，并要求输入组件和对应 Action 此刻可用。</summary>
        public override bool CanSubmitMovement => base.CanSubmitMovement && IsSourceAvailable(MovementInputSource);

        private void Awake()
        {
            EnsureDefaultInputSource();
        }

        protected override void OnEnable()
        {
            EnsureDefaultInputSource();
            ObserveInputSource(MovementInputSource as UnityMovementInputSource);
            base.OnEnable();
        }

        protected override void OnDisable()
        {
            ObserveInputSource(null);
            base.OnDisable();
        }

        protected override void OnDestroy()
        {
            ObserveInputSource(null);
            base.OnDestroy();
        }

        public override void BeginPlay()
        {
            base.BeginPlay();
            EnsureDefaultInputSource();
        }

        private void EnsureDefaultInputSource()
        {
            if (_defaultInputSource != null)
            {
                return;
            }

            _defaultInputSource = GetComponent<UnityMovementInputSource>();
            // 已有 prefab 不会因为新增 RequireComponent 自动补组件，保留迁移兜底。
            if (_defaultInputSource == null)
            {
                _defaultInputSource = gameObject.AddComponent<UnityMovementInputSource>();
            }
        }

        /// <summary>
        /// 注入虚拟摇杆、回放或其他输入源；传 null 恢复 Inspector 配置或默认源。
        /// 不接管传入源的启用、销毁或资源所有权；更换源时立即清除旧移动意图。
        /// </summary>
        public void SetMovementInputSource(IMovementInputSource source)
        {
            StopSimulation();
            _runtimeInputSource = source;
            ++_inputRevision;
            ObserveInputSource(isActiveAndEnabled ? MovementInputSource as UnityMovementInputSource : null);
        }

        /// <summary>只监听当前 Unity 输入源的失效事件；切换、停用和销毁时解除旧订阅。</summary>
        private void ObserveInputSource(UnityMovementInputSource source)
        {
            if (ReferenceEquals(_observedInputSource, source))
            {
                return;
            }

            if (!ReferenceEquals(_observedInputSource, null))
            {
                _observedInputSource.InputInvalidated -= OnInputInvalidated;
            }

            _observedInputSource = source;
            if (_observedInputSource != null)
            {
                _observedInputSource.InputInvalidated += OnInputInvalidated;
            }
        }

        /// <summary>输入源被停用、销毁或切换 Action 时，立即废弃旧样本并停止身体。</summary>
        private void OnInputInvalidated()
        {
            ++_inputRevision;
            StopSimulation();
        }

        /// <summary>只解析来源，不接管来源生命周期；明确配置的错误来源也不静默替换为其他输入。</summary>
        private IMovementInputSource ResolveInputSource()
        {
            if (_runtimeInputSource != null)
            {
                return _runtimeInputSource;
            }

            if (!ReferenceEquals(_inputSourceComponent, null))
            {
                return _inputSourceComponent as IMovementInputSource;
            }

            return _defaultInputSource;
        }

        private static bool IsSourceAvailable(IMovementInputSource source)
        {
            if (source == null)
            {
                return false;
            }
            // interface 引用不会使用 Unity 的特殊判空，必须额外识别已销毁组件。
            if (source is Object unityObject && unityObject == null)
            {
                return false;
            }

            if (source is Behaviour behaviour && !behaviour.isActiveAndEnabled)
            {
                return false;
            }

            return !(source is UnityMovementInputSource unitySource) || unitySource.IsInputAvailable;
        }

        /// <summary>
        /// 在 World.Tick 读取设备并提交方向，不计算物理位移。
        /// 后续 FixedTick 可能执行零次或多次，始终使用最近一次有效的移动意图。
        /// </summary>
        public override void Tick(float deltaTime)
        {
            if (ControlledPawn == null)
            {
                return;
            }

            ObserveInputSource(isActiveAndEnabled ? MovementInputSource as UnityMovementInputSource : null);
            if (!CanSubmitMovement)
            {
                HandleMovement(Vector2.zero, deltaTime);
                return;
            }

            var pawn = ControlledPawn;
            var source = MovementInputSource;
            uint revision = _inputRevision;
            Vector2 input;
            try
            {
                input = source.ReadMovement();
            }
            catch
            {
                // 输入源异常时也不能让上一帧指令继续驱动角色。
                StopSimulation();
                throw;
            }
            // 自定义源可在读取中更换输入源、切换平面或触发夺舍，旧采样不能作用于新的目标。
            if (revision != _inputRevision || !ReferenceEquals(source, MovementInputSource) ||
                !ReferenceEquals(pawn, ControlledPawn))
            {
                return;
            }

            if (!CanSubmitMovement)
            {
                StopSimulation();
                return;
            }
            // 保留摇杆幅度，只限制超出单位长度的输入；松键的零值同样需要提交。
            HandleMovement(Vector2.ClampMagnitude(input, 1f), deltaTime);
        }

        /// <summary>
        /// 把输入平面转换为世界方向；LifeSurvivor 中 W / 摇杆上推对应世界 +Y。
        /// 这里不乘速度或 deltaTime，避免与移动执行器重复计算位移。
        /// </summary>
        protected virtual void HandleMovement(Vector2 input, float deltaTime)
        {
            Vector3 direction = _inputPlane == MovementInputPlane.XY
                ? new Vector3(input.x, input.y, 0f)
                : new Vector3(input.x, 0f, input.y);
            SubmitMovementInput(direction);
        }
    }
}
