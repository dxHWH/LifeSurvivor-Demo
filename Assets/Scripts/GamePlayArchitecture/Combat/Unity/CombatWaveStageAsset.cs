using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>怪潮阶段配置资产；正式 CSV 导入更新，运行时读取 Catalog 副本。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/WaveStage")]
    public sealed class CombatWaveStageAsset : CombatDefinitionAsset
    {
        public WaveStageDefinition Data = new WaveStageDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (WaveStageDefinition)value.Copy();
    }
}
