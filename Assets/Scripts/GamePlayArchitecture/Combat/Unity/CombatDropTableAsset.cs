using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>由正式 CSV 导入维护的死亡奖励 SO；角色通过稳定 ID 引用，运行时读取本局 Catalog 副本。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/Drop Table")]
    public sealed class CombatDropTableAsset : CombatDefinitionAsset
    {
        public DropTableDefinition Data = new DropTableDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (DropTableDefinition)value.Copy();
    }
}
