using System;

namespace GamePlayArchitecture.Combat
{
    // 枚举只列出当前真正执行的算法。新算法先实现和验证，再增加可选配置。
    public enum DefinitionSource
    {
        ScriptableObject,
        Csv
    }
    public enum StatRole
    {
        Custom,
        MaxHealth,
        Attack,
        CritChance,
        CritMultiplier,
        Defense,
        AttackFrequency,
        ProjectileCount,
        ExtraPierce,
        Range,
        ProjectileSpeed,
        MoveSpeed,
        PickupRadius
    }
    public enum RoundingPolicy
    {
        None,
        Floor
    }
    public enum ModifierOperation
    {
        Flat,
        Percent,
        IndependentReduction
    }
    public enum ModifierValueSource
    {
        Configured,
        Parameter
    }
    public enum ModifierScope
    {
        Character,
        AllWeapons,
        WeaponInstance
    }
    public enum BuffLifetime
    {
        Instant,
        Timed,
        UntilRemoved
    }
    // PerSource 保留原来源隔离；UniquePerTarget 令同一目标上的同定义只刷新一份，仍记录真实施加者。
    public enum BuffStackingPolicy
    {
        PerSource,
        UniquePerTarget
    }
    public enum BuffAction
    {
        Damage,
        Heal
    }
    public enum RefreshPolicy
    {
        ReplaceWholeContribution
    }
    public enum PeriodStartPolicy
    {
        WaitFullInterval
    }
    public enum PeriodRefreshPolicy
    {
        PreserveNextTick
    }
    public enum IntervalChangePolicy
    {
        PreserveRemainingTime,
        PreserveProgress
    }
    public enum ExpiryPolicy
    {
        TickBeforeExpiry
    }
    public enum CatchUpPolicy
    {
        BudgetedDefer
    }
    public enum ExternalOrderPolicy
    {
        InvocationOrder
    }
    public enum DefensePolicy
    {
        KRatio
    }
    public enum ReductionPolicy
    {
        MultiplyRemaining
    }
    public enum InitialHealthPolicy
    {
        FullFinalMaximum,
        FractionOfFinalMaximum
    }
    public enum MaxHealthPolicy
    {
        KeepCurrentClampExcess
    }
    public enum HurtTriggerPolicy
    {
        PositiveHealthLoss
    }
    public enum SkillTrigger
    {
        Release,
        Hit
    }
    public enum SkillTarget
    {
        Source,
        HitTarget
    }
    public enum SkillCondition
    {
        LivingTarget,
        PreviousDamageDealt
    }
    public enum DeliveryPolicy
    {
        StraightProjectile,
        InstantArea
    }
    public enum TargetSelectionPolicy
    {
        NearestHostile
    }
    public enum FirstShotPolicy
    {
        Ready
    }
    public enum CooldownPolicy
    {
        PreserveProgress
    }
    public enum EmptyFieldPolicy
    {
        StayReady
    }
    public enum ZeroFrequencyPolicy
    {
        SuspendKeepProgress
    }
    public enum AttackCatchUpPolicy
    {
        OneReleasePerUpdate
    }
    public enum PiercePolicy
    {
        ConsumeLivingHostileContact
    }
    public enum FanPolicy
    {
        MainAimedAlternatingSides
    }
    public enum SourceExitPolicy
    {
        Continue,
        CancelProjectile
    }
    public enum ProjectileEndPolicy
    {
        TravelRange
    }
    public enum TerrainPolicy
    {
        Ignore
    }
    public enum HitOrderPolicy
    {
        DistanceThenIdentity
    }
    public enum AreaSnapshotPolicy
    {
        OnRelease
    }
    public enum GrowthPolicy
    {
        Linear,
        IntervalToFrequency,
        IntervalToFrequencyPercent
    }

    /// <summary>SO 和 CSV 共用的定义数据。运行时在创建 Catalog 时深拷贝，不向资产回写状态。</summary>
    [Serializable]
    public abstract class Definition
    {
        public string Id;
        public DefinitionSource Source;

        public abstract Definition Copy();
    }

    [Serializable]
    public sealed class StatDefinition : Definition
    {
        public StatRole Role;
        public string Unit;
        public bool AllowFlat;
        public bool AllowPercent;
        public bool HasMinimum;
        public double Minimum;
        public bool HasMaximum;
        public double Maximum;
        public RoundingPolicy Rounding;

