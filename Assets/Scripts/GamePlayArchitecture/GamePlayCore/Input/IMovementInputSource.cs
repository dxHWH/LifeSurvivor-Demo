using UnityEngine;

namespace GamePlayArchitecture
{
    /// <summary>
    /// 提供二维移动输入；控制器负责映射到世界方向，移动组件负责执行。
    /// 无输入时返回零，模拟摇杆应保留输入幅度。源的生命周期由创建者管理。
    /// </summary>
    public interface IMovementInputSource
    {
        /// <summary>
        /// 读取当前方向：x 为左右，y 为前后或上下，由控制器决定世界平面。
        /// 例如 (0.5, 0) 表示半幅度向右；该值不是坐标、速度或本帧位移。
        /// </summary>
        Vector2 ReadMovement();
    }
}
