using System;
using System.Collections.Generic;
using System.Linq;

namespace GamePlayArchitecture.Combat
{
    public enum AmmunitionKind
    {
        Fire,
        Electric,
        Frost,
        Armor,
        Explosive
    }

    /// <summary>特殊弹药只选择命中算法与统一 Buff；所有幅度由武器属性及成长贡献提供。</summary>
    [Serializable]
    public sealed class AmmunitionDefinition : Definition
    {
        public AmmunitionKind Kind;
        public string Skill;
        public string EffectBuff;
        public string ControlBuff;
        public string DamageBuff;
        public string KnockbackBuff;
        public double MinimumDamageFraction = 0.25;

        public override Definition Copy() => (AmmunitionDefinition)MemberwiseClone();

        public void Validate(Dictionary<string, Definition> definitions, List<string> errors)
        {
            Action<bool, string> require = (ok, message) =>
{
    if (!ok)
    {
        errors.Add(Id + ": " + message);
    }
};
            bool skillValid = Skill != null && definitions.TryGetValue(Skill, out var skill) && skill is SkillDefinition;
            require(skillValid && ((SkillDefinition)definitions[Skill]).Delivery == DeliveryPolicy.StraightProjectile, "requires a projectile skill");
            require(definitions.Values.OfType<AmmunitionDefinition>().Count(x => x.Skill == Skill) == 1, "duplicate ammunition skill");
            require(MinimumDamageFraction > 0 && MinimumDamageFraction <= 1, "minimum damage must be in (0,1]");
            var required = Kind == AmmunitionKind.Fire ? new[]
            {
                EffectBuff
            } :
                Kind == AmmunitionKind.Electric ? new[]
                {
                    EffectBuff,
                    ControlBuff,
                    DamageBuff
                } :
                Kind == AmmunitionKind.Frost ? new[]
                {
                    EffectBuff,
                    ControlBuff
                } :
                Kind == AmmunitionKind.Armor ? new[]
                {
                    KnockbackBuff
                } : new[]
                {
                    DamageBuff,
                    KnockbackBuff
                };
            foreach (string buff in required)
            {
                require(!string.IsNullOrEmpty(buff) && definitions.TryGetValue(buff, out var definition) && definition is BuffDefinition, "unknown effect " + buff);
            }

            var weapons = definitions.Values.OfType<WeaponDefinition>().Where(x => x.Skill == Skill).ToArray();
            require(weapons.Length > 0, "ammunition requires a weapon");
            foreach (var weapon in weapons)
            {
                foreach (string stat in AmmoStats.Required(Kind))
                {
                    require(weapon.Stats.Any(x => x.Stat == stat), weapon.Id + " missing " + stat);
                }
            }

            Func<string, BuffDefinition> effect = id => !string.IsNullOrEmpty(id) && definitions.TryGetValue(id, out var value) ? value as BuffDefinition : null;
            Action<string> timed = id =>
{
    var value = effect(id);
    require(value != null && value.Lifetime == BuffLifetime.Timed && value.DurationParameter == "Duration" &&
        value.Stacking == BuffStackingPolicy.UniquePerTarget, "timed ammunition effect requires unique Duration parameter: " + id);
};
            if (Kind == AmmunitionKind.Fire || Kind == AmmunitionKind.Frost)
            {
                timed(EffectBuff);
            }

            if (Kind == AmmunitionKind.Electric || Kind == AmmunitionKind.Frost)
            {
                timed(ControlBuff);
            }

            if (Kind == AmmunitionKind.Armor || Kind == AmmunitionKind.Explosive)
            {
                timed(KnockbackBuff);
            }

            if (Kind == AmmunitionKind.Fire)
            {
                var value = effect(EffectBuff);
                require(value != null && value.Periodic && value.Operations.Any(x => x.Action == BuffAction.Damage && x.FixedParameter == "Damage"), "burn requires periodic Damage parameter");
            }
            if (Kind == AmmunitionKind.Electric)
            {
                var value = effect(EffectBuff);
                require(value != null && value.Lifetime == BuffLifetime.UntilRemoved && value.ChargesParameter == "Charges" &&
                    value.Stacking == BuffStackingPolicy.UniquePerTarget, "arc requires unique persistent Charges parameter");
            }
            if (Kind == AmmunitionKind.Electric || Kind == AmmunitionKind.Explosive)
            {
                var value = effect(DamageBuff);
                require(value != null && value.Lifetime == BuffLifetime.Instant &&
                    value.Operations.Any(x => x.Action == BuffAction.Damage && x.CoefficientParameter == "Coefficient"), "secondary damage requires instant Coefficient parameter");
            }
            if (Kind == AmmunitionKind.Frost)
            {
                var value = effect(EffectBuff);
                require(value != null && value.Modifiers.Any(x => x.ValueSource == ModifierValueSource.Parameter && x.Parameter == "Slow" &&
                    x.Operation == ModifierOperation.Percent && x.Scope == ModifierScope.Character), "frost requires a Slow percentage parameter");
            }
        }
    }

    /// <summary>稳定属性标识用于表格引用；数值、上下限、成长幅度均不写在命中算法里。</summary>
    public static class AmmoStats
    {
        public const string BurnDuration = "stat.BurnDuration";
        public const string BurnDamage = "stat.BurnDamage";
        public const string ShockDuration = "stat.ShockDuration";
        public const string ArcCharges = "stat.ArcCharges";
        public const string LightningDamage = "stat.LightningDamage";
        public const string FrostDuration = "stat.FrostDuration";
        public const string FrostSlow = "stat.FrostSlow";
        public const string FreezeChance = "stat.FreezeChance";
        public const string FreezeDuration = "stat.FreezeDuration";
        public const string PierceLoss = "stat.PierceLoss";
        public const string BlastRadius = "stat.BlastRadius";
        public const string BlastDamage = "stat.BlastDamage";
        public const string BlastKnockback = "stat.BlastKnockback";
        public const string KnockbackDuration = "stat.KnockbackDuration";
        public const string KnockbackSpeed = "stat.KnockbackSpeed";

        public static string[] Required(AmmunitionKind kind)
        {
            switch (kind)
            {
                case AmmunitionKind.Fire:
                    return new[]
                    {
                        BurnDuration,
                        BurnDamage
                    };
                case AmmunitionKind.Electric:
                    return new[]
                    {
                        ShockDuration,
                        ArcCharges,
                        LightningDamage
                    };
                case AmmunitionKind.Frost:
                    return new[]
                    {
                        FrostDuration,
                        FrostSlow,
                        FreezeChance,
                        FreezeDuration
                    };
                case AmmunitionKind.Armor:
                    return new[]
                    {
                        PierceLoss,
                        KnockbackDuration,
                        KnockbackSpeed
                    };
                default:
                    return new[]
                    {
                        BlastRadius,
                        BlastDamage,
                        BlastKnockback,
                        KnockbackDuration,
                        KnockbackSpeed
                    };
            }
        }
    }
}