        public double Constrain(double value)
        {
            Numbers.RequireFinite(value, Id);
            if (HasMinimum)
            {
                value = Math.Max(value, Minimum);
            }

            if (HasMaximum)
            {
                value = Math.Min(value, Maximum);
            }

            return Rounding == RoundingPolicy.Floor ? Math.Floor(value) : value;
        }

        public override Definition Copy() => (StatDefinition)MemberwiseClone();
    }

    [Serializable]
    public sealed class FactionPair
    {
        public string Attacker;
        public string Target;

        public FactionPair Copy() => (FactionPair)MemberwiseClone();
    }

    [Serializable]
    public sealed class RulesDefinition : Definition
    {
        public DefensePolicy Defense;
        public double DefenseK;
        public ReductionPolicy Reduction;
        public double ReductionCap;
        // 每次战斗 Advance 最多执行的周期事件；未执行事件保留顺序与时刻，不丢弃。
        public CatchUpPolicy PeriodCatchUp;
        public int PeriodBudget;
        public ExternalOrderPolicy ExternalOrder;
        public MaxHealthPolicy MaximumHealth;
        public HurtTriggerPolicy HurtTrigger;
        public bool PublishZeroDamage;
        // Unity 投递资源和随机流设置也由配置提供；容量不足时整组释放失败并保持就绪。
        public int ProjectilePoolInitial;
        public int ProjectilePoolCapacity;
        public int HitLayerMask;
        public int RandomSeed;
        public FactionPair[] HostilePairs = Array.Empty<FactionPair>();

        public bool IsHostile(string attacker, string target)
        {
            foreach (var pair in HostilePairs)
            {
                if (pair.Attacker == attacker && pair.Target == target)
                {
                    return true;
                }
            }

            return false;
        }

        public override Definition Copy()
        {
            var copy = (RulesDefinition)MemberwiseClone();
            copy.HostilePairs = Array.ConvertAll(HostilePairs, x => x.Copy());
            return copy;
        }
    }

    [Serializable]
    public sealed class BaseStat
    {
        public string Stat;
        public double Value;

        public BaseStat Copy() => (BaseStat)MemberwiseClone();
    }

    [Serializable]
    public sealed partial class CharacterDefinition : Definition
    {
        public string Faction;
        public BaseStat[] Stats = Array.Empty<BaseStat>();
        public InitialHealthPolicy InitialHealth;
        public double InitialHealthFraction;
        public double BaseReduction;
        public string HurtInvulnerabilityBuff;
        public TagReference[] Tags = Array.Empty<TagReference>();
        public SkillGrantDefinition[] InitialSkills = Array.Empty<SkillGrantDefinition>();

        public override Definition Copy()
        {
            var copy = (CharacterDefinition)MemberwiseClone();
            copy.Stats = Array.ConvertAll(Stats, x => x.Copy());
            copy.Tags = Array.ConvertAll(Tags, x => x.Copy());
            copy.InitialSkills = Array.ConvertAll(InitialSkills, x => x.Copy());
            return copy;
        }
    }

    [Serializable]
    public sealed class ModifierDefinition
    {
        public string Stat;
        public ModifierOperation Operation;
        public ModifierScope Scope;
        public double Value;
        // Configured 直接使用 Value；Parameter 只从 BuffSpec 读取指定幅度，属性/运算/范围仍由此定义决定。
        public ModifierValueSource ValueSource;
        public string Parameter;

        public ModifierDefinition Copy() => (ModifierDefinition)MemberwiseClone();
    }

    /// <summary>伤害/治疗均是 Buff 操作；治疗可含最大生命比例，绝不绕过统一生命资源入口。</summary>
    [Serializable]
    public sealed class BuffOperation
    {
        public BuffAction Action;
        public double Fixed;
        public double AttackCoefficient;
        public double MaximumHealthFraction;
        public bool CanCrit;
        // 可选数值槽只覆盖幅度；伤害类型、暴击和结算算法仍由配置约束。
        public string FixedParameter;
        public string CoefficientParameter;

        public BuffOperation Copy() => (BuffOperation)MemberwiseClone();
    }

