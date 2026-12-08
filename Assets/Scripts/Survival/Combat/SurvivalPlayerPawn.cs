using GamePlayArchitecture;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>保留 APawn 的输入/物理流程，只追加生存战斗权限；死亡或结束后输入不再重新启动刚体。</summary>
    public sealed class SurvivalPlayerPawn : APawn
    {
        private CombatantBehaviour _combat;
        public override bool CanMove
        {
            get
            {
                if (_combat == null) _combat = GetComponent<CombatantBehaviour>();
                return base.CanMove && _combat != null && _combat.Target.IsAlive && _combat.Session != null && _combat.Session.CanFight;
            }
        }
        protected override void OnRetire() { GetComponent<CombatantBehaviour>()?.Close(); base.OnRetire(); }
        protected override void OnPoolAcquire() { base.OnPoolAcquire(); GetComponent<CombatantBehaviour>()?.Close(); }
        protected override void OnPoolRelease() { GetComponent<CombatantBehaviour>()?.Close(); base.OnPoolRelease(); }
    }
}
