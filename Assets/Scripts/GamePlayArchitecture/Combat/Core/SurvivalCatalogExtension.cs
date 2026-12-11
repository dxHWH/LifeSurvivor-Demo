using System;
using System.Collections.Generic;
using System.Linq;

namespace GamePlayArchitecture.Combat
{
    // LifeSurvivor 专用定义与校验放在项目扩展文件；通用 Combat 同步不会覆盖这些规则。
    public sealed partial class CharacterDefinition
    {
        // 可选掉落表 ID。共享角色定义仍只读，当前局的奖励计数由玩法层保存。
        public string DropTable;
        // 每次出生先施加这一份参数化成长 Buff，再填满最终生命。
        public string RoundScalingBuff;
        // 硬控制时长倍率：普通怪 1、精英 0.5、Boss 0；减速与伤害不受此值影响。
        public double ControlDurationScale = 1;
    }
    [Serializable]
    public sealed class DropTableDefinition : Definition
    {
        public int Experience;
        public int Gold;
        public double GoldChance;
        public SupplyDrop[] Supplies = Array.Empty<SupplyDrop>();

        public override Definition Copy()
        {
            var copy = (DropTableDefinition)MemberwiseClone();
            copy.Supplies = Array.ConvertAll(Supplies, x => x.Copy());
            return copy;
        }
    }
    public sealed partial class CombatCatalog
    {
        static partial void ValidateProjectDefinition(Definition item, Dictionary<string, Definition> definitions, List<string> errors, ref bool handled)
        {
            Action<string, string, bool, string> need = (id, field, ok, reason) =>
{
    if (!ok)
    {
        errors.Add(id + "." + field + ": " + reason);
    }
};
            Func<string, Type, bool> exists = (id, type) => id != null && definitions.TryGetValue(id, out var value) && type.IsInstanceOfType(value);
            handled = true;
            if (item is CharacterDefinition character)
            {
                handled = false;
                need(item.Id, "ControlDurationScale", character.ControlDurationScale >= 0 && character.ControlDurationScale <= 1, "must be in [0,1]");
                if (!string.IsNullOrEmpty(character.DropTable))
                {
                    need(item.Id, "DropTable", exists(character.DropTable, typeof(DropTableDefinition)), "unknown drop table");
                }

                if (!string.IsNullOrEmpty(character.RoundScalingBuff))
                {
                    need(item.Id, "RoundScalingBuff", exists(character.RoundScalingBuff, typeof(BuffDefinition)), "unknown round Buff");
                }
            }
            else if (item is DropTableDefinition drop)
            {
                // 和角色、武器一起预检；任何负数、非有限概率或缺失引用都会阻止整批提交。
                need(item.Id, "Experience", drop.Experience >= 0, "must be nonnegative");
                need(item.Id, "Gold", drop.Gold >= 0, "must be nonnegative");
                need(item.Id, "GoldChance", drop.GoldChance >= 0 && drop.GoldChance <= 1, "probability must be in [0,1]");
                need(item.Id, "Supplies", drop.Supplies.Select(x => x.Supply).Distinct().Count() == drop.Supplies.Length, "duplicate supply reward");
                foreach (var reward in drop.Supplies)
                {
                    need(item.Id, "Supplies.Supply", exists(reward.Supply, typeof(SupplyDefinition)), "unknown supply");
                    need(item.Id, "Supplies.Count", reward.Count > 0, "must be positive");
                    need(item.Id, "Supplies.Chance", reward.Chance >= 0 && reward.Chance <= 1, "probability must be in [0,1]");
                }
            }
            else if (item is SupplyDefinition supply)
            {
                need(item.Id, "Title", !string.IsNullOrWhiteSpace(supply.Title), "required");
                bool valid = supply.Reward == SupplyReward.Buff && exists(supply.Buff, typeof(BuffDefinition));
                need(item.Id, "Reward", supply.Reward == SupplyReward.Buff ? valid && supply.Amount == 0 :
                    supply.Reward == SupplyReward.FragGrenade && string.IsNullOrEmpty(supply.Buff) &&
                    supply.Amount > 0 && !supply.RequiresMissingHealth, "invalid Buff or consumable reward");
                if (valid && supply.RequiresMissingHealth)
                {
                    var effect = (BuffDefinition)definitions[supply.Buff];
                    need(item.Id, "RequiresMissingHealth", effect.Lifetime == BuffLifetime.Instant &&
                        effect.Operations.Any(x => x.Action == BuffAction.Heal && (x.Fixed > 0 || x.MaximumHealthFraction > 0)) &&
                        effect.Operations.All(x => x.Action == BuffAction.Heal), "requires an instant healing Buff");
                }
            }
            else if (item is PlayerSkillDefinition playerSkills)
            {
                playerSkills.Validate(definitions, errors);
            }
            else if (item is AmmunitionDefinition ammunition)
            {
                ammunition.Validate(definitions, errors);
            }
            else if (item is WaveDefinition wave)
            {
                foreach (string id in new[]
                {
                    wave.FirstStage,
                    wave.LaterStage,
                    wave.BossStage
                })
                {
                    need(item.Id, "Stages", exists(id, typeof(WaveStageDefinition)), "unknown stage " + id);
                }

                foreach (string id in new[]
                {
                    wave.NormalCharacter,
                    wave.FastCharacter,
                    wave.EliteCharacter,
                    wave.BossCharacter
                })
                {
                    need(item.Id, "Characters", exists(id, typeof(CharacterDefinition)), "unknown character " + id);
                }

                if (!string.IsNullOrEmpty(wave.RangedCharacter))
                {
                    need(item.Id, "RangedCharacter", exists(wave.RangedCharacter, typeof(CharacterDefinition)), "unknown ranged character");
                }

                foreach (string id in new[]
                {
                    wave.FirstStage,
                    wave.LaterStage,
                    wave.BossStage
                })
                {
                    if (exists(id, typeof(WaveStageDefinition)) && ((WaveStageDefinition)definitions[id]).RangedCount > 0)
                    {
                        need(item.Id, "RangedCharacter", !string.IsNullOrEmpty(wave.RangedCharacter), "required by ranged stage " + id);
                    }
                }

                if (!string.IsNullOrEmpty(wave.FastEliteCharacter))
                {
                    need(item.Id, "FastEliteCharacter", exists(wave.FastEliteCharacter, typeof(CharacterDefinition)), "unknown fast elite character");
                    need(item.Id, "FastEliteAt", wave.FastEliteAt >= wave.EliteAt && wave.FastEliteAt < wave.BossAt, "must be between elite and boss arrival");
                }
                need(item.Id, "Times", wave.EliteAt > 0 && wave.BossAt > wave.EliteAt && wave.RefillInterval > 0, "invalid stage/refill time");
                need(item.Id, "Capacity", wave.MaxAlive > 0 && wave.RefillNormal > 0 && wave.RefillBoss > 0, "capacities must be positive");
                need(item.Id, "Growth", wave.HealthPerRound >= 0 && wave.DamagePerRound >= 0 && wave.BatchPerRound >= 0 && wave.MaxBatch > 0, "invalid round growth");
            }
            else if (item is WaveStageDefinition stage)
            {
                need(item.Id, "Interval", stage.Interval > 0, "must be positive");
                need(item.Id, "RangedCount", stage.RangedCount >= 0, "must be nonnegative");
                need(item.Id, "Batch", stage.BaseCount > 0 && stage.NormalWeight > 0 && stage.FastWeight >= 0 &&
                    (long)stage.NormalWeight + stage.FastWeight <= int.MaxValue && stage.CountMultiplier > 0 && stage.CountMultiplier <= 1, "invalid batch composition");
            }
            else if (item is BossDashDefinition dash)
            {
                need(item.Id, "SpeedBuff", exists(dash.SpeedBuff, typeof(BuffDefinition)), "unknown dash speed Buff");
                need(item.Id, "Dash", dash.TriggerRange > 0 && dash.WarningSeconds > 0 && dash.Speed > 0 && dash.Duration > 0 &&
                    dash.RecoverySeconds > 0 && dash.CooldownSeconds >= 0 && dash.Damage >= 0, "invalid dash configuration");
            }
            else if (item is RunLevelDefinition levels)
            {
                need(item.Id, "Levels", levels.FirstExperience > 0 && levels.ExperiencePerLevel >= 0 && levels.ChoiceCount > 0 &&
                    levels.ChoiceCount <= 3 && levels.FallbackGold >= 0, "invalid experience/choice configuration");
            }
            else if (item is PermanentOfferDefinition offer)
            {
                need(item.Id, "Title", !string.IsNullOrWhiteSpace(offer.Title), "required");
                need(item.Id, "Growth", exists(offer.Growth, typeof(GrowthDefinition)), "unknown growth");
                need(item.Id, "Growth", definitions.Values.OfType<PermanentOfferDefinition>().Count(x => x.Growth == offer.Growth) == 1, "growth must have one offer");
                if (exists(offer.Growth, typeof(GrowthDefinition)))
                {
                    var growth = (GrowthDefinition)definitions[offer.Growth];
                    need(item.Id, "Prices", growth.HasLevelCap && growth.LevelCap > 0 && offer.Prices.Length == growth.LevelCap,
                        "one price is required for every capped level");
                    need(item.Id, "Prices", offer.Prices.All(x => x.Level > 0 && x.Level <= growth.LevelCap && x.Gold > 0) &&
                        offer.Prices.Select(x => x.Level).Distinct().Count() == offer.Prices.Length, "invalid or duplicate price level");
                }
            }
            else
            {
                handled = false;
            }
        }
    }
}
