using System.Collections.Generic;
using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>
    /// 池化直线弹体：使用 CircleCast 连续扫掠当前步，按距离/出生身份排序，避免高速弹穿透目标。
    /// 只处理带有效 Combatant 的碰撞体，当前 Terrain=Ignore 不阻挡地形；多个碰撞体由核心去重。
    /// </summary>
    public sealed class CombatProjectileActor : AActor
    {
        private CombatSessionBehaviour _session;
        private Vector2 _direction;
        private double _lastSimulationTime;
        public ProjectileDelivery Delivery { get; private set; }
        private struct Contact
        {
            internal CombatTarget Target;
            internal float Distance;
        }
        private readonly List<Contact> _contacts = new List<Contact>();

        /// <summary>仅在池的配置委托内调用，每枚生成时各自捕获攻击数值；无需依赖 Awake。</summary>
        public void Initialize(CombatSessionBehaviour session, Combatant source, long weapon, SkillDefinition skill, Vector3 position, Vector2 direction, AttackSnapshot? snapshot = null)
        {
            _session = session; _direction = direction.normalized;
            _lastSimulationTime = session.Runtime.Time;
            transform.position = position;
            transform.right = _direction;
            Delivery = new ProjectileDelivery(source, weapon, skill, snapshot);
            session.RegisterProjectile(this);
        }
        public void Advance(double deltaTime)
        {
            if (_session == null || !_session.CanFight || Delivery == null || IsRetiring) return;
            // 前摇可能在本次 Advance 的中间完成；新弹体只能使用出生后的那段时间，不能多飞一整步。
            double elapsed = System.Math.Min(deltaTime, System.Math.Max(0, _session.Runtime.Time - _lastSimulationTime));
            _lastSimulationTime = _session.Runtime.Time;
            double distance = Delivery.StepDistance(elapsed);
            if (Delivery.Ended) { Despawn(); return; }
            if (distance <= 0) return;
            _contacts.Clear();
            var hits = Physics2D.CircleCastAll(transform.position, (float)Delivery.Radius, _direction, (float)distance, _session.Runtime.Catalog.Rules.HitLayerMask);
            foreach (var hit in hits)
            {
                var combatant = hit.collider.GetComponentInParent<CombatantBehaviour>();
                if (combatant != null) _contacts.Add(new Contact { Target = combatant.Target, Distance = hit.distance });
            }
            _contacts.Sort((a, b) => { int order = a.Distance.CompareTo(b.Distance); return order != 0 ? order : a.Target.Identity.Birth.CompareTo(b.Target.Identity.Birth); });
            foreach (var contact in _contacts)
            {
                if (!_session.CanFight || Delivery.Ended || IsRetiring) break;
                Delivery.TryHit(contact.Target);
            }
            if (IsRetiring || _session == null || !_session.CanFight) return;
            transform.position += (Vector3)(_direction * (float)distance);
            Delivery.CommitDistance(distance);
            if (Delivery.Ended) Despawn();
        }
        protected override void OnPoolAcquire()
        {
            base.OnPoolAcquire();
            EnabledTickPhases = TickPhases.None; // 会话统一推进，不让 World 再给同一弹体计时。
            Delivery = null; _session = null; _direction = Vector2.zero; _contacts.Clear();
        }
        protected override void OnRetire()
        {
            Delivery?.Cancel();
            if (_session != null) _session.UnregisterProjectile(this);
            base.OnRetire();
        }
        protected override void OnPoolRelease()
        {
            Delivery = null; _session = null; _contacts.Clear();
            base.OnPoolRelease();
        }
    }
}
