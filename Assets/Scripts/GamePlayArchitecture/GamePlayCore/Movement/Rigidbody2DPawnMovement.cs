using UnityEngine;

namespace GamePlayArchitecture
{
    /// <summary>2D 顶视 XY 移动，控制 X、Y 两轴；横版跳跃与重力移动需另写执行器。</summary>
    [RequireComponent(typeof(Rigidbody2D))]
    public sealed class Rigidbody2DPawnMovement : PawnMovement
    {
        private Rigidbody2D _body;

        // 非激活池对象也可能先调用停止逻辑，因此属性提供懒缓存，不能只等 OnEnable。
        private Rigidbody2D Body => _body != null ? _body : (_body = GetComponent<Rigidbody2D>());

        /// <summary>物理移动仅由 World.FixedTick 经 APawn 转发，不在普通 Tick 重复写刚体。</summary>
        public override TickPhases RequiredTickPhase => TickPhases.Fixed;

        // Static 刚体不接受该执行器驱动；退出玩法后 simulated=false 也会立即阻止移动。
        protected override bool CanDrive => Body != null && Body.bodyType != RigidbodyType2D.Static && Body.simulated;

        protected override void InitializeBackend() => _body = GetComponent<Rigidbody2D>();

        protected override Vector3 ProjectInput(Vector3 input) => new Vector3(input.x, input.y, 0f);

        /// <summary>将世界 XY 方向转换成速度，并按刚体类型使用正确的物理驱动方式。</summary>
        protected override void ApplyMovement(Vector3 input, float deltaTime)
        {
            // Dynamic 接收“单位/秒”的速度，由物理引擎积分，赋速度时不再乘 deltaTime。
            // Kinematic 的 MovePosition 接收目标位置，所以需要速度 × 物理步长计算位移。
            Vector2 velocity = new Vector2(input.x, input.y) * MoveSpeed;
            if (Body.bodyType == RigidbodyType2D.Kinematic)
            {
                Body.MovePosition(Body.position + velocity * deltaTime);
            }
            else
            {
                Body.velocity = velocity;
            }
        }

        /// <summary>停止受控平移和旋转；用于失去控制、暂停、停用、退出玩法和池重置。</summary>
        protected override void StopBackend()
        {
            if (Body == null || Body.bodyType == RigidbodyType2D.Static)
            {
                return;
            }
            // 清零 velocity 不会取消已排队的 MovePosition，需要同时覆盖它的目标。
            if (Body.bodyType == RigidbodyType2D.Kinematic)
            {
                Body.MovePosition(Body.position);
            }

            Body.velocity = Vector2.zero;
            Body.angularVelocity = 0f;
        }
    }
}
