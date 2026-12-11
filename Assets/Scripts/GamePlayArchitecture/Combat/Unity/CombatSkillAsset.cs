using UnityEngine;
namespace GamePlayArchitecture.Combat
{
    /// <summary>技能条目的目标、触发、顺序、条件，以及投递和冷却策略。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/Skill")]
    public sealed class CombatSkillAsset : CombatDefinitionAsset
    {
        public SkillDefinition Data = new SkillDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (SkillDefinition)value.Copy();
    }
}
