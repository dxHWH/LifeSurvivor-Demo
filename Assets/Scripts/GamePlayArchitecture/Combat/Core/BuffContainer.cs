using System;
using System.Collections.Generic;

namespace GamePlayArchitecture.Combat
{
    internal sealed class BuffInstance
    {
        internal long Handle;
        internal BuffDefinition Definition;
        internal AttackSnapshot Attack;
        internal string Skill;
        internal long Weapon;
        internal int Charges;
        internal double Expires;
        internal double NextTick;

        internal double Due => Math.Min(Expires, NextTick);

        internal TimerHandle Timer = TimerHandle.Invalid;
    }

    /// <summary>由目标持有的 Buff。来源只保留出生身份和数值快照，不依赖来源 Actor 的 Tick 或存活。</summary>
    public sealed class BuffContainer
    {
        private readonly Combatant _owner;
        private readonly List<BuffInstance> _active = new List<BuffInstance>();

        public int Count => _active.Count;

        public bool IsInvulnerable => _active.Exists(x => x.Definition.Invulnerable);

        public event Action<BuffChange> Changed;

        /// <summary>枚举唯一容器的当前效果；瞬时伤害/治疗没有驻留实例，因此不会形成常驻图标。</summary>
        public ActiveBuffView[] GetActiveEffects() => _active.ConvertAll(x => new ActiveBuffView(x)).ToArray();

        public bool Contains(long handle) => _active.Exists(x => x.Handle == handle);

        public bool TryGet(string id, out ActiveBuffView view)
        {
            var instance = _active.Find(x => x.Definition.Id == id);
            view = instance == null ? default : new ActiveBuffView(instance);
            return instance != null;
        }

        /// <summary>先提交次数再通知；最后一次直接移除，重入不能重复消费同一份标记。</summary>
        public bool TryConsumeCharge(long handle)
        {
            if (!_owner.IsAlive || !_owner.World.CanFight)
            {
                return false;
            }

            var instance = _active.Find(x => x.Handle == handle);
            if (instance == null || instance.Charges <= 0)
            {
                return false;
            }

            if (--instance.Charges == 0)
            {
                Remove(handle);
            }
            else
            {
                Changed?.Invoke(new BuffChange(BuffChangeKind.ChargesChanged, handle));
            }

            return true;
        }

        internal BuffContainer(Combatant owner)
        {
            _owner = owner;
        }

        public BuffResult Apply(string buff, AttackSnapshot attack, EffectExecution execution, string entry, string skill = null, long weapon = 0)
            => Apply(new BuffSpec(buff, attack, execution, entry, skill, weapon));

        /// <summary>新的统一施加入口；旧参数接口保留为适配层，结算、刷新和去重仍只有这一套实现。</summary>
        public BuffResult Apply(BuffSpec spec)
        {
            if (spec == null)
            {
                throw new ArgumentNullException(nameof(spec));
            }

            var definition = (BuffDefinition)_owner.World.Catalog.Get<BuffDefinition>(spec.Buff).Copy();
            definition.Duration = Parameter(spec, definition.DurationParameter, definition.Duration);
            double charges = Parameter(spec, definition.ChargesParameter, definition.Charges);
            if (definition.Duration < 0 || (definition.Lifetime == BuffLifetime.Timed && definition.Duration <= 0) ||
                charges < 0 || charges > int.MaxValue || charges != Math.Floor(charges))
            {
                throw new ArgumentOutOfRangeException(nameof(spec), "Invalid Buff duration or charge count.");
            }

            definition.Charges = (int)charges;
            foreach (var operation in definition.Operations)
            {
                operation.Fixed = Parameter(spec, operation.FixedParameter, operation.Fixed);
                operation.AttackCoefficient = Parameter(spec, operation.CoefficientParameter, operation.AttackCoefficient);
                if (operation.Fixed < 0 || operation.AttackCoefficient < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(spec));
                }
            }
            foreach (var modifier in definition.Modifiers)
            {
                if (modifier.ValueSource == ModifierValueSource.Parameter)
                {
                    if (!spec.Parameters.TryGetValue(modifier.Parameter, out double value))
                    {
                        throw new ArgumentException("Missing Buff parameter: " + modifier.Parameter);
                    }
                    // 只替换配置允许的数值槽；作用属性、运算方式、范围与边界仍从定义读取。
                    modifier.Value = value;
                    if (modifier.Operation == ModifierOperation.IndependentReduction && (value < 0 || value > _owner.World.Catalog.Rules.ReductionCap))
                    {
                        throw new ArgumentOutOfRangeException(modifier.Parameter);
                    }
                }
            }

