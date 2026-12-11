using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>永久购买的正式资产，参与现有 CSV 预检、稳定 ID 更新及失败回滚。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/Permanent Offer")]
    public sealed class CombatPermanentOfferAsset : CombatDefinitionAsset
    {
        public PermanentOfferDefinition Data = new PermanentOfferDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (PermanentOfferDefinition)value.Copy();
    }
}
