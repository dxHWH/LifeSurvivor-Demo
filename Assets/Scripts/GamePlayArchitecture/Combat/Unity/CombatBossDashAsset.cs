using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>Boss 冲刺配置资产；正式 CSV 导入更新，运行时读取 Catalog 副本。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/BossDash")]
    public sealed class CombatBossDashAsset : CombatDefinitionAsset
    {
        public BossDashDefinition Data = new BossDashDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (BossDashDefinition)value.Copy();
    }
}
