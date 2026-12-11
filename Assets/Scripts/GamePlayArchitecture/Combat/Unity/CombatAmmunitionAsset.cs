using System;
using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    [CreateAssetMenu(menuName = "Gameplay/Combat/Ammunition")]
    public sealed class CombatAmmunitionAsset : CombatDefinitionAsset
    {
        public AmmunitionDefinition Data = new AmmunitionDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (AmmunitionDefinition)value.Copy();
    }
}
