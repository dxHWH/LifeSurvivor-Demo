using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>已发生的接触伤害表现快照；出生身份和序号只用于拒绝旧通知，不参与伤害去重。</summary>
    public readonly struct EnemyContactImpact
    {
        public readonly CombatIdentity Source;
        public readonly long Sequence;
        public readonly Vector2 Direction;
        public readonly double Time;
        public readonly bool IsDash;

        public EnemyContactImpact(CombatIdentity source, long sequence, Vector2 direction, double time, bool isDash)
        {
            Source = source;
            Sequence = sequence;
            Direction = direction;
            Time = time;
            IsDash = isDash;
        }
    }

    /// <summary>表现接收端不能确认、延迟或取消攻击；伤害结算完成后才收到通知。</summary>
    public interface IEnemyAttackPresentation
    {
        void OnContactImpact(EnemyContactImpact impact);
        void ResetEnemyPresentation();
    }
}
