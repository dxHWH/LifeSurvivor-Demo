using System;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    public enum SurvivalEffectSymbol
    {
        Diamond,
        Damage,
        Speed,
        Multishot,
        Pierce,
        Health,
        Pickup,
        Shield,
        Poison,
        Slow,
        Stun,
        Dodge,
        Grenade
    }

    /// <summary>按现有 Buff 资产关联中文名称和图标；纯表现配置不复制效果数值、期限或等级。</summary>
    [CreateAssetMenu(menuName = "LifeSurvivor/Effect Presentation")]
    public sealed class SurvivalEffectPresentation : ScriptableObject
    {
        [Serializable]
        public sealed class Entry
        {
            public CombatBuffAsset Buff;
            public string Name;
            public SurvivalEffectSymbol Symbol;
            public Sprite Icon;
            public bool Negative;
            [TextArea]
            public string Description;
        }

        public Entry[] Entries = Array.Empty<Entry>();

        public Entry Find(string buffId) => Array.Find(Entries, x => x.Buff != null && x.Buff.Data.Id == buffId);
    }
}
