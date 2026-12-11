using System.Collections.Generic;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 独立池化手雷：固定落点的抛物线只影响表现，保险到期统一调用 AreaDelivery。
    /// 对象不占用标准子弹的池，也不发送枪口开火通知；退休取消本次计时，安全边界后才能再次借出。
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class AFragmentationGrenadeActor : AActor
    {
        [SerializeField]
        private SpriteRenderer bodyDisplay;
        private PlayerSkills _owner;
        private ACombatSessionBehaviour _session;
        private Combatant _source;
        private SkillDefinition _skill;
        private GrenadeFlight _flight;
        private Vector2 _origin;
        private Vector2 _target;
        private Mesh _mesh;
        private MeshRenderer _renderer;
        private readonly List<Vector3> _vertices = new List<Vector3>(400);
        private readonly List<Color> _colors = new List<Color>(400);
        private readonly List<int> _triangles = new List<int>(600);

        public void Initialize(PlayerSkills owner, ACombatSessionBehaviour session, PlayerSkillDefinition settings,
            SkillDefinition skill, AttackSnapshot attack, Vector2 origin, Vector2 target)
        {
            _owner = owner;
            _session = session;
            _source = owner.Runtime.Owner;
            _skill = skill;
            _origin = origin;
            _target = target;
            transform.position = origin;
            EnsureMesh();
            _renderer.enabled = true;
            _flight = new GrenadeFlight(_source, attack, settings, Explode, () => Despawn());
            Draw();
        }

        private void Explode(GrenadeFlight flight)
        {
            if (IsRetiring || _flight != flight || _session == null || !_session.CanFight)
            {
                return;
            }
            // 目标在投出时已锁定；目标敌人死亡或玩家继续移动都不改变爆点。
            _session.ApplyAreaAt(_source, _skill, _target, flight.Attack, flight.Effects);
            if (!IsRetiring && _session != null && _session.CanFight)
            {
                Draw();
            }
        }

        public override void Tick(float deltaTime)
        {
            base.Tick(deltaTime);
            if (_session != null && _session.CanFight && _flight != null && !IsRetiring)
            {
                Draw();
            }
        }

        private void EnsureMesh()
        {
            if (_mesh != null)
            {
                return;
            }

            _mesh = new Mesh
            {
                name = "Fragmentation Grenade"
            };
            _mesh.MarkDynamic();
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = GetComponent<MeshRenderer>();
        }

        private void Draw()
        {
            if (_flight == null)
            {
                return;
            }

            double now = _session.Runtime.Time;
            _vertices.Clear();
            _colors.Clear();
            _triangles.Clear();
            if (!_flight.Exploded)
            {
                float progress = Mathf.Clamp01((float)((now - _flight.ThrownAt) / (_flight.LandsAt - _flight.ThrownAt)));
                transform.position = Vector2.Lerp(_origin, _target, progress);
                float height = 0.7f * Mathf.Sin(progress * Mathf.PI);
                Ellipse(Vector2.zero, new Vector2(.14f, .055f), new Color(.06f, .08f, .065f, .4f), 16);
                Vector2 body = new Vector2(0, height + .12f);
                // 新手绘精灵读取原抛物线高度；落点、保险与伤害仍由同一 GrenadeFlight 决定。
                bodyDisplay.enabled = true;
                bodyDisplay.transform.localPosition = body;
                if (progress >= 1)
                {
                    float pulse = .45f + .35f * Mathf.Sin((float)(now - _flight.LandsAt) * 35);
                    Ellipse(body + new Vector2(.055f, .28f), new Vector2(.035f, .035f), new Color(1, .74f, .31f, pulse), 8);
                    Ring(Vector2.zero, (float)_skill.AreaRadius, .025f, new Color(.78f, .7f, .43f, .2f));
                }
            }
            else
            {
                bodyDisplay.enabled = false;
                transform.position = _target;
                float progress = Mathf.Clamp01((float)((now - _flight.ExplodesAt) / (_flight.RetiresAt - _flight.ExplodesAt)));
                float radius = (float)_skill.AreaRadius * Mathf.Lerp(.15f, 1, Mathf.Sqrt(progress));
                Ring(Vector2.zero, radius, .07f * (1 - progress) + .02f, new Color(1, .74f, .39f, .9f * (1 - progress)));
                Ellipse(Vector2.zero, new Vector2(radius, radius), new Color(.88f, .72f, .43f, .13f * (1 - progress)), 32);
                for (int i = 0; i < 12; i++)
                {
                    float angle = i * Mathf.PI / 6 + .2f;
                    Vector2 direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    Vector2 center = direction * radius * .78f;
                    Vector2 side = new Vector2(-direction.y, direction.x) * .035f;
                    Triangle(center - side, center + side, center + direction * .2f, new Color(1, .86f, .58f, 1 - progress));
                }
            }
            _renderer.sortingOrder = Mathf.Clamp(Mathf.RoundToInt(-transform.position.y * 100) + 30, -30000, 30000);
            bodyDisplay.sortingLayerID = _renderer.sortingLayerID;
            bodyDisplay.sortingOrder = _renderer.sortingOrder + 1;
            _mesh.Clear();
            _mesh.SetVertices(_vertices);
            _mesh.SetColors(_colors);
            _mesh.SetTriangles(_triangles, 0);
            _mesh.RecalculateBounds();
        }

        private void Triangle(Vector2 a, Vector2 b, Vector2 c, Color color)
        {
            int index = _vertices.Count;
            _vertices.Add(a);
            _vertices.Add(b);
            _vertices.Add(c);
            _colors.Add(color);
            _colors.Add(color);
            _colors.Add(color);
            _triangles.Add(index);
            _triangles.Add(index + 1);
            _triangles.Add(index + 2);
        }

        private void Ellipse(Vector2 center, Vector2 radius, Color color, int segments)
        {
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2 / segments;

                float b = (i + 1) * Mathf.PI * 2 / segments;
                Triangle(center, center + new Vector2(Mathf.Cos(a) * radius.x, Mathf.Sin(a) * radius.y),
                    center + new Vector2(Mathf.Cos(b) * radius.x, Mathf.Sin(b) * radius.y), color);
            }
        }

        private void Ring(Vector2 center, float radius, float width, Color color)
        {
            for (int i = 0; i < 48; i++)
            {
                float a = i * Mathf.PI / 24;

                float b = (i + 1) * Mathf.PI / 24;
                var da = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                var db = new Vector2(Mathf.Cos(b), Mathf.Sin(b));
                Triangle(center + da * radius, center + db * radius, center + da * (radius - width), color);
                Triangle(center + db * radius, center + db * (radius - width), center + da * (radius - width), color);
            }
        }

        protected override void OnPoolAcquire()
        {
            base.OnPoolAcquire();
            EnabledTickPhases = TickPhases.Update;
            _flight?.Dispose();
            _flight = null;
            _owner = null;
            _session = null;
            _source = null;
            _skill = null;
            HideVisuals();
        }

        protected override void OnRetire()
        {
            _flight?.Dispose();
            _flight = null;
            _owner?.Unregister(this);
            HideVisuals();
            base.OnRetire();
        }

        protected override void OnPoolRelease()
        {
            HideVisuals();
            _owner = null;
            _session = null;
            _source = null;
            _skill = null;
            base.OnPoolRelease();
        }

        private void HideVisuals()
        {
            // 退休当帧即隐藏，避免安全归还前残留手雷；池复用只恢复显示，不销毁共享 Sprite。
            if (_renderer != null)
            {
                _renderer.enabled = false;
            }

            if (bodyDisplay != null)
            {
                bodyDisplay.enabled = false;
            }
        }

        protected override void OnDestroy()
        {
            _flight?.Dispose();
            if (_mesh != null)
            {
                Destroy(_mesh);
            }

            base.OnDestroy();
        }
    }
}
