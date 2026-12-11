using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 敌人退休前捕获的纯值通知。保存本次出生、死亡位置与本局配置 ID，订阅者无需持有可被池复用的 Pawn。
    /// 主动回收、结束清理和 AI 解绑不会发送此通知。
    /// </summary>
    public readonly struct EnemyDeath
    {
        public readonly DamageResult Result;
        public readonly Vector3 Position;
        public readonly string DropTableId;
        public readonly EnemyKind Kind;

        public EnemyDeath(DamageResult result, Vector3 position, string dropTableId, EnemyKind kind = EnemyKind.Normal)
        {
            Result = result;
            Position = position;
            DropTableId = dropTableId;
            Kind = kind;
        }
    }
}
