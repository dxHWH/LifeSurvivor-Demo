using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 把敌人的真实 2D 接触转换成配置技能。伤害、无敌与死亡仍只由通用 Buff 系统处理。
    /// 每个物理步共享一个执行票据，Enter/Stay 和多碰撞体不能在同一步重复处理同一目标。
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(CombatantBehaviour))]
    public sealed class EnemyContactAttack : ActorComponent
    {
        [SerializeField]
        private CombatSkillAsset contactSkill;
        [Tooltip("可选的命中表现接收端；不参与技能执行和伤害判定。")]
        [SerializeField]
        private MonoBehaviour attackPresentation;
        private long _impactSequence;
        private ACombatSessionBehaviour _session;
        private CombatantBehaviour _source;
        private SkillDefinition _skill;
        private AbilityHandle _ability;
        private double _lastPhysicsTime = double.NegativeInfinity;
        private EffectExecution _execution;
        private EffectExecution _dashExecution;
        private double _dashDamage;
        private readonly System.Collections.Generic.HashSet<object> _suppressors = new System.Collections.Generic.HashSet<object>();

        /// <summary>原地范围技能运行时暂停普通接触伤害；来源各自解除，不干扰其他控制原因。</summary>
        public void SetSuppressed(object reason, bool suppressed)
        {
            if (suppressed)
            {
                _suppressors.Add(reason);
            }
            else
            {
                _suppressors.Remove(reason);
            }
        }

        /// <summary>整次冲刺共用票据；替代普通接触伤害，不能让 Enter/Stay 或多 Collider 再次命中。</summary>
        public void BeginDash(double damage)
        {
            _dashDamage = damage;
            _dashExecution = new EffectExecution();
        }

        public void EndDash()
        {
            _source?.Runtime?.Abilities.Cancel(_ability);
            _dashExecution = null;
            _execution = null;
        }

        /// <summary>所属 Actor 在出生初始化范围内调用，不能沿用上一租用的命中票据。</summary>
        protected override void OnActorStart(ActorComponentContext context)
        {
            var run = SurvivalActorContext.Require(context, Owner);
            if (contactSkill == null)
            {
                throw new System.InvalidOperationException("Assign enemy Contact Skill asset.");
            }

            _session = run.Combat.Session;
            _source = run.Combat;
            _skill = _session.Runtime.Catalog.Get<SkillDefinition>(contactSkill.Data.Id);
            _ability = _source.Runtime.Abilities.Grant(_skill.Id);
        }

        protected override void OnActorStop(ActorComponentStopReason reason)
        {
            EndDash();
            _source?.Runtime?.Abilities.Revoke(_ability);
            _ability = default;
            _session = null;
            _source = null;
            _skill = null;
            _execution = null;
            _lastPhysicsTime = double.NegativeInfinity;
            _impactSequence = 0;
            _suppressors.Clear();
            // 退休立即清表现；实际停用发生在安全归还边界，不等待攻击动画播完。
            if (attackPresentation != null && attackPresentation is IEnemyAttackPresentation view)
            {
                try
                {
                    view.ResetEnemyPresentation();
                }
                catch (System.Exception error)
                {
                    Debug.LogException(error, attackPresentation);
                }
            }
        }

        private void OnTriggerEnter2D(Collider2D other) => Contact(other);

        private void OnTriggerStay2D(Collider2D other) => Contact(other);

        private void Contact(Collider2D other)
        {
            if (_suppressors.Count > 0 || _session == null || !_session.CanFight || _source == null || !_source.Target.IsAlive)
            {
                return;
            }

            var target = other.GetComponentInParent<CombatantBehaviour>();
            if (target == null || !target.Target.IsAlive || !_session.Runtime.Catalog.Rules.IsHostile(_source.Runtime.Faction, target.Runtime.Faction))
            {
                return;
            }

            if (_execution == null || _lastPhysicsTime != Time.fixedTimeAsDouble)
            {
                _lastPhysicsTime = Time.fixedTimeAsDouble;
                _execution = new EffectExecution();
            }
            var attack = _source.Runtime.Capture();
            if (_dashExecution != null)
            {
                attack = new AttackSnapshot(attack.Source, attack.Faction, _dashDamage, attack.CritChance, attack.CritMultiplier);
            }
            // 致命伤害可同步结束整局并清空组件字段，先捕获本次出生、实际目标方向和会话。
            var source = _source;
            var session = _session;
            var sourceIdentity = attack.Source;
            var targetIdentity = target.Target.Identity;
            Vector2 direction = target.transform.position - transform.position;
            bool isDash = _dashExecution != null;
            // 接触和冲刺只提供目标/快照，标签阻止、取消、前摇与去重由统一能力入口负责。
            // 投递仍是命中条目，不调用范围扫描，保留原有 Enter/Stay 的实际接触语义。
            _source.Runtime.Abilities.TryActivate(_ability, new AbilityRequest(target.Target, run =>
{
    var results = SkillExecutor.Execute(run.Definition, SkillTrigger.Hit, run.Owner.Target, run.Target, run.Attack, run.Effects);
    // TryActivate/Committed 不代表扣血成功。只读取原结算结果；无敌、重复或零扣血不重播动作。
    // 退出、死亡、池复用可能已在 Execute 内发生，此后不能再访问旧 _source.Runtime。
    if (session != null && session == _session && session.CanFight && source != null && source == _source &&
        source.Target.IsAlive && source.Target.Identity.Equals(sourceIdentity))
    {
        bool dealtDamage = false;
        foreach (var result in results.Values)
        {
            foreach (var damage in result.Damage)
            {
                if (damage.Applied && damage.HealthLoss > 0 && damage.Source.Equals(sourceIdentity) && damage.Target.Equals(targetIdentity))
                {
                    dealtDamage = true;
                }
            }
        }

        if (dealtDamage)
        {
            NotifyImpact(new EnemyContactImpact(sourceIdentity, ++_impactSequence, direction, session.Runtime.Time, isDash));
        }
    }
    return true;
}, _dashExecution ?? _execution, attack));
        }

        private void NotifyImpact(EnemyContactImpact impact)
        {
            if (attackPresentation == null || !attackPresentation.isActiveAndEnabled || !(attackPresentation is IEnemyAttackPresentation view))
            {
                return;
            }
            // 表现故障不得把已经造成的伤害变成投递失败，也不得影响后续接触或能力冷却提交。
            try
            {
                view.OnContactImpact(impact);
            }
            catch (System.Exception error)
            {
                Debug.LogException(error, attackPresentation);
            }
        }
    }
}
