using System;
using System.Collections.Generic;
using System.Linq;

namespace GamePlayArchitecture.Combat
{
    /// <summary>
    /// 角色级统一技能入口（ASC 职责的核心部分）。管理授予与单次运行，统一检查标签/目标/冷却；
    /// 它不负责场景查询或伤害公式，投递交给适配层，所有效果仍经 Buff。
    /// </summary>
    public sealed class AbilitySystem : IDisposable
    {
        private readonly Dictionary<long, AbilitySpec> _grants = new Dictionary<long, AbilitySpec>();
        private long _nextGrant;
        private long _nextExecution;
        private bool _disposed;

        public Combatant Owner
        {
            get;
        }

        public IReadOnlyList<AbilitySpec> Granted => Array.AsReadOnly(_grants.Values.OrderBy(x => x.Handle.Value).ToArray());

        public event Action<AbilityExecution> Started;

        public event Action<AbilityExecution> Ended;

        internal AbilitySystem(Combatant owner)
        {
            Owner = owner;
            owner.Tags.Changed += OnTagsChanged;
        }

        /// <summary>本次出生中授予一份技能，不立即激活。多次 Grant 表示多份独立授予，调用方应保存并复用句柄。</summary>
        public AbilityHandle Grant(string skill, long weapon = 0, IAbilityActivationGate gate = null)
        {
            if (_disposed || !Owner.IsAlive)
            {
                throw new InvalidOperationException("Ability owner is not alive.");
            }

            if (weapon != 0 && !Owner.Stats.HasWeapon(weapon))
            {
                throw new ArgumentException("Invalid weapon instance.");
            }

            if (weapon != 0 && gate == null)
            {
                throw new ArgumentException("A weapon-bound ability requires its shared weapon activation gate.");
            }

            var definition = Owner.World.Catalog.Get<SkillDefinition>(skill);
            if (gate != null && definition.CooldownSeconds != 0)
            {
                throw new ArgumentException("A bound gate owns cooldown exclusively.");
            }

            var handle = new AbilityHandle(Owner.Identity, checked(++_nextGrant));
            _grants.Add(handle.Value, new AbilitySpec
            {
                Handle = handle,
                Definition = definition,
                Weapon = weapon,
                Gate = gate
            });
            return handle;
        }

        public AbilitySpec Find(AbilityHandle handle)
            => handle.Owner.Equals(Owner.Identity) && _grants.TryGetValue(handle.Value, out var spec) ? spec : null;

        public bool Revoke(AbilityHandle handle)
        {
            var spec = Find(handle);
            if (spec == null)
            {
                return false;
            }

            _grants.Remove(handle.Value); // 先关闭入口，取消通知中不能重新使用旧授予。
            Owner.World.Timers.StopTimer(spec.CooldownTimer);
            spec.Active?.Cancel(true);
            return true;
        }

        public bool Cancel(AbilityHandle handle) => Find(handle)?.Active?.Cancel() ?? false;

        /// <summary>只查询准入原因；不会消费 Request、取消其他技能、创建任务或提交冷却。</summary>
        public AbilityFailure CanActivate(AbilityHandle handle, AbilityRequest request)
        {
            var spec = Find(handle);
            return spec == null ? AbilityFailure.InvalidHandle : Check(spec, request, null);
        }

        /// <summary>准入通过后锁住本次请求并创建运行。异步阶段的最终结果从 Execution 或 Ended 通知读取。</summary>
        public AbilityActivationResult TryActivate(AbilityHandle handle, AbilityRequest request)
        {
            var spec = Find(handle);
            var failure = spec == null ? AbilityFailure.InvalidHandle : Check(spec, request, null);
            if (failure != AbilityFailure.None)
            {
                return new AbilityActivationResult(failure);
            }

            request.Used.Add(handle);
            var run = new AbilityExecution(this, spec, request, checked(++_nextExecution));
            spec.Active = run; // 在任何外部回调之前锁住同一授予。
            try
            {
                foreach (var other in _grants.Values.Select(x => x.Active).Where(x => x != null && x != run).ToArray())
                {
                    if (MatchesIdentity(spec.Definition, SkillTagUse.CancelAbilities, other.Definition))
                    {
                        other.Cancel();
                    }
                }

                if (run.IsActive)
                {
                    Started?.Invoke(run);
                }

                run.Start();
            }
            catch
            {
                run.Fail(AbilityFailure.Faulted);
                throw;
            }
            return new AbilityActivationResult(run.Failure, run);
        }

