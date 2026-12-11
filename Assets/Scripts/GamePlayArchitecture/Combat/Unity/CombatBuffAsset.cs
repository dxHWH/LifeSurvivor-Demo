using UnityEngine;
namespace GamePlayArchitecture.Combat
{
    /// <summary>统一效果定义：持续修饰、无敌、伤害与治疗都由此配置。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/Buff")]
    public sealed class CombatBuffAsset : CombatDefinitionAsset
    {
        public BuffDefinition Data = new BuffDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (BuffDefinition)value.Copy();
    }
}
