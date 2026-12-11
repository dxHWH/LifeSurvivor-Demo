using UnityEngine;
namespace GamePlayArchitecture.Combat
{
    /// <summary>成长等级上限与累计贡献算法。永久存档和局内等级由玩法保存，不写入此资产。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/Growth")]
    public sealed class CombatGrowthAsset : CombatDefinitionAsset
    {
        public GrowthDefinition Data = new GrowthDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (GrowthDefinition)value.Copy();
    }
}
