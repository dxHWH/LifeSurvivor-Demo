using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 把敌人的真实 2D 接触转换成配置技能。伤害、无敌与死亡仍只由通用 Buff 系统处理。
    /// 每个物理步共享一个执行票据，Enter/Stay 和多碰撞体不能在同一步重复处理同一目标。
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(CombatantBehaviour))]
    public sealed class EnemyContactAttack : MonoBehaviour
    {
        [SerializeField] private CombatSkillAsset contactSkill;
        private CombatSessionBehaviour _session;
        private CombatantBehaviour _source;
        private SkillDefinition _skill;
        private AbilityHandle _ability;
        private double _lastPhysicsTime = double.NegativeInfinity;
        private EffectExecution _execution;
        private EffectExecution _dashExecution;
        private double _dashDamage;

        /// <summary>整次冲刺共用票据；替代普通接触伤害，不能让 Enter/Stay 或多 Collider 再次命中。</summary>
        public void BeginDash(double damage) { _dashDamage = damage; _dashExecution = new EffectExecution(); }
        public void EndDash() { _source?.Runtime?.Abilities.Cancel(_ability); _dashExecution = null; _execution = null; }

        /// <summary>在 EnemyPawn 的每次租用配置阶段调用，不能沿用上一租用的命中票据。</summary>
        public void Initialize(CombatSessionBehaviour session)
        {
            Stop();
            if (contactSkill == null) throw new System.InvalidOperationException("Assign enemy Contact Skill asset.");
            _session = session; _source = GetComponent<CombatantBehaviour>();
            _skill = session.Runtime.Catalog.Get<SkillDefinition>(contactSkill.Data.Id);
            EnsureAbility();
        }
        /// <summary>
        /// 优先在 CombatantBehaviour.afterCreate 的出生初始化范围内授予。
        /// 若项目单独在该范围外初始化非激活对象，则由 OnEnable 兜底；Find 确保两条路径不会重复授予。
        /// </summary>
        private void OnEnable() => EnsureAbility();
        private void EnsureAbility()
        {
            if (_source == null || !_source.Target.IsAlive || _skill == null) return;
            if (_source.Runtime.Abilities.Find(_ability) == null) _ability = _source.Runtime.Abilities.Grant(_skill.Id);
        }
        public void Stop()
        { EndDash(); _source?.Runtime?.Abilities.Revoke(_ability); _ability = default; _session = null; _source = null; _skill = null; _execution = null; _lastPhysicsTime = double.NegativeInfinity; }
        private void OnTriggerEnter2D(Collider2D other) => Contact(other);
        private void OnTriggerStay2D(Collider2D other) => Contact(other);
        private void Contact(Collider2D other)
        {
            if (_session == null || !_session.CanFight || _source == null || !_source.Target.IsAlive) return;
            var target = other.GetComponentInParent<CombatantBehaviour>();
            if (target == null || !target.Target.IsAlive || !_session.Runtime.Catalog.Rules.IsHostile(_source.Runtime.Faction, target.Runtime.Faction)) return;
            if (_execution == null || _lastPhysicsTime != Time.fixedTimeAsDouble)
            { _lastPhysicsTime = Time.fixedTimeAsDouble; _execution = new EffectExecution(); }
            var attack = _source.Runtime.Capture();
            if (_dashExecution != null)
                attack = new AttackSnapshot(attack.Source, attack.Faction, _dashDamage, attack.CritChance, attack.CritMultiplier);
            // 接触和冲刺只提供目标/快照，标签阻止、取消、前摇与去重由统一能力入口负责。
            // 投递仍是命中条目，不调用范围扫描，保留原有 Enter/Stay 的实际接触语义。
            _source.Runtime.Abilities.TryActivate(_ability, new AbilityRequest(target.Target, run =>
            {
                SkillExecutor.Execute(run.Definition, SkillTrigger.Hit, run.Owner.Target, run.Target, run.Attack, run.Effects);
                return true;
            }, _dashExecution ?? _execution, attack));
        }
        private void OnDisable() => Stop();
    }
}
