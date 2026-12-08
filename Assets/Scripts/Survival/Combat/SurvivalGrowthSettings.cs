using System;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>生存玩法可选择的成长列表及升级治疗引用；收益、上限都在通用定义中，不复制数值。</summary>
    [CreateAssetMenu(menuName = "LifeSurvivor/Growth Settings")]
    public sealed class SurvivalGrowthSettings : ScriptableObject
    {
        public CombatGrowthAsset[] Permanent = Array.Empty<CombatGrowthAsset>();
        public CombatGrowthAsset[] RunUpgrades = Array.Empty<CombatGrowthAsset>();
        public CombatBuffAsset LevelHeal;
    }
}
