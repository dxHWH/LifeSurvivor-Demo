using UnityEngine;
namespace GamePlayArchitecture.Combat
{
    /// <summary>防御、减伤、阵营及周期预算；创建后填写 Data，和表导入共用校验。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/Rules")]
    public sealed class CombatRulesAsset : CombatDefinitionAsset
    {
        public RulesDefinition Data = new RulesDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (RulesDefinition)value.Copy();
    }
}