        internal AbilityFailure Check(AbilitySpec spec, AbilityRequest request, AbilityExecution current)
        {
            if (_disposed || !Owner.IsAlive)
            {
                return AbilityFailure.InvalidSource;
            }

            if (Find(spec.Handle) != spec)
            {
                return AbilityFailure.InvalidHandle;
            }

            if (!Owner.World.CanFight)
            {
                return AbilityFailure.Paused;
            }

            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            if (current == null && request.Used.Contains(spec.Handle))
            {
                return AbilityFailure.DuplicateRequest;
            }

            if (spec.Active != null && spec.Active != current)
            {
                return AbilityFailure.AlreadyRunning;
            }

            if (spec.Weapon != 0 && !Owner.Stats.HasWeapon(spec.Weapon))
            {
                return AbilityFailure.InvalidWeapon;
            }

            if (request.AttackOverride.HasValue && !request.AttackOverride.Value.Source.Equals(Owner.Identity))
            {
                return AbilityFailure.InvalidSource;
            }

            var definition = spec.Definition;
            var target = definition.TargetPolicy == AbilityTargetPolicy.Self ? Owner.Target : request.Target;
            if (!target.IsAlive || target.Entity.World != Owner.World)
            {
                return AbilityFailure.InvalidTarget;
            }

            if (definition.TargetPolicy == AbilityTargetPolicy.Hostile && !Owner.World.Catalog.Rules.IsHostile(Owner.Faction, target.Entity.Faction))
            {
                return AbilityFailure.Friendly;
            }

            foreach (var rule in definition.TagRules)
            {
                if (rule.Use == SkillTagUse.SourceRequired && !Owner.Tags.Has(rule.Tag, rule.Match))
                {
                    return AbilityFailure.MissingTags;
                }

                if (rule.Use == SkillTagUse.TargetRequired && !target.Entity.Tags.Has(rule.Tag, rule.Match))
                {
                    return AbilityFailure.MissingTags;
                }

                if (rule.Use == SkillTagUse.SourceBlocked && Owner.Tags.Has(rule.Tag, rule.Match))
                {
                    return AbilityFailure.BlockedTags;
                }

                if (rule.Use == SkillTagUse.TargetBlocked && target.Entity.Tags.Has(rule.Tag, rule.Match))
                {
                    return AbilityFailure.BlockedTags;
                }
            }
            foreach (var other in _grants.Values.Select(x => x.Active).Where(x => x != null && x != current))
            {
                if (MatchesIdentity(other.Definition, SkillTagUse.BlockAbilities, definition) &&
                    !(other.Definition.CanCancel && MatchesIdentity(definition, SkillTagUse.CancelAbilities, other.Definition)))
                {
                    return AbilityFailure.BlockedByAbility;
                }
            }

            if (spec.Gate != null)
            {
                return spec.Gate.Check();
            }

            return spec.CoolingDown ? AbilityFailure.Cooldown : AbilityFailure.None;
        }

        private static bool MatchesIdentity(SkillDefinition source, SkillTagUse use, SkillDefinition target)
            => source.TagRules.Where(x => x.Use == use).Any(rule => target.TagRules.Any(tag => tag.Use == SkillTagUse.Identity && GameplayTagRegistry.Matches(tag.Tag, rule.Tag, rule.Match)));

        private void OnTagsChanged()
        {
            foreach (var run in _grants.Values.Select(x => x.Active).Where(x => x != null).ToArray())
            {
                if (run.Definition.TagRules.Any(x => x.Use == SkillTagUse.CancelOnSource && Owner.Tags.Has(x.Tag, x.Match)))
                {
                    run.Cancel();
                }
            }
        }

        internal void CommitCooldown(AbilitySpec spec)
        {
            if (_disposed || !Owner.IsAlive || Find(spec.Handle) != spec)
            {
                return;
            }

            if (spec.Gate != null)
            {
                spec.Gate.Commit();
                return;
            }
            if (spec.Definition.CooldownSeconds <= 0)
            {
                return;
            }

            spec.CoolingDown = true;
            spec.CooldownEndsAt = Owner.World.Time + spec.Definition.CooldownSeconds;
            spec.CooldownTimer = Owner.World.Timers.ScheduleAt(spec.CooldownEndsAt, () =>
{
    spec.CoolingDown = false;
    spec.CooldownTimer = TimerHandle.Invalid;
}, usesBudget: false, group: long.MaxValue);
        }

        internal void Finished(AbilityExecution run)
        {
            if (run.Spec.Active == run)
            {
                run.Spec.Active = null;
            }

            Ended?.Invoke(run);
        }

        /// <summary>事件必须属于这次授予的这一次运行；不缓存过早信号，也不在暂停时推进玩法。</summary>
        public bool SendSignal(AbilityHandle handle, long executionId, string eventTag, object payload = null)
        {
            if (_disposed || !Owner.IsAlive || !Owner.World.CanFight || !Owner.World.Catalog.Tags.Contains(eventTag))
            {
                return false;
            }

            var run = Find(handle)?.Active;
            return run != null && run.Id == executionId && run.Signal(new AbilitySignal(eventTag, payload));
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Owner.Tags.Changed -= OnTagsChanged;
            foreach (var spec in _grants.Values.ToArray())
            {
                Revoke(spec.Handle);
            }

            Started = null;
            Ended = null;
        }
    }
}
