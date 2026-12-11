using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    public enum SurvivalEffectKind
    {
        RunUpgrade,
        PermanentUpgrade,
        Effect,
        Ammunition
    }

    /// <summary>一次刷新中的派生显示行；视图只保留键和控件，不保存这份数据来结算或递减时间。</summary>
    public sealed class SurvivalEffectRow
    {
        public string Key
        {
            get;
        }

        public string BuffId
        {
            get;
        }

        public GrowthDefinition Growth
        {
            get;
        }

        public SurvivalEffectKind Kind
        {
            get;
        }

        public int Level
        {
            get;
        }

        public long AmmunitionLevel
        {
            get;
        }

        public IReadOnlyList<SurvivalEffectRow> RelatedUpgrades
        {
            get;
        }

        public int SortGroup => Kind == SurvivalEffectKind.Ammunition ? -1 : (int)Kind;

        public ActiveBuffView[] Effects
        {
            get;
        }

        public double ExpiresAt => Effects.Length == 0 ? double.PositiveInfinity : Effects.Min(x => x.ExpiresAt);

        public bool Timed => !double.IsPositiveInfinity(ExpiresAt);

        public int Charges => Effects.Sum(x => x.Charges);

        internal SurvivalEffectRow(string key, string buff, GrowthDefinition growth, SurvivalEffectKind kind,
            int level, ActiveBuffView[] effects, long ammunitionLevel = 0, SurvivalEffectRow[] relatedUpgrades = null)
        {
            Key = key;
            BuffId = buff;
            Growth = growth;
            Kind = kind;
            Level = level;
            Effects = effects;
            AmmunitionLevel = ammunitionLevel;
            RelatedUpgrades = relatedUpgrades ?? Array.Empty<SurvivalEffectRow>();
        }

        // 专属强化仍是独立的真实 Buff；只把获得反馈关联到同一弹药图标，不合并成假层数。
        public bool AffectedBy(long handle) => handle != 0 && (Effects.Any(x => x.Handle == handle) ||
            RelatedUpgrades.Any(x => x.Effects.Any(e => e.Handle == handle)));

        public string BadgeAt(double now) => Kind == SurvivalEffectKind.Ammunition ? AmmunitionLevel + "级" :
            Kind != SurvivalEffectKind.Effect ? Level + "级" :
            Timed ? SurvivalEffectReader.Duration(ExpiresAt - now) : Charges > 0 ? Charges + "次" : "";
    }

    public static class SurvivalEffectReader
    {
        /// <summary>同 ID、同受益武器才合并。合并仅影响展示，不刷新期限、不累加效果或伪造叠层。</summary>
        public static List<SurvivalEffectRow> Read(ActiveBuffView[] active,
            IEnumerable<GrowthDefinition> run, IEnumerable<GrowthDefinition> permanent,
            IReadOnlyDictionary<string, int> runLevels, IReadOnlyDictionary<string, int> permanentLevels)
        {
            var groups = active.GroupBy(x => x.Definition.Id + "@" + x.Weapon.ToString(CultureInfo.InvariantCulture))
                .OrderBy(x => x.Min(e => e.Handle)).ToDictionary(x => x.Key, x => x.ToArray());
            var rows = new List<SurvivalEffectRow>();
            var runDefinitions = run.ToArray();
            AddGrowth(runDefinitions, SurvivalEffectKind.RunUpgrade, runLevels, groups, rows);
            AddGrowth(permanent, SurvivalEffectKind.PermanentUpgrade, permanentLevels, groups, rows);
            foreach (var pair in groups.OrderBy(x => x.Value.Min(e => e.Handle)))
            {
                rows.Add(new SurvivalEffectRow(pair.Key, pair.Value[0].Definition.Id, null,
                    SurvivalEffectKind.Effect, 0, pair.Value));
            }
            // 只读已提交且生效的弹药；互斥由成长入口负责，总等级仅用于显示专属强化进度。
            return rows.Select(row => row.Kind == SurvivalEffectKind.RunUpgrade && !string.IsNullOrEmpty(row.Growth.UnlockWeapon)
                ? new SurvivalEffectRow(row.Key, row.BuffId, row.Growth, SurvivalEffectKind.Ammunition, row.Level, row.Effects,
                    RunGrowthRules.TotalLevel(runDefinitions, runLevels, row.Growth.UnlockWeapon),
                    rows.Where(x => x.Kind == SurvivalEffectKind.RunUpgrade && x.Growth.RequiredWeapon == row.Growth.UnlockWeapon).ToArray())
                : row).OrderBy(row => row.SortGroup).ToList();
        }

        /// <summary>HUD 每种弹药只占一格；专属强化在该格详情及暂停页保留，其他强化和临时效果照常显示。</summary>
        public static List<SurvivalEffectRow> HudRows(IReadOnlyCollection<SurvivalEffectRow> rows)
        {
            var grouped = new HashSet<string>(rows.Where(x => x.Kind == SurvivalEffectKind.Ammunition).Select(x => x.Growth.UnlockWeapon));
            return rows.Where(x => string.IsNullOrEmpty(x.Growth?.RequiredWeapon) || !grouped.Contains(x.Growth.RequiredWeapon)).ToList();
        }

        private static void AddGrowth(IEnumerable<GrowthDefinition> definitions, SurvivalEffectKind kind,
            IReadOnlyDictionary<string, int> levels, Dictionary<string, ActiveBuffView[]> groups,
            List<SurvivalEffectRow> rows)
        {
            foreach (var growth in definitions)
            {
                int level = levels != null && levels.TryGetValue(growth.Id, out int stored) ? stored : 0;
                var matching = groups.Where(x => x.Value[0].Definition.Id == growth.Buff).ToArray();
                foreach (var pair in matching)
                {
                    // 局内与永久强化均只显示已获得且生效的项目；0 级不占状态栏和详情格子。
                    if (level > 0)
                    {
                        rows.Add(new SurvivalEffectRow("growth:" + growth.Id + "@" + pair.Value[0].Weapon,
                            growth.Buff, growth, kind, level, pair.Value));
                    }
                    // 成长项目由原等级决定是否显示，不能在 0 级时回落成普通 Buff 图标。
                    groups.Remove(pair.Key);
                }
            }
        }

        public static string Duration(double seconds)
        {
            int whole = (int)Math.Min(int.MaxValue, Math.Ceiling(Math.Max(0, seconds)));
            return whole >= 60 ? whole / 60 + ":" + (whole % 60).ToString("00") : whole + "秒";
        }
    }
}
