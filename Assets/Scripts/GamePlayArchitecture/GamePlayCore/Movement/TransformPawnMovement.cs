using UnityEngine;

namespace GamePlayArchitecture
{
    /// <summary>无刚体对象的直接位移，适用于不需要物理解算的玩法；不提供墙体阻挡或碰撞滑动。</summary>
    public sealed class TransformPawnMovement : PawnMovement
    {
        public override TickPhases RequiredTickPhase => TickPhases.Update;

        // 禁止用 Transform 移动挂有刚体的对象，避免与物理引擎争夺位置导致颤抖。
        protected override bool CanDrive => GetComponent<Rigidbody>() == null && GetComponent<Rigidbody2D>() == null;

        protected override void ApplyMovement(Vector3 input, float deltaTime)
        {
            transform.position += input * MoveSpeed * deltaTime;
        }
    }
}
