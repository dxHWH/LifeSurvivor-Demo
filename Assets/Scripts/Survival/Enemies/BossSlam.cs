using System;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// Boss 原地砸地：近身时授予并触发自身中心的范围技能，前摇、收招和冷却由原 Ability/TimerScope 管理。
    /// 本组件只控制 AI 停步和接触攻击互斥，不另算伤害，不用动画帧提交命中。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BossSlam : ActorComponent
    {
        protected override int InitializationOrder => 20;

        public readonly struct Presentation
        {
            public readonly CombatIdentity Source;
            public readonly Vector3 Origin;
            public readonly double Elapsed;
            public readonly double Windup;
            public readonly double Recovery;
            public readonly float Radius;
            public readonly bool Released;

            public Presentation(CombatIdentity source, Vector3 origin, double elapsed, SkillDefinition skill, bool released)
            {
                Source = source;
                Origin = origin;
                Elapsed = elapsed;
                Windup = skill.WindupSeconds;
                Recovery = skill.RecoverySeconds;
                Radius = (float)skill.AreaRadius;
                Released = released;
            }
        }

        [SerializeField]
        private CombatSkillAsset skill;
        [SerializeField]
        private BossSlamVisual presentation;
        private CombatantBehaviour _combat;
        private Combatant _owner;
        private EnemyContactAttack _contact;
        private AbilityHandle _ability;
        private AbilityExecution _run;
        private Vector3 _origin;

        public BossSlamVisual Visual => presentation;

        public bool IsActive => _run != null && _run.IsActive;

        protected override void OnActorStart(ActorComponentContext context)
        {
            var contextRun = SurvivalActorContext.Require(context, Owner);
            var combat = contextRun.Combat;
            var contact = Owner.GetComponent<EnemyContactAttack>();
            if (contact == null || !contact.IsRunning)
            {
                throw new InvalidOperationException("砸地需要所属 Actor 已启动接触攻击。");
            }

            if (skill == null || presentation == null || !presentation.Ready)
            {
                throw new InvalidOperationException("Boss 砸地需要正式技能、48 帧动作和地面范围显示引用。");
            }

            var definition = combat.Session.Runtime.Catalog.Get<SkillDefinition>(skill.Data.Id);
            if (definition.Delivery != DeliveryPolicy.InstantArea || definition.TargetPolicy != AbilityTargetPolicy.Self ||
                definition.WindupSeconds <= 0 || definition.RecoverySeconds <= 0 || !string.IsNullOrEmpty(definition.ReleaseEvent))
            {
                throw new InvalidOperationException("Boss 砸地必须使用带前后摇的自身中心范围技能。");
            }

            _combat = combat;
            _owner = combat.Runtime;
            _contact = contact;
            _ability = _owner.Abilities.Grant(definition.Id);
            _owner.Abilities.Ended += OnEnded;
        }

        /// <returns>技能运行期间为 true，AI 应提交零移动，不能同时启动冲撞。</returns>
        public bool TryGetMovement(APawn target, out Vector3 input)
        {
            input = Vector3.zero;
            if (_combat == null || !_combat.Target.IsAlive || !_combat.Session.CanFight || target == null)
            {
                return true;
            }

            if (IsActive)
            {
                return true;
            }

            var spec = _owner.Abilities.Find(_ability);
            if (spec == null || _owner.World.Time < spec.CooldownEndsAt)
            {
                return false;
            }

            double radius = spec.Definition.AreaRadius;
            if (((Vector2)(target.transform.position - transform.position)).sqrMagnitude > radius * radius)
            {
                return false;
            }
            // Self 目标让原 CombatSession 在 Boss 中心取样范围。玩家可以在前摇结束前离开预警圆。
            var accepted = _combat.Session.TryActivate(_combat, _ability, _combat.Target);
            if (!accepted.Accepted || !accepted.Execution.IsActive)
            {
                return false;
            }

            _run = accepted.Execution;
            _origin = transform.position;
            _contact.SetSuppressed(this, true);
            Owner.StopSimulation();
            return true;
        }

        public bool TryGetPresentation(out Presentation state)
        {
            state = default;
            if (!IsActive || _combat == null || !_combat.Target.IsAlive || _combat.Runtime != _owner)
            {
                return false;
            }

            state = new Presentation(_owner.Identity, _origin, _owner.World.Time - _run.StartedAt, _run.Definition, _run.Committed);
            return true;
        }

        private void OnEnded(AbilityExecution run)
        {
            if (!run.Handle.Equals(_ability))
            {
                return;
            }

            _run = null;
            _contact?.SetSuppressed(this, false);
            if (presentation != null)
            {
                presentation.Hide();
            }
        }

        protected override void OnActorStop(ActorComponentStopReason reason)
        {
            // 先解除通知再撤销能力，死亡/回收中触发 Ended 时不会重入清理旧出生。
            if (_owner != null)
            {
                _owner.Abilities.Ended -= OnEnded;
                _owner.Abilities.Revoke(_ability);
            }
            _contact?.SetSuppressed(this, false);
            if (presentation != null)
            {
                presentation.Hide();
            }

            _owner = null;
            _combat = null;
            _contact = null;
            _run = null;
            _ability = default;
            _origin = Vector3.zero;
        }
    }
}
