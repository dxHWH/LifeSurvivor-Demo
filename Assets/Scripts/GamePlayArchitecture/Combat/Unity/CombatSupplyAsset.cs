using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>补给 SO 参与原 CSV 导入事务；图标为非表字段，重新导入仍保留美术引用。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/Supply")]
    public sealed class CombatSupplyAsset : CombatDefinitionAsset
    {
        public SupplyDefinition Data = new SupplyDefinition();
        public Sprite Icon;

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (SupplyDefinition)value.Copy();
    }
}
