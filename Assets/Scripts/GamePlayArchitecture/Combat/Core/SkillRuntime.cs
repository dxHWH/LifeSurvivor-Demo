using System;
using System.Collections.Generic;
using System.Linq;

namespace GamePlayArchitecture.Combat
{
    /// <summary>按配置顺序执行技能条目。每个命中目标拥有独立的主伤害结果，不能借用另一个目标的条件。</summary>
    public static class SkillExecutor
    {
        public static IReadOnlyDictionary<string, BuffResult> Execute(SkillDefinition skill, SkillTrigger trigger,
            CombatTarget source, CombatTarget hit, AttackSnapshot attack, EffectExecution execution, long weapon = 0)
        {
            var results = new Dictionary<string, BuffResult>(StringComparer.Ordinal);
            foreach (var entry in skill.Entries.OrderBy(x => x.Order))
            {
                if (entry.Trigger != trigger)
                {
                    continue;
                }

                CombatTarget target = entry.Target == SkillTarget.Source ? source : hit;
                if (!target.IsAlive)
                {
                    continue;
                }

                if (entry.Condition == SkillCondition.PreviousDamageDealt &&
                                    (!results.TryGetValue(entry.DependsOn, out var previous) || previous.HealthLoss <= 0))
                {
                    continue;
                }
                // 来源武器实例只对施加在自身的专属增益有意义。敌方持续状态按角色来源身份刷新。
                results[entry.Id] = target.Entity.Buffs.Apply(entry.Buff, attack, execution,
                    skill.Id + "/" + entry.Id, skill.Id, entry.Target == SkillTarget.Source ? weapon : 0);
            }
            return results;
        }
    }

    /// <summary>一枚弹体的一次飞行。只存本次攻击快照、目标名额和出生身份集合；位置由 Unity 适配层管理。</summary>
    public sealed class ProjectileDelivery
    {
        private readonly CombatWorld _world;
        private readonly CombatTarget _source;
        private readonly SkillDefinition _skill;
        private readonly HashSet<CombatIdentity> _hit = new HashSet<CombatIdentity>();
        private readonly EffectExecution _execution = new EffectExecution();
        private readonly long _weapon;
        private readonly IAmmunitionGeometry _geometry;
        private int _hitCount;

        public AmmunitionShot Ammunition
        {
            get;
        }

        public AttackSnapshot Attack
        {
            get;
        }

        public double Speed
        {
            get;
        }

        public double Range
        {
            get;
        }

        public double Radius => _skill.ProjectileRadius;

        public double Distance
        {
            get;
            private set;
        }

        public int RemainingTargets
        {
            get;
            private set;
        }

        public bool Ended
        {
            get;
            private set;
        }

        public bool CanAdvance => !Ended && _world.CanFight && (_skill.SourceExit != SourceExitPolicy.CancelProjectile || _source.IsAlive);

        public ProjectileDelivery(Combatant source, long weapon, SkillDefinition skill, AttackSnapshot? snapshot = null, IAmmunitionGeometry geometry = null)
        {
            _world = source.World;
            _source = source.Target;
            _weapon = weapon;
            _skill = skill;
            _geometry = geometry;
            Ammunition = AmmunitionShot.Capture(source, weapon, skill);
            Attack = snapshot ?? source.Capture(weapon);
            Speed = source.Stats.Get(StatRole.ProjectileSpeed, weapon);
            Range = source.Stats.Get(StatRole.Range, weapon);
            // 特殊弹药默认首触回收，穿甲弹由 UnlimitedPierce 保留名额；命中仍按出生身份去重。
            RemainingTargets = Ammunition != null ? 1 : checked(1 + Count(source.Stats.Get(StatRole.ExtraPierce, weapon)));
        }

        /// <summary>先登记目标并消耗名额再执行效果，重入和多碰撞体也只能结算一次。</summary>
        public bool TryHit(CombatTarget target)
        {
            if (!CanAdvance || !target.IsAlive || target.Entity.World != _world ||
                !_world.Catalog.Rules.IsHostile(Attack.Faction, target.Entity.Faction) || !_hit.Add(target.Identity))
            {
                return false;
            }

            if (Ammunition == null || !Ammunition.UnlimitedPierce)
            {
                --RemainingTargets;
            }

            int hitIndex = _hitCount++;
            if (RemainingTargets == 0)
            {
                Ended = true; // 在回调之前关闭入口，避免最后一个名额被重入击穿。
            }

            try
            {
                if (Ammunition != null)
                {
                    Ammunition.Hit(_source, target, _skill, Attack, _execution, _weapon, hitIndex, _geometry);
                }
                else
                {
                    SkillExecutor.Execute(_skill, SkillTrigger.Hit, _source, target, Attack, _execution, _weapon);
                }
            }
            finally
            {
                if (RemainingTargets == 0)
                {
                    Ended = true;
                }
            }
            return true;
        }

