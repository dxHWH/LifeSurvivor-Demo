using UnityEngine;
namespace GamePlayArchitecture.Combat
{
    /// <summary>属性单位、运算许可、边界开关与取整策略。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/Stat")]
    public sealed class CombatStatAsset : CombatDefinitionAsset
    {
        public StatDefinition Data = new StatDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (StatDefinition)value.Copy();
    }
}
