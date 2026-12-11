using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace GamePlayArchitecture.Combat
{
    public sealed class ConfigurationException : Exception
    {
        public readonly IReadOnlyList<string> Errors;

        public ConfigurationException(IReadOnlyList<string> errors) : base(string.Join("\n", errors))
        {
            Errors = errors;
        }
    }

    /// <summary>SO 直接编辑、CSV 预检、运行实例都经过同一校验器。失败时不能创建半有效 Catalog。</summary>
    public sealed partial class CombatCatalog
    {
        private readonly Dictionary<string, Definition> _definitions;
        private readonly Dictionary<StatRole, StatDefinition> _roles;

        public RulesDefinition Rules
        {
            get;
        }

        public GameplayTagRegistry Tags
        {
            get;
        }

        public CombatCatalog(IEnumerable<Definition> definitions)
        {
            var input = definitions.ToArray();
            var errors = Validate(input);
            if (errors.Count != 0)
            {
                throw new ConfigurationException(errors);
            }

            _definitions = input.Select(x => x.Copy()).ToDictionary(x => x.Id, StringComparer.Ordinal);
            _roles = _definitions.Values.OfType<StatDefinition>().Where(x => x.Role != StatRole.Custom).ToDictionary(x => x.Role);
            Rules = _definitions.Values.OfType<RulesDefinition>().Single();
            Tags = new GameplayTagRegistry(All<TagDefinition>());
        }

        public T Get<T>(string id) where T : Definition
        {
            if (id != null && _definitions.TryGetValue(id, out var item) && item is T typed)
            {
                return typed;
            }

            throw new InvalidOperationException("Missing " + typeof(T).Name + ": " + id);
        }

        public StatDefinition Stat(StatRole role) => _roles[role];

        public IEnumerable<T> All<T>() where T : Definition => _definitions.Values.OfType<T>();

        public static List<string> Validate(IEnumerable<Definition> definitions)
        {
            var errors = new List<string>();
            var items = definitions.ToArray();
            var byId = new Dictionary<string, Definition>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                if (item == null)
                {
                    errors.Add("<null>: definition is missing");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(item.Id) || item.Id.Any(c => !(char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.')))
                {
                    errors.Add(item.Id + ".Id: use a stable ID containing letters, digits, '_', '-' or '.'");
                }
                else if (byId.ContainsKey(item.Id))
                {
                    errors.Add(item.Id + ".Id: duplicate ID");
                }
                else
                {
                    byId.Add(item.Id, item);
                }

                ValidateFields(item, item.Id ?? "<empty>", errors);
            }
            // 先完成结构检查，避免缺失数组引发异常、掩盖有用的字段诊断。
            if (errors.Count != 0)
            {
                return errors;
            }

            ValidateAbilitiesAndTags(items, byId, errors);
            Action<string, string, bool, string> need = (id, field, ok, reason) =>
{
    if (!ok)
    {
        errors.Add(id + "." + field + ": " + reason);
    }
};
            Func<string, Type, bool> exists = (id, type) => id != null && byId.TryGetValue(id, out var value) && type.IsInstanceOfType(value);
            var roles = new Dictionary<StatRole, StatDefinition>();
            foreach (var stat in items.OfType<StatDefinition>())
            {
                if (stat.Role != StatRole.Custom)
                {
                    need(stat.Id, "Role", !roles.ContainsKey(stat.Role), "duplicate semantic role");
                    roles[stat.Role] = stat;
                }
                need(stat.Id, "Maximum", !stat.HasMinimum || !stat.HasMaximum || stat.Minimum <= stat.Maximum, "maximum is below minimum");
                if (stat.Role == StatRole.MaxHealth)
                {
                    need(stat.Id, "Minimum", stat.HasMinimum && stat.Minimum > 0, "health must have a positive minimum");
                }

                if (stat.Role == StatRole.CritChance)
                {
                    need(stat.Id, "Minimum", stat.HasMinimum && stat.Minimum >= 0, "probability minimum must be >= 0");
                    need(stat.Id, "Maximum", stat.HasMaximum && stat.Maximum <= 1, "probability maximum must be <= 1");
                    need(stat.Id, "AllowPercent", !stat.AllowPercent, "crit chance uses flat percentage points");
                }
                if (stat.Role == StatRole.CritMultiplier)
                {
                    need(stat.Id, "Minimum", stat.HasMinimum && stat.Minimum >= 1, "critical multiplier minimum must be >= 1");
                }

                if (new[]
                {
                    StatRole.Defense,
                    StatRole.Attack,
                    StatRole.AttackFrequency,
                    StatRole.ExtraPierce,
                    StatRole.MoveSpeed,
                    StatRole.PickupRadius
                }.Contains(stat.Role))
                {
                    need(stat.Id, "Minimum", stat.HasMinimum && stat.Minimum >= 0, "this algorithm requires a nonnegative minimum");
                }

                if (stat.Role == StatRole.ProjectileCount || stat.Role == StatRole.ExtraPierce)
                {
                    need(stat.Id, "Rounding", stat.Rounding == RoundingPolicy.Floor, "counts require floor rounding");
                    need(stat.Id, "Minimum", stat.HasMinimum && stat.Minimum >= (stat.Role == StatRole.ProjectileCount ? 1 : 0) && stat.Minimum == Math.Floor(stat.Minimum), "invalid count minimum");
                    need(stat.Id, "Maximum", !stat.HasMaximum || (stat.Maximum <= int.MaxValue - 1 && stat.Maximum == Math.Floor(stat.Maximum)), "count maximum must fit int");
                }
                if (stat.Role == StatRole.Range || stat.Role == StatRole.ProjectileSpeed)
                {
                    need(stat.Id, "Minimum", stat.HasMinimum && stat.Minimum > 0, "delivery requires a positive minimum");
                }
            }
            foreach (StatRole role in Enum.GetValues(typeof(StatRole)))
            {
                if (role != StatRole.Custom)
                {
                    need("catalog", "Stats", roles.ContainsKey(role), "missing role " + role);
                }
            }

            var rules = items.OfType<RulesDefinition>().ToArray();
            need("catalog", "Rules", rules.Length == 1, "exactly one rules definition is required");
            foreach (var rule in rules)
            {
                need(rule.Id, "DefenseK", rule.DefenseK > 0, "K must be positive");
                need(rule.Id, "ReductionCap", rule.ReductionCap >= 0 && rule.ReductionCap < 1, "cap must be in [0,1)");
                need(rule.Id, "PeriodBudget", rule.PeriodBudget > 0, "budget must be positive");
                need(rule.Id, "ProjectilePoolCapacity", rule.ProjectilePoolCapacity > 0 && rule.ProjectilePoolInitial >= 0 && rule.ProjectilePoolInitial <= rule.ProjectilePoolCapacity, "invalid projectile pool capacities");
                var pairs = new HashSet<string>();
                foreach (var pair in rule.HostilePairs)
                {
                    need(rule.Id, "HostilePairs", !string.IsNullOrWhiteSpace(pair.Attacker) && !string.IsNullOrWhiteSpace(pair.Target) && pairs.Add(pair.Attacker + "\n" + pair.Target), "invalid or duplicate faction pair");
                }
            }
            foreach (var item in items)
            {
                // 所有 ID 建表后再运行项目扩展，保证跨定义引用也能正常校验。
                bool handled = false;
                ValidateProjectDefinition(item, byId, errors, ref handled);
                if (handled)
                {
                    continue;
                }

                if (item is CharacterDefinition character)
                {
                    need(item.Id, "Faction", !string.IsNullOrWhiteSpace(character.Faction), "required");
                    ValidateBases(item.Id, character.Stats, byId, errors);
                    foreach (var role in roles.Values)
                    {
                        need(item.Id, "Stats", character.Stats.Any(x => x.Stat == role.Id), "missing base " + role.Id);
                    }

                    need(item.Id, "InitialHealthFraction", character.InitialHealthFraction > 0 && character.InitialHealthFraction <= 1, "fraction must be in (0,1]");
                    need(item.Id, "BaseReduction", character.BaseReduction >= 0 && rules.Length == 1 && character.BaseReduction <= rules[0].ReductionCap, "invalid base reduction");
                    if (!string.IsNullOrEmpty(character.HurtInvulnerabilityBuff))
                    {
                        need(item.Id, "HurtInvulnerabilityBuff", exists(character.HurtInvulnerabilityBuff, typeof(BuffDefinition)) && ((BuffDefinition)byId[character.HurtInvulnerabilityBuff]).Invulnerable, "must reference an invulnerability Buff");
                    }
                }
                else if (item is WeaponDefinition weapon)
                {
                    ValidateBases(item.Id, weapon.Stats, byId, errors);
                    need(item.Id, "Skill", exists(weapon.Skill, typeof(SkillDefinition)), "unknown skill");
                }
                else if (item is BuffDefinition buff)
                {
                    need(item.Id, "Charges", buff.Charges >= 0 && (buff.Lifetime != BuffLifetime.Instant || (buff.Charges == 0 && string.IsNullOrEmpty(buff.ChargesParameter))), "instant Buff cannot hold charges");
                    need(item.Id, "DurationParameter", string.IsNullOrEmpty(buff.DurationParameter) || buff.Lifetime == BuffLifetime.Timed, "duration parameter requires timed Buff");
                    need(item.Id, "Stacking", buff.Stacking != BuffStackingPolicy.UniquePerTarget ||
                        buff.Modifiers.All(x => x.Scope != ModifierScope.WeaponInstance), "target-unique Buff cannot own weapon-instance modifiers");
                    need(item.Id, "Duration", buff.Duration >= 0 && (buff.Lifetime != BuffLifetime.Timed || buff.Duration > 0), "timed Buff requires positive duration");
                    need(item.Id, "Interval", buff.Interval >= 0 && (!buff.Periodic || buff.Interval > 0), "periodic Buff requires positive interval");
                    need(item.Id, "Periodic", !buff.Periodic || buff.Lifetime != BuffLifetime.Instant, "instant Buff cannot be periodic");
                    need(item.Id, "Modifiers", buff.Lifetime != BuffLifetime.Instant || (buff.Modifiers.Length == 0 && !buff.Invulnerable && buff.GrantedTags.Length == 0), "instant Buff cannot own persistent state");
                    need(item.Id, "Operations", buff.Operations.Length == 0 || buff.Lifetime == BuffLifetime.Instant || buff.Periodic, "persistent resource operations require a period");
                    need(item.Id, "Operations", buff.Modifiers.Length > 0 || buff.Operations.Length > 0 || buff.Invulnerable || buff.GrantedTags.Length > 0, "empty Buff");
                    for (int modifierIndex = 0; modifierIndex < buff.Modifiers.Length; ++modifierIndex)
                    {
                        var modifier = buff.Modifiers[modifierIndex];
                        string field = "Modifiers[" + modifierIndex + "]";
                        need(item.Id, field + ".Parameter", modifier.ValueSource == ModifierValueSource.Parameter ? !string.IsNullOrWhiteSpace(modifier.Parameter) : string.IsNullOrEmpty(modifier.Parameter), "parameter name must match value source");
                        if (modifier.Operation == ModifierOperation.IndependentReduction)
                        {
                            need(item.Id, field + ".Scope", modifier.Scope == ModifierScope.Character && string.IsNullOrEmpty(modifier.Stat), "reduction applies to character, without stat ID");
                            need(item.Id, field + ".Value", modifier.Value >= 0 && rules.Length == 1 && modifier.Value <= rules[0].ReductionCap, "invalid static reduction");
                            continue;
                        }
                        bool valid = exists(modifier.Stat, typeof(StatDefinition));
                        need(item.Id, field + ".Stat", valid, "unknown stat " + modifier.Stat);
                        if (valid)
                        {
                            var stat = (StatDefinition)byId[modifier.Stat];
                            need(item.Id, field + ".Operation", modifier.Operation == ModifierOperation.Flat ? stat.AllowFlat : stat.AllowPercent, "operation is disabled for " + stat.Id);
                        }
                    }
                    for (int operationIndex = 0; operationIndex < buff.Operations.Length; ++operationIndex)
                    {
                        var operation = buff.Operations[operationIndex];
                        string field = "Operations[" + operationIndex + "]";
                        need(item.Id, field + ".Fixed", operation.Fixed >= 0, "must be nonnegative");
                        need(item.Id, field + ".AttackCoefficient", operation.AttackCoefficient >= 0, "must be nonnegative");
                        need(item.Id, field + ".MaximumHealthFraction", operation.MaximumHealthFraction >= 0, "must be nonnegative");
                        need(item.Id, field + ".MaximumHealthFraction", operation.Action != BuffAction.Damage || operation.MaximumHealthFraction == 0, "maximum-health damage is not implemented");
                        need(item.Id, field + ".CanCrit", operation.Action != BuffAction.Heal || !operation.CanCrit, "critical healing is not implemented");
                    }
                }
                else if (item is SkillDefinition skill)
                {
                    need(item.Id, "FanAngleDegrees", skill.FanAngleDegrees >= 0 && skill.FanAngleDegrees <= 180, "angle must be in [0,180]");
                    need(item.Id, "ProjectileRadius", skill.ProjectileRadius >= 0, "radius must be nonnegative");
                    need(item.Id, "AreaRadius", skill.AreaRadius > 0, "area radius must be positive");
                    var entries = new Dictionary<string, SkillEntry>();
                    var orders = new HashSet<int>();
                    foreach (var entry in skill.Entries.OrderBy(x => x.Order))
                    {
                        need(item.Id, "Entries.Id", !string.IsNullOrWhiteSpace(entry.Id) && !entries.ContainsKey(entry.Id), "entry IDs must be unique and nonempty");
                        need(item.Id, "Entries.Order", orders.Add(entry.Order), "execution order must be unique");
                        need(item.Id, "Entries.Buff", exists(entry.Buff, typeof(BuffDefinition)), "unknown Buff " + entry.Buff);
                        need(item.Id, "Entries.Target", entry.Trigger != SkillTrigger.Release || entry.Target == SkillTarget.Source, "release entries target source");
                        if (entry.Condition == SkillCondition.PreviousDamageDealt)
                        {
                            SkillEntry previous;
                            bool valid = entry.DependsOn != null && entries.TryGetValue(entry.DependsOn, out previous) && previous.Trigger == entry.Trigger && previous.Target == entry.Target && exists(previous.Buff, typeof(BuffDefinition)) && ((BuffDefinition)byId[previous.Buff]).Lifetime == BuffLifetime.Instant && ((BuffDefinition)byId[previous.Buff]).Operations.Any(x => x.Action == BuffAction.Damage);
                            need(item.Id, "Entries.DependsOn", valid, "must reference an earlier instant damage entry for the same trigger and target");
                        }
                        if (!string.IsNullOrEmpty(entry.Id))
                        {
                            entries[entry.Id] = entry;
                        }
                    }
                }
                else if (item is GrowthDefinition growth)
                {
                    need(item.Id, "UnlockWeapon", string.IsNullOrEmpty(growth.UnlockWeapon) ||
                        (exists(growth.UnlockWeapon, typeof(WeaponDefinition)) && growth.HasLevelCap && growth.LevelCap == 1 && string.IsNullOrEmpty(growth.RequiredWeapon)), "weapon unlock requires one level and no prerequisite");
                    need(item.Id, "RequiredWeapon", string.IsNullOrEmpty(growth.RequiredWeapon) || exists(growth.RequiredWeapon, typeof(WeaponDefinition)), "unknown prerequisite weapon");
                    bool valid = exists(growth.Buff, typeof(BuffDefinition));
                    need(item.Id, "Buff", valid, "unknown Buff");
                    need(item.Id, "LevelCap", growth.LevelCap >= 0 && (!growth.HasLevelCap || growth.LevelCap > 0), "invalid level cap");
                    if (valid)
                    {
                        var growthBuff = (BuffDefinition)byId[growth.Buff];
                        need(item.Id, "Buff", growthBuff.Modifiers.All(x => x.ValueSource == ModifierValueSource.Configured), "growth uses configured per-level magnitudes");
                        need(item.Id, "Buff", growthBuff.Lifetime == BuffLifetime.UntilRemoved && !growthBuff.Periodic && growthBuff.Operations.Length == 0 && !growthBuff.Invulnerable &&
                            (growthBuff.Modifiers.Length > 0 || (!string.IsNullOrEmpty(growth.UnlockWeapon) && growthBuff.GrantedTags.Length > 0)), "growth requires a persistent attribute Buff or weapon-unlock tag");
                        if (growth.Policy != GrowthPolicy.Linear)
                        {
                            need(item.Id, "BaseInterval", growth.HasLevelCap && growth.IntervalReductionPerLevel >= 0 && growth.BaseInterval - growth.LevelCap * growth.IntervalReductionPerLevel > 0, "all configured intervals must stay positive");
                            need(item.Id, "Buff", growthBuff.Modifiers.Length == 1 && growthBuff.Modifiers[0].Operation ==
                                (growth.Policy == GrowthPolicy.IntervalToFrequencyPercent ? ModifierOperation.Percent : ModifierOperation.Flat) &&
                                exists(growthBuff.Modifiers[0].Stat, typeof(StatDefinition)) && ((StatDefinition)byId[growthBuff.Modifiers[0].Stat]).Role == StatRole.AttackFrequency, "interval growth modifier does not match its policy");
                        }
                    }
                }
                else if (!(item is StatDefinition) && !(item is RulesDefinition) && !(item is TagDefinition))
                {
                    errors.Add(item.Id + ": unsupported definition type");
                }
            }
            return errors;
        }

        private static void ValidateBases(string id, BaseStat[] values, Dictionary<string, Definition> definitions, List<string> errors)
        {
            var ids = new HashSet<string>();
            for (int i = 0; i < values.Length; ++i)
            {
                var value = values[i];
                string field = ".Stats[" + i + "]";
                if (value.Stat == null || !definitions.TryGetValue(value.Stat, out var item) || !(item is StatDefinition stat))
                {
                    errors.Add(id + field + ".Stat: unknown stat " + value.Stat);
                    continue;
                }
                if (!ids.Add(value.Stat))
                {
                    errors.Add(id + field + ".Stat: duplicate base " + value.Stat);
                }

                if ((stat.HasMinimum && value.Value < stat.Minimum) || (stat.HasMaximum && value.Value > stat.Maximum) || (stat.Rounding == RoundingPolicy.Floor && Math.Floor(value.Value) != value.Value))
                {
                    errors.Add(id + field + ".Value: base value outside configured limits or noninteger count (" + value.Stat + ")");
                }
            }
        }

        static partial void ValidateProjectDefinition(Definition item, Dictionary<string, Definition> definitions, List<string> errors, ref bool handled);

        private static void ValidateFields(object value, string path, List<string> errors)
        {
            if (value == null)
            {
                errors.Add(path + ": required object/array is null");
                return;
            }
            foreach (var field in value.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                var data = field.GetValue(value);
                string name = path + "." + field.Name;
                if (field.FieldType.IsEnum && !Enum.IsDefined(field.FieldType, data))
                {
                    errors.Add(name + ": unknown strategy");
                }
                else if (data is double number && (double.IsNaN(number) || double.IsInfinity(number)))
                {
                    errors.Add(name + ": must be finite");
                }
                else if (field.FieldType.IsArray)
                {
                    if (data == null)
                    {
                        errors.Add(name + ": array is null");
                    }
                    else
                    {
                        int index = 0;
                        foreach (var child in (Array)data)
                        {
                            ValidateFields(child, name + "[" + index++ + "]", errors);
                        }
                    }
                }
            }
        }
    }
}
