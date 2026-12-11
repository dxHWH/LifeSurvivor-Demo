using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GamePlayArchitecture
{
    /// <summary>
    /// Unity Input System 适配器。未指定 Action 时使用自有的 WASD、方向键和手柄左摇杆输入。
    /// 指定的外部 Action 由 PlayerInput 或调用者启用，本组件仅借读，不修改其启用状态或销毁它。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UnityMovementInputSource : MonoBehaviour, IMovementInputSource
    {
        [SerializeField, Tooltip("可选 Vector2 Action，由 PlayerInput 或调用者启用；留空使用默认键盘/手柄绑定。")]
        private InputActionReference _actionReference;
        // 只拥有自己创建的默认 Action；外部资源引用仅借读，不能由本组件释放。
        private InputAction _defaultAction;
        private bool _destroyed;

        /// <summary>输入配置或可用状态改变，通知使用者立即丢弃上一次采样的移动意图。</summary>
        public event Action InputInvalidated;

        /// <summary>更换输入配置时释放自有默认绑定，并通知控制器清除已缓存的移动意图。</summary>
        public InputActionReference ActionReference
        {
            get => _actionReference;
            set
            {
                if (_destroyed || _actionReference == value)
                {
                    return;
                }

                ReleaseDefaultAction();
                _actionReference = value;
                if (_actionReference == null && isActiveAndEnabled)
                {
                    EnsureDefaultAction();
                }

                InputInvalidated?.Invoke();
            }
        }

        /// <summary>优先返回外部 Action；没有外部引用时才懒创建默认键盘和手柄绑定。</summary>
        public InputAction MovementAction
        {
            get
            {
                if (_destroyed)
                {
                    return null;
                }

                if (_actionReference != null)
                {
                    // 也覆盖运行时通过 Inspector 切换引用的情况。
                    ReleaseDefaultAction();
                    return _actionReference.action;
                }
                return EnsureDefaultAction();
            }
        }

        /// <summary>禁用组件或禁用外部 Action 时，Pawn 在下次移动阶段前即可拒绝旧输入。</summary>
        public bool IsInputAvailable => isActiveAndEnabled && MovementAction != null && MovementAction.enabled;

        /// <summary>设备无效或 Action 未启用时返回零；不把手柄的小幅输入归一化为全速。</summary>
        public Vector2 ReadMovement()
        {
            return IsInputAvailable ? MovementAction.ReadValue<Vector2>() : Vector2.zero;
        }

        /// <summary>首次需要默认输入时创建一次；之后复用 Action，避免每帧创建输入资源。</summary>
        private InputAction EnsureDefaultAction()
        {
            if (_defaultAction != null)
            {
                return _defaultAction;
            }

            _defaultAction = new InputAction("Move", InputActionType.Value, expectedControlType: "Vector2");
            // 键盘把四个方向合成 Vector2，手柄直接读取 leftStick；两者输出同一类移动意图。
            _defaultAction.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w")
                .With("Up", "<Keyboard>/upArrow")
                .With("Down", "<Keyboard>/s")
                .With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/a")
                .With("Left", "<Keyboard>/leftArrow")
                .With("Right", "<Keyboard>/d")
                .With("Right", "<Keyboard>/rightArrow");
            _defaultAction.AddBinding("<Gamepad>/leftStick");
            if (isActiveAndEnabled)
            {
                _defaultAction.Enable();
            }

            return _defaultAction;
        }

        private void OnEnable()
        {
            if (_destroyed)
            {
                return;
            }

            if (_actionReference == null)
            {
                EnsureDefaultAction().Enable();
            }
        }

        private void OnDisable()
        {
            // 仅停用自有 Action，不影响可能由其他控制器共用的外部 ActionMap。
            _defaultAction?.Disable();
            InputInvalidated?.Invoke();
        }

        private void OnDestroy()
        {
            // 销毁后即使旧托管引用仍被访问，也不能通过属性再次创建 InputAction。
            _destroyed = true;
            ReleaseDefaultAction();
            InputInvalidated?.Invoke();
            InputInvalidated = null;
        }

        /// <summary>仅释放本组件创建的 Action；外部 PlayerInput 或 ActionMap 的所有权保持不变。</summary>
        private void ReleaseDefaultAction()
        {
            if (_defaultAction == null)
            {
                return;
            }

            _defaultAction.Disable();
            _defaultAction.Dispose();
            _defaultAction = null;
        }
    }
}
