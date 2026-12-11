using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>局内升级配置资产；正式 CSV 导入更新，运行时读取 Catalog 副本。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/RunLevel")]
    public sealed class CombatRunLevelAsset : CombatDefinitionAsset
    {
        public RunLevelDefinition Data = new RunLevelDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (RunLevelDefinition)value.Copy();
    }
}
