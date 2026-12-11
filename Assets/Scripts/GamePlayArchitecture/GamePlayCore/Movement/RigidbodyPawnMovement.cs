using UnityEngine;

namespace GamePlayArchitecture
{
    public enum MovementPlane
    {
        XZ,
        XY
    }

    /// <summary>
    /// 三维刚体的平面移动，仅在 World.FixedTick 执行。
    /// Dynamic 刚体设置平面速度并保留平面外速度；Kinematic 使用 MovePosition，不承担碰撞滑动解算。
    /// 重力、约束、插值等由具体玩法配置，本组件不强制 SoulDecay 的锁 Y、无重力设置。
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public sealed class RigidbodyPawnMovement : PawnMovement
    {
        [SerializeField]
        private MovementPlane _plane = MovementPlane.XZ;
        private Rigidbody _body;

        public MovementPlane Plane
        {
            get => _plane;
            set
            {
                if (_plane == value)
                {
                    return;
                }

                StopMovement();
                _plane = value;
            }
        }

        public override TickPhases RequiredTickPhase => TickPhases.Fixed;

        private Rigidbody Body => _body != null ? _body : (_body = GetComponent<Rigidbody>());

        protected override bool CanDrive => Body != null;

        protected override void InitializeBackend() => _body = GetComponent<Rigidbody>();

        protected override Vector3 ProjectInput(Vector3 input)
        {
            return _plane == MovementPlane.XZ ? new Vector3(input.x, 0f, input.z) : new Vector3(input.x, input.y, 0f);
        }

        protected override void ApplyMovement(Vector3 input, float deltaTime)
        {
            Vector3 velocity = input * MoveSpeed;
            if (Body.isKinematic)
            {
                Body.MovePosition(Body.position + velocity * deltaTime);
                return;
            }
            // 零输入停止受控平面，仍允许重力等在未受控轴上起作用。
            Vector3 previous = Body.velocity;
            if (_plane == MovementPlane.XZ)
            {
                velocity.y = previous.y;
            }
            else
            {
                velocity.z = previous.z;
            }

            Body.velocity = velocity;
        }

        protected override void StopBackend()
        {
            if (Body == null)
            {
                return;
            }

            if (Body.isKinematic)
            {
                // MovePosition 等到物理步才执行；用当前位置覆盖排队目标，避免解绑后多走一步。
                Body.MovePosition(Body.position);
                return;
            }
            Body.velocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
        }
    }
}
