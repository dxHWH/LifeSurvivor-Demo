using GamePlayArchitecture;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>保留 APawn 的输入/物理流程，只追加生存战斗权限；死亡或结束后输入不再重新启动刚体。</summary>
    public sealed class SurvivalPlayerPawn : APawn
    {
        private CombatantBehaviour _combat;
        private PlayerSkills _skills;
        internal void BindSkills(PlayerSkills skills) => _skills = skills;
        public override bool CanMove
        {
            get
            {
                if (_combat == null) _combat = GetComponent<CombatantBehaviour>();
                return base.CanMove && _combat != null && _combat.Target.IsAlive && _combat.Session != null && _combat.Session.CanFight;
            }
        }
        public override void FixedTick(float deltaTime)
        {
            var movement = Movement;
            if (_skills == null || movement == null || !_skills.TryDodgeMovement(deltaTime, out var direction, out float speed))
            { base.FixedTick(deltaTime); return; }
            // 闪避是一次固定方向的运动请求，不更改角色 StatSet；临时给原执行器速度后立即恢复。
            // 普通输入仍由 Controller 持有，暂停/失去控制仍经过原 CanMove 校验。
            var input = movement.InputDirection; float previousSpeed = movement.MoveSpeed;
            try { movement.MoveSpeed = speed; SetMovementInput(direction); base.FixedTick(deltaTime); }
            finally { movement.MoveSpeed = previousSpeed; SetMovementInput(input); }
        }
        protected override void OnRetire() { GetComponent<CombatantBehaviour>()?.Close(); base.OnRetire(); }
        protected override void OnPoolAcquire() { base.OnPoolAcquire(); GetComponent<CombatantBehaviour>()?.Close(); }
        protected override void OnPoolRelease() { GetComponent<CombatantBehaviour>()?.Close(); base.OnPoolRelease(); }
    }
}
