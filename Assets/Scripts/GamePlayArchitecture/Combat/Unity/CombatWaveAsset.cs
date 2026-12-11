using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>怪潮时间表配置资产；正式 CSV 导入更新，运行时读取 Catalog 副本。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/Wave")]
    public sealed class CombatWaveAsset : CombatDefinitionAsset
    {
        public WaveDefinition Data = new WaveDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (WaveDefinition)value.Copy();
    }
}
