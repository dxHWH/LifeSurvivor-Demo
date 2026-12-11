using UnityEngine;
namespace GamePlayArchitecture.Combat
{
    /// <summary>角色的基础属性和出生生命策略；当前生命与受伤状态只保存在 Combatant。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/Character")]
    public sealed class CombatCharacterAsset : CombatDefinitionAsset
    {
        public CharacterDefinition Data = new CharacterDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (CharacterDefinition)value.Copy();
    }
}
