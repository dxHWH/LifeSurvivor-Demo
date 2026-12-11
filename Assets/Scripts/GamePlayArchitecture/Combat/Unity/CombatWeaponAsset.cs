using UnityEngine;
namespace GamePlayArchitecture.Combat
{
    /// <summary>武器基础属性与技能引用 ID；同种武器的多个运行实例分别接收专属成长。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/Weapon")]
    public sealed class CombatWeaponAsset : CombatDefinitionAsset
    {
        public WeaponDefinition Data = new WeaponDefinition();

        public override Definition Definition => Data;

        public override void SetDefinition(Definition value) => Data = (WeaponDefinition)value.Copy();
    }
}