        /// <summary>飞行前取允许的步长，先扫掠命中，再提交距离。到达射程边界的目标仍能处理。</summary>
        public double StepDistance(double deltaTime)
        {
            Numbers.RequireFinite(deltaTime, nameof(deltaTime));
            if (deltaTime < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            }

            if (_world.Ended || (_skill.SourceExit == SourceExitPolicy.CancelProjectile && !_source.IsAlive))
            {
                Ended = true;
            }

            return CanAdvance ? Math.Min(Range - Distance, Speed * deltaTime) : 0;
        }

        public void CommitDistance(double distance)
        {
            Numbers.RequireFinite(distance, nameof(distance));
            if (distance < 0 || distance > Range - Distance)
            {
                throw new ArgumentOutOfRangeException(nameof(distance));
            }

            if (!_world.CanFight)
            {
                return;
            }

            Distance += distance;
            if (Distance >= Range)
            {
                Ended = true;
            }
        }

        public void Cancel()
        {
            Ended = true;
        }

        internal static int Count(double value)
        {
            if (value < 0 || value > int.MaxValue - 1 || Math.Floor(value) != value)
            {
                throw new InvalidOperationException("Final count cannot be represented safely.");
            }

            return (int)value;
        }
    }

    /// <summary>瞬时 AOE 在释放时取样一次攻击，各目标分别判暴击并执行自己的条目条件。</summary>
    public static class AreaDelivery
    {
        public static int Apply(Combatant source, long weapon, SkillDefinition skill, IEnumerable<CombatTarget> targets,
            AttackSnapshot? snapshot = null, EffectExecution effects = null)
        {
            if (!source.IsAlive || !source.World.CanFight)
            {
                return 0;
            }

            AttackSnapshot attack = snapshot ?? source.Capture(weapon);
            var execution = effects ?? new EffectExecution();
            return VisitTargets(source.World, attack, targets, target =>
                SkillExecutor.Execute(skill, SkillTrigger.Hit, source.Target, target, attack, execution, weapon));
        }

        /// <summary>普通范围技能与命中爆炸共享目标快照、阵营、会话、暂停和单次身份去重。</summary>
        public static int VisitTargets(CombatWorld world, AttackSnapshot attack, IEnumerable<CombatTarget> targets, Action<CombatTarget> apply)
        {
            if (!world.CanFight)
            {
                return 0;
            }

            var seen = new HashSet<CombatIdentity>();
            int count = 0;
            foreach (var target in targets.ToArray())
            {
                if (!world.CanFight)
                {
                    break;
                }

                if (!target.IsAlive || target.Entity.World != world || !seen.Add(target.Identity) || !world.Catalog.Rules.IsHostile(attack.Faction, target.Entity.Faction))
                {
                    continue;
                }

                apply(target);
                ++count;
            }
            return count;
        }
    }

    /// <summary>
    /// 自动武器由自研计时域通知冷却完成，Update 只尝试一次整组释放，不再自行累加 deltaTime。
    /// 属性变化时以旧频率计算已完成比例，再登记新截止时刻；零频率取消计时但保留该比例。
    /// </summary>
    public sealed class AutoWeapon : IDisposable, IAbilityActivationGate
    {
        private readonly Combatant _owner;
        private bool _disposed;
        private double _progress = 1;
        private double _startedAt;
        private double _frequency;
        private TimerHandle _cooldown = TimerHandle.Invalid;

        public long Instance
        {
            get;
        }

        public string DefinitionId
        {
            get;
        }

        public SkillDefinition Skill
        {
            get;
        }

        public AbilityHandle Ability
        {
            get;
        }

        public bool Ready => Progress >= 1;

        public double Progress => Math.Min(1, _progress + (_owner.World.Time - _startedAt) * _frequency);

        public double Frequency => _owner.Stats.Get(StatRole.AttackFrequency, Instance);

        public double Remaining => Ready ? 0 : Frequency > 0 ? (1 - Progress) / Frequency : double.PositiveInfinity;

        public double Range => _owner.Stats.Get(StatRole.Range, Instance);

        public AutoWeapon(Combatant owner, string definition)
        {
            _owner = owner;
            var config = owner.World.Catalog.Get<WeaponDefinition>(definition);
            DefinitionId = config.Id;
            Skill = owner.World.Catalog.Get<SkillDefinition>(config.Skill);
            Instance = owner.Stats.AddWeapon(config.Stats);
            _startedAt = owner.World.Time;
            _frequency = Frequency;
            owner.Stats.Changed += OnStatsChanged;
            Ability = owner.Abilities.Grant(Skill.Id, Instance, this);
        }

