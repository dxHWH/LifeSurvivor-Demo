using System.Collections.Generic;
using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>
    /// 池化直线弹体：使用 CircleCast 连续扫掠当前步，按距离/出生身份排序，避免高速弹穿透目标。
    /// 只处理带有效 Combatant 的碰撞体，当前 Terrain=Ignore 不阻挡地形；多个碰撞体由核心去重。
    /// </summary>
    public sealed class ACombatProjectileActor : AActor, IAmmunitionGeometry
    {
        [Tooltip("独立显示子物体；枪口偏移只在这里渐退，根物体保持真实扫掠轨迹。")]
        [SerializeField]
        private Transform visual;
        [Tooltip("显示子层中的尾迹；每次借出、重新定位和回收都清空历史点。")]
        [SerializeField]
        private TrailRenderer[] trails;
        [Tooltip("可选飞行动画。直接按本局时钟采样，表现 Prefab 的 Animator 应禁用。")]
        [SerializeField]
        private GameObject flightAnimationRoot;
        [SerializeField]
        private AnimationClip flightAnimation;
        [Tooltip("末次命中后在本 Actor 内播放溅射，结束后归还同一池；没有独立伤害区域。")]
        [SerializeField]
        private GameObject impactVisual;
        [SerializeField]
        private AnimationClip impactAnimation;
        private Vector3 _launchOffset;
        private float _launchBlendDistance;
        private ACombatSessionBehaviour _session;
        private Vector2 _direction;
        private double _lastSimulationTime;
        private double _bornAt;
        private double _impactAt;
        private bool _impacting;
        private Vector3 _contactPosition;

        public ProjectileDelivery Delivery
        {
            get;
            private set;
        }

        private struct Contact
        {
            internal CombatTarget Target;
            internal float Distance;
        }

        private readonly List<Contact> _contacts = new List<Contact>();

        /// <summary>仅在池的配置委托内调用，每枚生成时各自捕获攻击数值；无需依赖 Awake。</summary>
        public void Initialize(ACombatSessionBehaviour session, Combatant source, long weapon, SkillDefinition skill, Vector3 position, Vector2 direction, AttackSnapshot? snapshot = null, Vector3? visualOrigin = null)
        {
            ResetTrails(false); // 先停止采点，不能把旧租用的位置连到新枪口。
            _session = session;
            _direction = direction.normalized;
            _lastSimulationTime = session.Runtime.Time;
            _bornAt = _lastSimulationTime;
            _impacting = false;
            transform.position = position;
            transform.right = _direction;
            _launchOffset = visualOrigin.HasValue ? transform.InverseTransformVector(visualOrigin.Value - position) : Vector3.zero;
            _launchBlendDistance = visualOrigin.HasValue ? Mathf.Max(0.1f, Vector3.Distance(visualOrigin.Value, position) * 2) : 0.1f;
            if (visual != null)
            {
                visual.localPosition = _launchOffset;
            }

            Delivery = new ProjectileDelivery(source, weapon, skill, snapshot, this);
            session.RegisterProjectile(this);
            ResetAnimationVisuals();
            ResetTrails(true); // 根位置、朝向和枪口显示偏移全部就位后，才开启本次尾迹。
        }

        public void Advance(double deltaTime)
        {
            if (_session == null || !_session.CanFight || Delivery == null || IsRetiring)
            {
                return;
            }

            if (_impacting)
            {
                // 溅射只有显示，不再扫掠。仍占原池槽，暂停冻结，结束会话会统一 Despawn。
                float age = (float)(_session.Runtime.Time - _impactAt);
                if (age >= impactAnimation.length)
                {
                    Despawn();
                    return;
                }
                impactAnimation.SampleAnimation(impactVisual, age);
                return;
            }
            // 前摇可能在本次 Advance 的中间完成；新弹体只能使用出生后的那段时间，不能多飞一整步。
            double elapsed = System.Math.Min(deltaTime, System.Math.Max(0, _session.Runtime.Time - _lastSimulationTime));
            _lastSimulationTime = _session.Runtime.Time;
            double distance = Delivery.StepDistance(elapsed);
            if (Delivery.Ended)
            {
                Despawn();
                return;
            }
            if (distance <= 0)
            {
                return;
            }

            _contacts.Clear();
            var hits = Physics2D.CircleCastAll(transform.position, (float)Delivery.Radius, _direction, (float)distance, _session.Runtime.Catalog.Rules.HitLayerMask);
            foreach (var hit in hits)
            {
                var combatant = hit.collider.GetComponentInParent<CombatantBehaviour>();
                if (combatant != null)
                {
                    _contacts.Add(new Contact
                    {
                        Target = combatant.Target,
                        Distance = hit.distance
                    });
                }
            }
            _contacts.Sort((a, b) =>
{
    int order = a.Distance.CompareTo(b.Distance);
    return order != 0 ? order : a.Target.Identity.Birth.CompareTo(b.Target.Identity.Birth);
});
            foreach (var contact in _contacts)
            {
                if (!_session.CanFight || Delivery.Ended || IsRetiring)
                {
                    break;
                }

                _contactPosition = transform.position + (Vector3)(_direction * contact.Distance);
                bool accepted = Delivery.TryHit(contact.Target);
                // 玩家致命受击可同步关闭本局并清理此弹体。先验证生命周期，再触碰表现或 Delivery。
                if (IsRetiring || _session == null || !_session.CanFight || Delivery == null)
                {
                    return;
                }

                if (accepted && Delivery.Ended && impactVisual != null && impactAnimation != null && impactAnimation.length > 0)
                {
                    transform.position += (Vector3)(_direction * contact.Distance);
                    _impacting = true;
                    _impactAt = _session.Runtime.Time;
                    ResetTrails(false);
                    if (visual != null)
                    {
                        visual.gameObject.SetActive(false);
                    }

                    impactVisual.SetActive(true);
                    impactVisual.transform.rotation = Quaternion.identity; // 地面溅射不随飞行方向翻转。
                    impactAnimation.SampleAnimation(impactVisual, 0);
                    return;
                }
            }
            if (IsRetiring || _session == null || !_session.CanFight)
            {
                return;
            }

            transform.position += (Vector3)(_direction * (float)distance);
            Delivery.CommitDistance(distance);
            if (visual != null)
            {
                // 出膛后在很短的飞行距离内回到原弹道；偏移不参与 CircleCast、命中名额或距离累计。
                float remaining = 1 - Mathf.Clamp01((float)Delivery.Distance / _launchBlendDistance);
                visual.localPosition = _launchOffset * remaining;
            }
            if (flightAnimation != null && flightAnimationRoot != null && flightAnimation.length > 0)
            {
                flightAnimation.SampleAnimation(flightAnimationRoot, (float)((_session.Runtime.Time - _bornAt) % flightAnimation.length));
            }

            if (Delivery.Ended)
            {
                Despawn();
            }
        }

        protected override void OnPoolAcquire()
        {
            ResetTrails(false);
            base.OnPoolAcquire();
            EnabledTickPhases = TickPhases.None; // 会话统一推进，不让 World 再给同一弹体计时。
            Delivery = null;
            _session = null;
            _direction = Vector2.zero;
            _contacts.Clear();
            _launchOffset = Vector3.zero;
            _launchBlendDistance = 0.1f;
            if (visual != null)
            {
                visual.localPosition = Vector3.zero;
            }

            _bornAt = _impactAt = 0;
            _impacting = false;
            ResetAnimationVisuals();
        }

        protected override void OnRetire()
        {
            ResetTrails(false); // 退休立即清除，不能等安全归还边界才让旧尾迹消失。
            if (impactVisual != null)
            {
                impactVisual.SetActive(false);
            }

            if (flightAnimationRoot != null)
            {
                flightAnimationRoot.SetActive(false);
            }

            _impacting = false;
            Delivery?.Cancel();
            if (_session != null)
            {
                _session.UnregisterProjectile(this);
            }

            base.OnRetire();
        }

        protected override void OnPoolRelease()
        {
            ResetTrails(false);
            Delivery = null;
            _session = null;
            _contacts.Clear();
            _launchOffset = Vector3.zero;
            if (visual != null)
            {
                visual.localPosition = Vector3.zero;
            }

            _impacting = false;
            _bornAt = _impactAt = 0;
            ResetAnimationVisuals();
            base.OnPoolRelease();
        }

        private void ResetAnimationVisuals()
        {
            // 只复位纯显示子树。原标准弹没有这些可选字段，保留既有尾迹与投递路径。
            if (visual != null)
            {
                visual.gameObject.SetActive(true);
            }

            if (flightAnimationRoot != null)
            {
                flightAnimationRoot.SetActive(true);
                if (flightAnimation != null)
                {
                    flightAnimation.SampleAnimation(flightAnimationRoot, 0);
                }
            }
            if (impactVisual != null)
            {
                impactVisual.transform.localRotation = Quaternion.identity;
                if (impactAnimation != null)
                {
                    impactAnimation.SampleAnimation(impactVisual, 0);
                }

                impactVisual.SetActive(false);
            }
        }

        public IEnumerable<CombatTarget> TargetsInRadius(double radius) => _session.TargetsInRadius(_contactPosition, radius);

        public void Knockback(CombatTarget target, long buffHandle, double speed, bool radial)
            => _session?.ApplyKnockback(target, buffHandle, radial ? _contactPosition : _contactPosition - (Vector3)_direction, _direction, (float)speed);

        public ILightningChainPresentation BeginLightning(CombatTarget origin)
            => _session != null && Delivery != null ? _session.BeginLightning(Delivery.Attack.Source, origin) : null;

        public void Explosion(double radius) => _session?.ShowAmmunitionImpact(Delivery.Attack.Source, _contactPosition, _contactPosition, (float)radius, false);

        /// <summary>不依赖 Awake 的组件缓存；序列化引用在非激活池工厂中也可直接使用。</summary>
        private void ResetTrails(bool emitting)
        {
            if (trails == null)
            {
                return;
            }

            foreach (var trail in trails)
            {
                if (trail == null)
                {
                    continue;
                }

                trail.autodestruct = false; // 生命周期只归 ActorPool 管理。
                trail.emitting = false;
                trail.Clear();
                trail.emitting = emitting;
            }
        }
    }
}