            return ApplyDefinition(definition, spec.Attack, spec.Execution, spec.Entry, spec.Skill, spec.Weapon);
        }

        private static double Parameter(BuffSpec spec, string name, double configured)
        {
            if (string.IsNullOrEmpty(name))
            {
                return configured;
            }

            if (!spec.Parameters.TryGetValue(name, out double value))
            {
                throw new ArgumentException("Missing Buff parameter: " + name);
            }

            return value;
        }

        /// <summary>成长仍通过同一个 Buff 入口替换总贡献。等级保存在调用方运行状态，定义不被改写。</summary>
        public BuffResult ApplyGrowth(string growth, int level, AttackSnapshot source, long weapon = 0)
        {
            var definition = _owner.World.Catalog.Get<GrowthDefinition>(growth);
            if (level < 0 || (definition.HasLevelCap && level > definition.LevelCap))
            {
                throw new ArgumentOutOfRangeException(nameof(level));
            }

            var buff = (BuffDefinition)_owner.World.Catalog.Get<BuffDefinition>(definition.Buff).Copy();
            foreach (var modifier in buff.Modifiers)
            {
                modifier.Value = definition.Policy == GrowthPolicy.Linear ? modifier.Value * level :
                    definition.Policy == GrowthPolicy.IntervalToFrequencyPercent ?
                    definition.BaseInterval / (definition.BaseInterval - definition.IntervalReductionPerLevel * level) - 1 :
                    1 / (definition.BaseInterval - definition.IntervalReductionPerLevel * level) - 1 / definition.BaseInterval;
            }

            return ApplyDefinition(buff, source, new EffectExecution(), growth, null, weapon);
        }

        private BuffResult ApplyDefinition(BuffDefinition definition, AttackSnapshot attack, EffectExecution execution, string entry, string skill, long weapon)
        {
            if (execution == null || string.IsNullOrEmpty(entry))
            {
                throw new ArgumentException("An execution token and entry ID are required.");
            }

            var result = new BuffResult();
            if (attack.Source.Session != _owner.Identity.Session)
            {
                result.Rejection = RejectionReason.SessionEnded;
                return result;
            }
            if (!_owner.IsAlive)
            {
                result.Rejection = _owner.IsValid ? RejectionReason.Dead : RejectionReason.InvalidTarget;
                return result;
            }
            foreach (var modifier in definition.Modifiers)
            {
                if (modifier.Scope == ModifierScope.WeaponInstance && !_owner.Stats.HasWeapon(weapon))
                {
                    result.Rejection = RejectionReason.InvalidWeapon;
                    return result;
                }
            }
            // 只有真正的专属贡献才把武器实例纳入键；同角色从不同武器施加通用 Buff 仍然刷新同一份。
            if (!Array.Exists(definition.Modifiers, x => x.Scope == ModifierScope.WeaponInstance))
            {
                weapon = 0;
            }

            if (!execution.Consume(_owner.Identity, entry))
            {
                result.Rejection = RejectionReason.Duplicate;
                return result;
            }
            if (definition.Lifetime == BuffLifetime.Instant)
            {
                Execute(definition, attack, skill, result);
                result.Applied = result.Damage.Count == 0 || result.Damage.Exists(x => x.Applied);
                if (!result.Applied && result.Damage.Count > 0)
                {
                    result.Rejection = result.Damage[0].Rejection;
                }

                return result;
            }
            double now = _owner.World.Time;
            // 默认按真实来源出生刷新；目标唯一策略跨来源复用同一实例，更新快照而不伪造施加者身份。
            // 武器专属 Buff 继续按武器实例隔离；目标唯一策略的配置预检禁止混用武器专属范围。
            var instance = _active.Find(x => x.Definition.Id == definition.Id && x.Weapon == weapon &&
                (definition.Stacking == BuffStackingPolicy.UniquePerTarget || x.Attack.Source.Equals(attack.Source)));
            bool added = instance == null;
            if (instance == null)
            {
                instance = new BuffInstance
                {
                    Handle = _owner.Stats.NewHandle(),
                    NextTick = definition.Periodic ? now + definition.Interval : double.PositiveInfinity
                };
                _active.Add(instance);
            }
            else if (definition.Periodic && instance.Definition.Periodic && definition.Interval != instance.Definition.Interval && definition.IntervalChange == IntervalChangePolicy.PreserveProgress)
            {
                instance.NextTick = now + Math.Max(0, instance.NextTick - now) / instance.Definition.Interval * definition.Interval;
            }
            else if (definition.Periodic && !instance.Definition.Periodic)
            {
                instance.NextTick = now + definition.Interval;
            }

            if (!definition.Periodic)
            {
                instance.NextTick = double.PositiveInfinity;
            }

            instance.Definition = definition;
            instance.Charges = definition.Charges;
            instance.Attack = attack;
            instance.Skill = skill;
            instance.Weapon = weapon;
            instance.Expires = definition.Lifetime == BuffLifetime.Timed ? now + definition.Duration : double.PositiveInfinity;
            result.Handle = instance.Handle;
            result.Applied = true;
            _owner.Stats.Replace(instance.Handle, definition.Modifiers, weapon);
            // 属性通知可能导致死亡、驱散或回调内刷新；只给仍持有的实例登记下一次事件。
            Schedule(instance);
            if (_owner.IsAlive && _active.Contains(instance))
            {
                _owner.Tags.Replace(instance, instance.Definition.GrantedTags);
            }
            // 属性/标签回调可以移除效果；只有仍有效的实例才发出已施加通知。
            if (_owner.IsAlive && _active.Contains(instance))
            {
                Changed?.Invoke(new BuffChange(added ? BuffChangeKind.Added : BuffChangeKind.Refreshed, instance.Handle));
            }

            return result;
        }