    [Serializable]
    public sealed class BuffDefinition : Definition
    {
        public BuffLifetime Lifetime;
        public BuffStackingPolicy Stacking;
        public double Duration;
        public string DurationParameter;
        // 次数状态属于原 Buff 实例，0 表示不是按次数消耗的效果。
        public int Charges;
        public string ChargesParameter;
        public bool Periodic;
        public double Interval;
        public bool Invulnerable;
        public TagReference[] GrantedTags = Array.Empty<TagReference>();
        public RefreshPolicy Refresh;
        public PeriodStartPolicy PeriodStart;
        public PeriodRefreshPolicy PeriodRefresh;
        public IntervalChangePolicy IntervalChange;
        public ExpiryPolicy Expiry;
        public ModifierDefinition[] Modifiers = Array.Empty<ModifierDefinition>();
        public BuffOperation[] Operations = Array.Empty<BuffOperation>();

        public override Definition Copy()
        {
            var copy = (BuffDefinition)MemberwiseClone();
            copy.Modifiers = Array.ConvertAll(Modifiers, x => x.Copy());
            copy.Operations = Array.ConvertAll(Operations, x => x.Copy());
            copy.GrantedTags = Array.ConvertAll(GrantedTags, x => x.Copy());
            return copy;
        }
    }

    [Serializable]
    public sealed class SkillEntry
    {
        public string Id;
        public int Order;
        public SkillTrigger Trigger;
        public SkillTarget Target;
        public string Buff;
        public SkillCondition Condition;
        public string DependsOn;

        public SkillEntry Copy() => (SkillEntry)MemberwiseClone();
    }

    [Serializable]
    public sealed class SkillDefinition : Definition
    {
        // 技能执行阶段都从配置读取。零前摇/后摇保持现有立即释放；空事件表示不等待动画/玩法信号。
        public double WindupSeconds;
        public double RecoverySeconds;
        public string ReleaseEvent;
        public double EventTimeoutSeconds;
        // 非武器技能可使用固定冷却；武器绑定继续使用其唯一的归一化攻速冷却，不能同时设置两份。
        public double CooldownSeconds;
        public bool CanCancel = true;
        public AbilityTargetPolicy TargetPolicy;
        public SkillTagRule[] TagRules = Array.Empty<SkillTagRule>();
        public DeliveryPolicy Delivery;
        public TargetSelectionPolicy TargetSelection;
        public FirstShotPolicy FirstShot;
        public CooldownPolicy Cooldown;
        public EmptyFieldPolicy EmptyField;
        public ZeroFrequencyPolicy ZeroFrequency;
        public AttackCatchUpPolicy AttackCatchUp;
        public PiercePolicy Pierce;
        public FanPolicy Fan;
        public double FanAngleDegrees;
        public SourceExitPolicy SourceExit;
        public ProjectileEndPolicy ProjectileEnd;
        public TerrainPolicy Terrain;
        public HitOrderPolicy HitOrder;
        public AreaSnapshotPolicy AreaSnapshot;
        // 投递几何参数也来自配置；单位为世界单位，视觉尺寸留给 Prefab。
        public double ProjectileRadius;
        public double AreaRadius;
        public SkillEntry[] Entries = Array.Empty<SkillEntry>();

        public override Definition Copy()
        {
            var copy = (SkillDefinition)MemberwiseClone();
            copy.Entries = Array.ConvertAll(Entries, x => x.Copy());
            copy.TagRules = Array.ConvertAll(TagRules, x => x.Copy());
            return copy;
        }
    }

    [Serializable]
    public sealed class WeaponDefinition : Definition
    {
        public string Skill;
        // 未覆写的角色属性（如暴击）继承角色基础值；通用/专属修饰仍只聚合一次。
        public BaseStat[] Stats = Array.Empty<BaseStat>();

        public override Definition Copy()
        {
            var copy = (WeaponDefinition)MemberwiseClone();
            copy.Stats = Array.ConvertAll(Stats, x => x.Copy());
            return copy;
        }
    }

    [Serializable]
    public sealed class GrowthDefinition : Definition
    {
        public string Buff;
        public string UnlockWeapon;
        public string RequiredWeapon;
        public bool HasLevelCap;
        public int LevelCap;
        public GrowthPolicy Policy;
        // Linear 用 Buff 中每项 Value × 等级；间隔成长转换成固定频率贡献。
        public double BaseInterval;
        public double IntervalReductionPerLevel;

        public override Definition Copy() => (GrowthDefinition)MemberwiseClone();
    }

    public static class Numbers
    {
        public static void RequireFinite(double value, string name)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(name, "Value must be finite.");
            }
        }

        public static double Clamp(double value, double min, double max) => Math.Min(max, Math.Max(min, value));
    }
}
