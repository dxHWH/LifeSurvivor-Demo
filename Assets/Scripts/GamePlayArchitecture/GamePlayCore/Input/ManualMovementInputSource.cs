using UnityEngine;

namespace GamePlayArchitecture
{
    /// <summary>
    /// 由 UI 虚拟摇杆、拖拽或其他脚本写入二维输入，供控制器按同一接口读取。
    /// 松开操作时调用 ClearInput；组件禁用和对象回收时也会清除旧输入。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ManualMovementInputSource : MonoBehaviour, IMovementInputSource
    {
        private Vector2 _input;

        public void SetInput(Vector2 input)
        {
            _input = isActiveAndEnabled ? Vector2.ClampMagnitude(input, 1f) : Vector2.zero;
        }

        public void ClearInput()
        {
            _input = Vector2.zero;
        }

        public Vector2 ReadMovement()
        {
            return isActiveAndEnabled ? _input : Vector2.zero;
        }

        private void OnDisable()
        {
            ClearInput();
        }
    }
}
