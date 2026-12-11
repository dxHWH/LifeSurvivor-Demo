using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    [CreateAssetMenu(menuName = "Gameplay/Combat/Player Skills")]
    public sealed class CombatPlayerSkillAsset : CombatDefinitionAsset
    {
        public PlayerSkillDefinition Data = new PlayerSkillDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (PlayerSkillDefinition)value.Copy();
    }
}
