using System;
using System.Collections.Generic;
using System.Linq;

namespace GamePlayArchitecture.Combat
{
    /// <summary>
    /// 单次技能运行：前摇 → 可选事件等待 → 原子投递 → 后摇 → 结束。
    /// 配置、授予、运行实例、效果施加和异步任务分别保存自己的状态，避免武器组件成为万能管理器。
    /// </summary>
    public sealed class AbilityExecution
    {
        private readonly AbilitySystem _system;
        private readonly AbilityRequest _request;
        private readonly HashSet<AbilityTask> _tasks = new HashSet<AbilityTask>();
        private bool _cancelAfterCommit;

        public AbilitySpec Spec
        {
            get;
        }

        public AbilityHandle Handle => Spec.Handle;

        public Combatant Owner => _system.Owner;

        public long Id
        {
            get;
        }

        /// <summary>创建本次运行的战斗时刻；供表现读取前摇进度，不另建一份计时器。</summary>
        public double StartedAt
        {
            get;
        }

        public SkillDefinition Definition => Spec.Definition;

        public CombatTarget Target
        {
            get;
        }

        public AttackSnapshot Attack
        {
            get;
            private set;
        }

        public EffectExecution Effects => _request.Effects;

        public AbilityPhase Phase
        {
            get;
            private set;
        } = AbilityPhase.Preparing;

        public AbilityFailure Failure
        {
            get;
            private set;
        }

        public bool Committed
        {
            get;
            private set;
        }

        public bool IsActive => Phase != AbilityPhase.Ended && Phase != AbilityPhase.Cancelled && Phase != AbilityPhase.Failed;

        public int TaskCount => _tasks.Count;

        internal AbilityExecution(AbilitySystem system, AbilitySpec spec, AbilityRequest request, long id)
        {
            _system = system;
            Spec = spec;
            _request = request;
            Id = id;
            StartedAt = system.Owner.World.Time;
            Target = spec.Definition.TargetPolicy == AbilityTargetPolicy.Self ? system.Owner.Target : request.Target;
        }

        internal void Start()
        {
            if (!IsActive)
            {
                return;
            }

            if (Definition.WindupSeconds > 0)
            {
                WaitDelay(Definition.WindupSeconds, WaitForRelease);
            }
            else
            {
                WaitForRelease();
            }
        }

        private void WaitForRelease()
        {
            if (!IsActive)
            {
                return;
            }

            if (!string.IsNullOrEmpty(Definition.ReleaseEvent))
            {
                Phase = AbilityPhase.WaitingForEvent;
                WaitEvent(Definition.ReleaseEvent, Definition.EventTimeoutSeconds, _ => Commit());
            }
            else
            {
                Commit();
            }
        }

        private void Commit()
        {
            if (!IsActive || Committed)
            {
                return;
            }

            AbilityFailure failure = _system.Check(Spec, _request, this);
            if (failure != AbilityFailure.None)
            {
                Fail(failure);
                return;
            }
            Phase = AbilityPhase.Committing;
            Attack = _request.AttackOverride ?? Owner.Capture(Spec.Weapon);
            try
            {
                bool delivered = _request.Deliver(this);
                if (!delivered)
                {
                    Finish(AbilityPhase.Failed, AbilityFailure.DeliveryFailed);
                    return;
                }
                Committed = true;
                // 即使投递回调触发取消，已经成功的投递仍算一次提交；取消只影响尚未完成的技能过程。
                _system.CommitCooldown(Spec);
                if (Owner.IsAlive && IsActive)
                {
                    SkillExecutor.Execute(Definition, SkillTrigger.Release, Owner.Target, Target, Attack, Effects, Spec.Weapon);
                }

                if (_cancelAfterCommit || !Owner.IsAlive)
                {
                    Finish(AbilityPhase.Cancelled, AbilityFailure.Cancelled);
                    return;
                }
                Phase = AbilityPhase.Recovery;
                if (Definition.RecoverySeconds > 0)
                {
                    WaitDelay(Definition.RecoverySeconds, End);
                }
                else
                {
                    End();
                }
            }
            catch
            {
                Finish(AbilityPhase.Failed, AbilityFailure.Faulted);
                throw;
            }
        }

        public bool Cancel() => Cancel(false);

        internal bool Cancel(bool force)
        {
            if (!IsActive || (!force && !Definition.CanCancel))
            {
                return false;
            }
            // 投递委托必须原子返回；在其回调内收到取消时，先完成提交判定，不能回滚已发生的伤害。
            if (Phase == AbilityPhase.Committing)
            {
                _cancelAfterCommit = true;
                return true;
            }
            Finish(AbilityPhase.Cancelled, AbilityFailure.Cancelled);
            return true;
        }

        public void End()
        {
            if (!IsActive)
            {
                return;
            }

            if (Phase == AbilityPhase.Committing)
            {
                _cancelAfterCommit = true;
                return;
            }
            Finish(AbilityPhase.Ended, AbilityFailure.None);
        }

        internal void Fail(AbilityFailure failure) => Finish(AbilityPhase.Failed, failure);

        private void Finish(AbilityPhase phase, AbilityFailure failure)
        {
            if (!IsActive)
            {
                return;
            }

            Phase = phase;
            Failure = failure;
            foreach (var task in _tasks.ToArray())
            {
                task.Dispose();
            }

            _system.Finished(this);
        }

        internal void Track(AbilityTask task)
        {
            if (!IsActive || !Owner.IsAlive)
            {
                throw new InvalidOperationException("Cannot add a task to an inactive ability.");
            }

            _tasks.Add(task);
        }

        internal void Untrack(AbilityTask task) => _tasks.Remove(task);

        public WaitDelayTask WaitDelay(double seconds, Action completed)
        {
            Numbers.RequireFinite(seconds, nameof(seconds));
            if (seconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(seconds));
            }

            return new WaitDelayTask(this, seconds, completed);
        }

        public WaitGameplayEventTask WaitEvent(string tag, double timeout, Action<AbilitySignal> completed)
        {
            Owner.World.Catalog.Tags.Require(tag);
            Numbers.RequireFinite(timeout, nameof(timeout));
            if (timeout < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout));
            }

            return new WaitGameplayEventTask(this, tag, timeout, completed);
        }

        internal bool Signal(AbilitySignal signal)
        {
            bool accepted = false;
            // 使用快照，新阶段刚创建的等待不会重复消费同一个外部信号。
            foreach (var task in _tasks.OfType<WaitGameplayEventTask>().ToArray())
            {
                accepted |= task.Signal(signal);
            }

            return accepted;
        }
    }
}