        private void OnStatsChanged()
        {
            if (_disposed)
            {
                return;
            }

            if (!_owner.IsAlive || !_owner.Stats.HasWeapon(Instance))
            {
                _owner.World.Timers.StopTimer(_cooldown);
                _cooldown = TimerHandle.Invalid;
                _progress = Progress;
                _startedAt = _owner.World.Time;
                _frequency = 0;
                return;
            }
            if (_frequency != Frequency)
            {
                StartCooldown(Progress);
            }
        }

        /// <summary>进度是业务状态，时间与到期回调属于 TimerSystem；任何一次属性替换只重排一次截止点。</summary>
        private void StartCooldown(double progress)
        {
            var timers = _owner.World.Timers;
            timers.StopTimer(_cooldown);
            _cooldown = TimerHandle.Invalid;
            _progress = progress;
            _startedAt = timers.Time;
            _frequency = Frequency;
            if (progress >= 1 || _frequency <= 0)
            {
                return;
            }
            // 就绪通知不消耗周期伤害的补跳预算，也不在通知内自动攻击；一帧仍最多释放一组。
            _cooldown = timers.ScheduleAt(timers.Time + (1 - progress) / _frequency, () =>
{
    _cooldown = TimerHandle.Invalid;
    _progress = 1;
    _startedAt = timers.Time;
}, usesBudget: false, group: long.MaxValue, item: Instance);
        }

        /// <summary>替换武器继承原冷却完成比例，不能通过换弹种获得免费追加射击。</summary>
        public void RestoreProgress(double progress) => StartCooldown(Numbers.Clamp(progress, 0, 1));

        /// <param name="select">按玩法坐标选择最近有效目标；无目标时返回 default。</param>
        /// <param name="release">原子提交整组投递；容量不足应返回 false，并保持就绪。</param>
        public bool Update(Func<CombatTarget> select, Func<CombatTarget, double[], bool> release)
            => UpdateAbility(select, (run, angles) => release(run.Target, angles));

        /// <summary>带运行上下文的投递入口，Unity 使用它把同一次提交的攻击快照传给整组弹体。</summary>
        public bool UpdateAbility(Func<CombatTarget> select, Func<AbilityExecution, double[], bool> release)
        {
            if (Check() != AbilityFailure.None || !_owner.IsAlive || !_owner.World.CanFight)
            {
                return false;
            }

            if (_owner.Abilities.Find(Ability)?.Active != null)
            {
                return false;
            }

            CombatTarget target = select();
            var request = new AbilityRequest(target, run =>
{
    // 等待阶段结束时读取最终弹数和方向。快照由执行实例在实际提交时捕获。
    int count = ProjectileDelivery.Count(_owner.Stats.Get(StatRole.ProjectileCount, Instance));
    double[] angles = FanAngles(count, Skill.FanAngleDegrees, run.Spec.NextFanLeft);
    if (!release(run, angles))
    {
        return false;
    }

    if ((count & 1) == 0)
    {
        run.Spec.NextFanLeft = !run.Spec.NextFanLeft;
    }

    return true;
});
            return _owner.Abilities.TryActivate(Ability, request).Accepted;
        }

        /// <summary>任何入口（包括直接请求授予句柄）都必须通过同一份武器冷却门控。</summary>
        public AbilityFailure Check()
        {
            if (_disposed || !_owner.Stats.HasWeapon(Instance))
            {
                return AbilityFailure.InvalidWeapon;
            }

            if (Frequency <= 0)
            {
                return AbilityFailure.ZeroFrequency;
            }

            return Ready ? AbilityFailure.None : AbilityFailure.Cooldown;
        }

        void IAbilityActivationGate.Commit()
        {
            if (!_disposed && _owner.IsAlive)
            {
                StartCooldown(0);
            }
        }

        /// <summary>主弹始终为零度。额外方向按左右成对展开，偶数发额外一侧随成功释放交替。</summary>
        public static double[] FanAngles(int count, double stepDegrees, bool extraLeft)
        {
            if (count < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }

            var result = new double[count];
            int sign = extraLeft ? 1 : -1;
            for (int i = 1; i < count; ++i)
            {
                result[i] = ((i + 1) / 2) * stepDegrees * ((i & 1) == 1 ? sign : -sign);
            }

            return result;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _owner.Abilities.Revoke(Ability);
            _owner.Stats.Changed -= OnStatsChanged;
            _owner.World.Timers.StopTimer(_cooldown);
            _cooldown = TimerHandle.Invalid;
            _owner.Buffs.RemoveWeapon(Instance);
        }
    }
}
