using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 大 Boss 的独立行为：预警锁方向→冲刺→收招→冷却追踪。
    /// AI 查询移动意图，计时使用本局战斗时钟；暂停、结束和池回收不会遗留加速或命中票据。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BossDash : MonoBehaviour
    {
        public enum DashPhase { Chase, Warning, Dash, Recovery }
        [SerializeField] private CombatBossDashAsset settings;
        [SerializeField] private SpriteRenderer warning;
        private CombatantBehaviour _combat;
        private EnemyContactAttack _contact;
        private BossDashDefinition _data;
        private Vector2 _direction;
        private double _deadline, _damageScale;
        private long _speedHandle;
        public DashPhase Phase { get; private set; }

        public void Initialize(CombatantBehaviour combat, EnemyContactAttack contact, double damageScale)
        {
            Stop();
            if (settings == null || warning == null) throw new System.InvalidOperationException("Boss needs dash settings and warning SpriteRenderer.");
            _combat = combat; _contact = contact; _damageScale = damageScale;
            _data = combat.Session.Runtime.Catalog.Get<BossDashDefinition>(settings.Data.Id);
            Phase = DashPhase.Chase; _deadline = combat.Session.Runtime.Time;
        }

        /// <returns>true 表示本帧由技能控制方向，包括预警和收招时的零方向。</returns>
        public bool TryGetMovement(APawn target, out Vector3 input)
        {
            input = Vector3.zero;
            if (_combat == null || !_combat.Target.IsAlive || !_combat.Session.CanFight || target == null) return true;
            double now = _combat.Session.Runtime.Time;
            if (Phase == DashPhase.Chase)
            {
                Vector2 offset = target.transform.position - transform.position;
                if (now < _deadline || offset.sqrMagnitude > _data.TriggerRange * _data.TriggerRange) return false;
                _direction = offset.sqrMagnitude > 0 ? offset.normalized : Vector2.right;
                Phase = DashPhase.Warning; _deadline = now + _data.WarningSeconds;
                ShowWarning();
            }
            else if (now >= _deadline)
            {
                if (Phase == DashPhase.Warning)
                {
                    warning.enabled = false;
                    Phase = DashPhase.Dash; _deadline = now + _data.Duration;
                    var stats = _combat.Runtime.Stats;
                    // 速度仍按配置的目标速度减当前值计算；贡献与撤销交给 Buff，避免旁路写 StatSet。
                    _speedHandle = _combat.Runtime.Buffs.Apply(new BuffSpec(_data.SpeedBuff, _combat.Runtime.Capture(),
                        new EffectExecution(), "boss.dash.speed", parameters: new System.Collections.Generic.Dictionary<string, double>
                        { ["SpeedDelta"] = _data.Speed - stats.Get(StatRole.MoveSpeed) })).Handle;
                    _contact.BeginDash(_data.Damage * _damageScale);
                }
                else if (Phase == DashPhase.Dash)
                {
                    ClearDash(); Phase = DashPhase.Recovery; _deadline = now + _data.RecoverySeconds;
                }
                else
                {
                    Phase = DashPhase.Chase; _deadline = now + _data.CooldownSeconds;
                    return false;
                }
            }
            if (Phase == DashPhase.Dash) input = _direction;
            return true;
        }

        private void ShowWarning()
        {
            // 完整覆盖身体扫过的宽度与两端半径；预警起点和方向都锁在开始这一刻。
            float diameter = GetComponent<CircleCollider2D>().radius * Mathf.Abs(transform.lossyScale.x) * 2;
            float travel = (float)(_data.Speed * _data.Duration);
            warning.transform.position = transform.position + (Vector3)(_direction * (travel * 0.5f));
            warning.transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(_direction.y, _direction.x) * Mathf.Rad2Deg);
            warning.transform.localScale = new Vector3((travel + diameter) / Mathf.Abs(transform.lossyScale.x),
                diameter / Mathf.Abs(transform.lossyScale.y), 1);
            warning.enabled = true;
        }
        private void ClearDash()
        {
            if (_combat != null && _combat.Runtime != null && _speedHandle != 0) _combat.Runtime.Buffs.Remove(_speedHandle);
            _speedHandle = 0; _contact?.EndDash();
        }
        public void Stop()
        {
            ClearDash(); if (warning != null) warning.enabled = false;
            _combat = null; _contact = null; _data = null; _direction = Vector2.zero;
            _deadline = 0; Phase = DashPhase.Chase;
        }
        private void OnDisable() => Stop();
    }
}
