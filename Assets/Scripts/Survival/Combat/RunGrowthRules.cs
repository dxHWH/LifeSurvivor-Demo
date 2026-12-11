using System;
using System.Collections.Generic;
using System.Linq;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>候选与提交共用互斥规则：本局只能选定一种特殊弹药，专属强化仅对该弹种开放。</summary>
    public static class RunGrowthRules
    {
        public static bool CanChoose(GrowthDefinition growth, int level, string selectedWeapon)
            => (!growth.HasLevelCap || level < growth.LevelCap) &&
               (string.IsNullOrEmpty(growth.UnlockWeapon) || string.IsNullOrEmpty(selectedWeapon)) &&
               (string.IsNullOrEmpty(growth.RequiredWeapon) || growth.RequiredWeapon == selectedWeapon);

        /// <summary>仅供图标累计解锁与专属等级，不据此更换弹种。</summary>
        public static long TotalLevel(IEnumerable<GrowthDefinition> definitions, IReadOnlyDictionary<string, int> levels, string weapon)
            => string.IsNullOrEmpty(weapon) ? 0 : definitions.Where(x => x.UnlockWeapon == weapon || x.RequiredWeapon == weapon).Sum(x => (long)Level(levels, x.Id));

        private static int Level(IReadOnlyDictionary<string, int> levels, string id)
            => levels.TryGetValue(id, out int level) ? Math.Max(0, level) : 0;
    }
}