        private void Execute(BuffDefinition definition, AttackSnapshot attack, string skill, BuffResult result)
        {
            foreach (var operation in definition.Operations)
            {
                if (operation.Action == BuffAction.Damage)
                {
                    var damage = _owner.Damage(operation, attack, skill, definition.Id);
                    result.Damage.Add(damage);
                    result.HealthLoss += damage.HealthLoss;
                }
                else
                {
                    result.Healing += _owner.Heal(operation, attack);
                }

                if (!_owner.IsAlive)
                {
                    break;
                }
            }
        }

        public bool Remove(long handle)
        {
            int index = _active.FindIndex(x => x.Handle == handle);
            if (index < 0)
            {
                return false;
            }

            _owner.World.Timers.StopTimer(_active[index].Timer);
            var removed = _active[index];
            _active.RemoveAt(index);
            _owner.Stats.Remove(handle);
            _owner.Tags.Remove(removed);
            Changed?.Invoke(new BuffChange(BuffChangeKind.Removed, handle));
            return true;
        }

        public void RemoveWeapon(long weapon)
        {
            foreach (var buff in _active.ToArray())
            {
                if (buff.Weapon == weapon)
                {
                    Remove(buff.Handle);
                }
            }

            _owner.Stats.RemoveWeapon(weapon);
        }

        public void Clear()
        {
            var removed = _active.ToArray();
            foreach (var buff in _active)
            {
                _owner.World.Timers.StopTimer(buff.Timer);
            }

            _active.Clear();
            _owner.Stats.Clear();
            _owner.Tags.RemoveSources(removed);
            if (removed.Length > 0)
            {
                Changed?.Invoke(new BuffChange(BuffChangeKind.Cleared));
            }
        }

        /// <summary>
        /// 一个 Buff 同时只登记最近的一件事。周期与到期相同仍由一次回调先跳后移除；
        /// 刷新取消旧票据并重新登记，事件排序使用出生和 Buff 句柄，不受新定时器槽位影响。
        /// </summary>
        private void Schedule(BuffInstance instance)
        {
            var timers = _owner.World.Timers;
            timers.StopTimer(instance.Timer);
            instance.Timer = TimerHandle.Invalid;
            if (!_owner.IsAlive || !_active.Contains(instance) || double.IsPositiveInfinity(instance.Due))
            {
                return;
            }

            instance.Timer = timers.ScheduleAt(instance.Due, () => Process(instance),
                            instance.NextTick <= instance.Expires, _owner.Identity.Birth, instance.Handle);
        }

        private void Process(BuffInstance instance)
        {
            instance.Timer = TimerHandle.Invalid; // TimerScope 在进入回调前已停止旧句柄。
            if (!_active.Contains(instance) || !_owner.IsAlive)
            {
                return;
            }

            double now = _owner.World.Time;
            try
            {
                if (instance.NextTick <= now && instance.NextTick <= instance.Expires)
                {
                    // 先记录下一跳，再进入伤害事件；回调刷新会继承此进度，死亡则取消后续工作。
                    instance.NextTick += instance.Definition.Interval;
                    Execute(instance.Definition, instance.Attack, instance.Skill, new BuffResult());
                }
                if (_active.Contains(instance) && instance.Expires <= now && instance.NextTick > instance.Expires)
                {
                    Remove(instance.Handle);
                }
            }
            finally
            {
                Schedule(instance);
            }
        }
    }
}
