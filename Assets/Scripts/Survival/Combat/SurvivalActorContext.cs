using System;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>本次出生的战斗、表现与技能接线。只引用原状态，不复制生命、库存、等级或计时。</summary>
    public sealed class SurvivalActorContext : CombatActorContext
    {
        public ATopDownGameMode GameMode
        {
            get;
        }

        public double DashDamageScale
        {
            get;
        }

        public SurvivalActorContext(CombatantBehaviour combat, ACombatSessionBehaviour session,
            Action<Combatant> beforeFill = null, Action<CombatantBehaviour> afterCreate = null,
            double dashDamageScale = 1, ATopDownGameMode gameMode = null) : base(combat, session, beforeFill, afterCreate)
        {
            GameMode = gameMode;
            DashDamageScale = dashDamageScale;
        }

        internal new static SurvivalActorContext Require(ActorComponentContext context, AActor owner)
        {
            var run = CombatActorContext.Require(context, owner) as SurvivalActorContext;
            if (run == null)
            {
                throw new InvalidOperationException("生存技能需要本次 SurvivalActorContext。");
            }

            return run;
        }
    }
}
