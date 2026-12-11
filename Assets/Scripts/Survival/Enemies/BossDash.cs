using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 精英与大 Boss 共用的冲撞行为：预警锁方向→冲刺→收招→冷却追踪。
    /// AI 查询移动意图，计时使用本局战斗时钟；暂停、结束和池回收不会遗留加速或命中票据。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BossDash : ActorComponent
    {
        protected override int InitializationOrder => 10;

        public enum DashPhase
        {
            Chase,
            Warning,
            Dash,
            Recovery
        }

        /// <summary>同一技能状态的只读表现快照，不创建计时器，也不推进 AI 的阶段。</summary>
        public readonly struct Presentation
        {
            public readonly CombatIdentity Source;
            public readonly DashPhase Phase;
            public readonly Vector2 Direction;
            public readonly double StartedAt;
            public readonly double EndsAt;

            public Presentation(CombatIdentity source, DashPhase phase, Vector2 direction, double startedAt, double endsAt)
            {
                Source = source;
                Phase = phase;
                Direction = direction;
                StartedAt = startedAt;
                EndsAt = endsAt;
            }

            public float Progress(double now) => EndsAt <= StartedAt ? 1 : Mathf.Clamp01((float)((now - StartedAt) / (EndsAt - StartedAt)));
        }

        [SerializeField]
        private CombatBossDashAsset settings;
        [SerializeField]
        private SpriteRenderer warning;
        private CombatantBehaviour _combat;
        private EnemyContactAttack _contact;
        private BossDashDefinition _data;
        private Vector2 _direction;
        private double _deadline;
        private double _damageScale;
        private double _phaseStarted;
        private long _speedHandle;
        private Sprite _warningSprite;

        public DashPhase Phase
        {
            get;
            private set;
        }

        public bool TryGetPresentation(out Presentation state)
        {
            state = default;
            if (_combat == null || !_combat.Target.IsAlive || _combat.Session == null || _data == null)
            {
                return false;
            }

            state = new Presentation(_combat.Target.Identity, Phase, _direction, _phaseStarted, _deadline);
            return true;
        }

        protected override void OnActorStart(ActorComponentContext context)
        {
            var run = SurvivalActorContext.Require(context, Owner);
            var combat = run.Combat;
            var contact = Owner.GetComponent<EnemyContactAttack>();
            if (contact == null || !contact.IsRunning)
            {
                throw new System.InvalidOperationException("冲撞需要所属 Actor 已启动接触攻击。");
            }

            if (settings == null || warning == null)
            {
                throw new System.InvalidOperationException("冲撞敌人需要配置和预警 SpriteRenderer。");
            }

            if (warning.sprite == null)
            {
                // 正式预警是按世界距离缩放的单位白块，不依赖旧场景中已经失效的图片引用。
                // 每个池对象只创建一次，复用时继续使用同一 Sprite；不改动 Unity 的共享白纹理。
                if (_warningSprite == null)
                {
                    var texture = Texture2D.whiteTexture;
                    _warningSprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                        new Vector2(0.5f, 0.5f), texture.width, 0, SpriteMeshType.FullRect);
                    _warningSprite.name = "Enemy Dash Warning";
                }
                warning.sprite = _warningSprite;
            }
            _combat = combat;
            _contact = contact;
            _damageScale = run.DashDamageScale;
            _data = combat.Session.Runtime.Catalog.Get<BossDashDefinition>(settings.Data.Id);
            Phase = DashPhase.Chase;
            _deadline = combat.Session.Runtime.Time;
            _phaseStarted = _deadline;
        }

        /// <returns>true 表示本帧由技能控制方向，包括预警和收招时的零方向。</returns>
        public bool TryGetMovement(APawn target, out Vector3 input)
        {
            input = Vector3.zero;
            if (_combat == null || !_combat.Target.IsAlive || !_combat.Session.CanFight || target == null)
            {
                return true;
            }

            double now = _combat.Session.Runtime.Time;
            if (Phase == DashPhase.Chase)
            {
                Vector2 offset = target.transform.position - transform.position;
                if (now < _deadline || offset.sqrMagnitude > _data.TriggerRange * _data.TriggerRange)
                {
                    return false;
                }

                _direction = offset.sqrMagnitude > 0 ? offset.normalized : Vector2.right;
                Phase = DashPhase.Warning;
                _deadline = now + _data.WarningSeconds;
                _phaseStarted = now;
                ShowWarning();
            }
            else if (now >= _deadline)
            {
                if (Phase == DashPhase.Warning)
                {
                    warning.enabled = false;
                    Phase = DashPhase.Dash;
                    _deadline = now + _data.Duration;
                    _phaseStarted = now;
                    var stats = _combat.Runtime.Stats;
                    // 速度仍按配置的目标速度减当前值计算；贡献与撤销交给 Buff，避免旁路写 StatSet。
                    _speedHandle = _combat.Runtime.Buffs.Apply(new BuffSpec(_data.SpeedBuff, _combat.Runtime.Capture(),
                        new EffectExecution(), "boss.dash.speed", parameters: new System.Collections.Generic.Dictionary<string, double>
                        {
                            ["SpeedDelta"] = _data.Speed - stats.Get(StatRole.MoveSpeed)
                        })).Handle;
                    _contact.BeginDash(_data.Damage * _damageScale);
                }
                else if (Phase == DashPhase.Dash)
                {
                    ClearDash();
                    Phase = DashPhase.Recovery;
                    _deadline = now + _data.RecoverySeconds;
                    _phaseStarted = now;
                }
                else
                {
                    Phase = DashPhase.Chase;
                    _deadline = now + _data.CooldownSeconds;
                    _phaseStarted = now;
                    return false;
                }
            }
            if (Phase == DashPhase.Dash)
            {
                input = _direction;
            }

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
            if (_combat != null && _combat.Runtime != null && _speedHandle != 0)
            {
                _combat.Runtime.Buffs.Remove(_speedHandle);
            }

            _speedHandle = 0;
            _contact?.EndDash();
        }

        /// <summary>硬控制取消当前冲撞并进入原冷却；保留出生接线，不结束组件上下文。</summary>
        public void InterruptControl()
        {
            if (_combat == null || _data == null || Phase == DashPhase.Chase)
            {
                return;
            }

            Phase = DashPhase.Chase;
            ClearDash();
            if (warning != null)
            {
                warning.enabled = false;
            }

            _phaseStarted = _combat.Session.Runtime.Time;
            _deadline = _phaseStarted + _data.CooldownSeconds;
            _direction = Vector2.zero;
        }

        protected override void OnActorStop(ActorComponentStopReason reason)
        {
            ClearDash();
            if (warning != null)
            {
                warning.enabled = false;
            }

            _combat = null;
            _contact = null;
            _data = null;
            _direction = Vector2.zero;
            _deadline = _phaseStarted = 0;
            Phase = DashPhase.Chase;
        }

        protected override void OnActorDestroyed()
        {
            if (_warningSprite != null)
            {
                Destroy(_warningSprite);
            }
        }
    }
}
