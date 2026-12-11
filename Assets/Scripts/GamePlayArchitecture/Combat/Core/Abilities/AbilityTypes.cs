using System;
using System.Collections.Generic;

namespace GamePlayArchitecture.Combat
{
    public enum AbilityPhase
    {
        Preparing,
        WaitingForEvent,
        Committing,
        Recovery,
        Ended,
        Cancelled,
        Failed
    }
    public enum AbilityFailure
    {
        None,
        InvalidHandle,
        InvalidSource,
        Paused,
        InvalidTarget,
        Friendly,
        MissingTags,
        BlockedTags,
        BlockedByAbility,
        Cooldown,
        ZeroFrequency,
        AlreadyRunning,
        DuplicateRequest,
        InvalidWeapon,
        DeliveryFailed,
        Cancelled,
        Timeout,
        Faulted
    }

    /// <summary>授予票据绑定本次出生；相同池对象的新生命不能撤销或激活旧票据。</summary>
    public readonly struct AbilityHandle : IEquatable<AbilityHandle>
    {
        public readonly CombatIdentity Owner;
        public readonly long Value;

        public AbilityHandle(CombatIdentity owner, long value)
        {
            Owner = owner;
            Value = value;
        }

        public bool Equals(AbilityHandle other) => Owner.Equals(other.Owner) && Value == other.Value;

        public override bool Equals(object obj) => obj is AbilityHandle other && Equals(other);

        public override int GetHashCode() => Owner.GetHashCode() ^ Value.GetHashCode();
    }

    /// <summary>
    /// 一次逻辑激活请求。重试同一个对象不会重复启动；新攻击创建新请求。
    /// 投递委托只负责原子地生成整组弹体/执行本次命中，返回 false 表示未提交任何投递。
    /// 接触事件可以共享 EffectExecution，让多 Collider 在同一物理步只处理一个目标一次。
    /// </summary>
    public sealed class AbilityRequest
    {
        internal readonly HashSet<AbilityHandle> Used = new HashSet<AbilityHandle>();

        public CombatTarget Target
        {
            get;
        }

        public Func<AbilityExecution, bool> Deliver
        {
            get;
        }

        public EffectExecution Effects
        {
            get;
        }

        public AttackSnapshot? AttackOverride
        {
            get;
        }

        public AbilityRequest(CombatTarget target, Func<AbilityExecution, bool> deliver, EffectExecution effects = null, AttackSnapshot? attackOverride = null)
        {
            Target = target;
            Deliver = deliver ?? throw new ArgumentNullException(nameof(deliver));
            Effects = effects ?? new EffectExecution();
            AttackOverride = attackOverride;
        }
    }
    public readonly struct AbilityActivationResult
    {
        public readonly AbilityFailure Failure;
        public readonly AbilityExecution Execution;

        // 仅表示入口接纳成功；等待中的技能之后仍可能失败或取消，不能据此断言伤害已经发生。
        public bool Accepted => Failure == AbilityFailure.None;

        internal AbilityActivationResult(AbilityFailure failure, AbilityExecution execution = null)
        {
            Failure = failure;
            Execution = execution;
        }
    }

    /// <summary>门控只读检查，成功投递后才提交。自动武器提供其既有归一化冷却，不再另建一份固定倒计时。</summary>
    public interface IAbilityActivationGate
    {
        AbilityFailure Check();
        void Commit();
    }

    /// <summary>授予状态与单次执行分开。固定冷却属于这份授予，执行结束并不等于冷却结束。</summary>
    public sealed class AbilitySpec
    {
        internal TimerHandle CooldownTimer = TimerHandle.Invalid;
        internal bool CoolingDown;
        internal IAbilityActivationGate Gate;

        public AbilityHandle Handle
        {
            get;
            internal set;
        }

        public SkillDefinition Definition
        {
            get;
            internal set;
        }

        public long Weapon
        {
            get;
            internal set;
        }

        public AbilityExecution Active
        {
            get;
            internal set;
        }

        // 固定技能冷却的截止时刻；武器冷却仍查询 AutoWeapon.Progress/Remaining，不复制一份时间。
        public double CooldownEndsAt
        {
            get;
            internal set;
        }

        // 自动与主动入口操作同一授予时，偶数弹的多出一侧也共享同一状态。
        public bool NextFanLeft
        {
            get;
            internal set;
        } = true;
    }
    public readonly struct AbilitySignal
    {
        public readonly string Tag;
        public readonly object Payload;

        public AbilitySignal(string tag, object payload)
        {
            Tag = tag;
            Payload = payload;
        }
    }
}
