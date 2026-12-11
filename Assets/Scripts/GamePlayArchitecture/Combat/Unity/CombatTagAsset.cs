using UnityEngine;
namespace GamePlayArchitecture.Combat
{
    /// <summary>标签定义与其他定义一样进入 Catalog；直接编辑 SO 或经 CSV 导入均走统一校验。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/Tag")]
    public sealed class CombatTagAsset : CombatDefinitionAsset
    {
        public TagDefinition Data = new TagDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition definition) => Data = (TagDefinition)definition.Copy();
    }
}
