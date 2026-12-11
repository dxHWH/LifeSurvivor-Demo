using GamePlayArchitecture;
using UnityEngine;
using UnityEngine.Rendering;

namespace LifeSurvivor
{
    /// <summary>独立池化命中光点/死亡尘屑；只有显示组件，没有碰撞、伤害、移动组件或角色动画。</summary>
    public sealed class ACombatFeedbackActor : AActor
    {
        [SerializeField]
        private MeshFilter dotsFilter;
        [SerializeField]
        private MeshRenderer dotsRenderer;
        [SerializeField]
        private SortingGroup sortingGroup;
        [SerializeField]
        private SpriteRenderer[] ghostSprites;
        private const int MaxDots = 10;
        private const int VerticesPerDot = 9;
        private Mesh _mesh;
        private readonly Vector3[] _vertices = new Vector3[MaxDots * VerticesPerDot];
        private readonly Color[] _colors = new Color[MaxDots * VerticesPerDot];
        private CombatFeedbackSystem _owner;
        private CombatFeedbackSnapshot _snapshot;
        private bool _death;
        private float _duration;
        private int _ammunition;
        private readonly System.Collections.Generic.List<Vector3> _lightningPoints = new System.Collections.Generic.List<Vector3>();
        private ElectricArcGeometry _electricGeometry;
        private ElectricArcStyle _electricStyle;
        private Mesh _electricMesh;
        private int _electricSeed;
        private float _blastRadius;

        public double BeganAt
        {
            get;
            private set;
        }

        public bool Settlement
        {
            get;
            private set;
        }

        private void Cache()
        {
            if (_mesh != null)
            {
                return;
            }

            _mesh = new Mesh
            {
                name = "Pooled Combat Feedback"
            };
            _mesh.MarkDynamic();
            var triangles = new int[MaxDots * 8 * 3];
            for (int dot = 0; dot < MaxDots; dot++)
            {
                for (int side = 0; side < 8; side++)
                {
                    int index = (dot * 8 + side) * 3;

                    int start = dot * VerticesPerDot;
                    triangles[index] = start;
                    triangles[index + 1] = start + side + 1;
                    triangles[index + 2] = start + (side + 1) % 8 + 1;
                }
            }

            _mesh.vertices = _vertices;
            _mesh.colors = _colors;
            _mesh.uv = new Vector2[_vertices.Length];
            _mesh.triangles = triangles;
            dotsFilter.sharedMesh = _mesh;
        }

        public void Initialize(CombatFeedbackSystem owner, CombatFeedbackSnapshot snapshot, bool death, bool settlement, double now)
        {
            _ammunition = 0;
            dotsFilter.sharedMesh = _mesh;
            _owner = owner;
            _snapshot = snapshot;
            _death = death;
            Settlement = settlement;
            BeganAt = now;
            _duration = settlement ? 0.65f : death ? 0.38f : 0.18f;
            transform.SetPositionAndRotation(snapshot.Position, Quaternion.identity);
            transform.localScale = Vector3.one;
            sortingGroup.sortingLayerID = snapshot.Layer;
            sortingGroup.sortingOrder = snapshot.Order + 2;
            dotsRenderer.enabled = true;
            dotsRenderer.sortingOrder = 20;
            for (int i = 0; i < ghostSprites.Length; i++)
            {
                var renderer = ghostSprites[i];
                bool show = settlement && snapshot.Sprites != null && i < snapshot.Sprites.Length;
                renderer.enabled = show;
                if (!show)
                {
                    continue;
                }

                var sprite = snapshot.Sprites[i];
                renderer.sprite = sprite.Sprite;
                renderer.flipX = sprite.FlipX;
                renderer.flipY = sprite.FlipY;
                renderer.transform.SetPositionAndRotation(sprite.Position, sprite.Rotation);
                renderer.transform.localScale = sprite.Scale;
                renderer.sortingOrder = sprite.Order;
            }
            Sample(0);
        }

        public void InitializeAmmunition(CombatFeedbackSystem owner, CombatFeedbackSnapshot snapshot, Vector3 end, float radius, bool lightning, double now)
        {
            if (lightning)
            {
                InitializeLightning(owner, snapshot, new[]
                {
                    new GamePlayArchitecture.Combat.LightningNode(snapshot.Identity, snapshot.Position),
                    new GamePlayArchitecture.Combat.LightningNode(snapshot.Identity, end)
                }, owner.ElectricStyle, now);
                return;
            }
            Initialize(owner, snapshot, false, false, now);
            _ammunition = 2;
            _blastRadius = radius;
            _duration = 0.32f;
            Sample(0);
        }

        public void InitializeLightning(CombatFeedbackSystem owner, CombatFeedbackSnapshot snapshot,
            System.Collections.Generic.IReadOnlyList<GamePlayArchitecture.Combat.LightningNode> path, ElectricArcStyle style, double now)
        {
            Initialize(owner, snapshot, false, false, now);
            if (_electricMesh == null)
            {
                _electricMesh = new Mesh
                {
                    name = "Pooled Lightning Chain",
                    indexFormat = IndexFormat.UInt32
                };
                _electricMesh.MarkDynamic();
                _electricGeometry = new ElectricArcGeometry();
            }
            _ammunition = 1;
            _electricStyle = style;
            _electricSeed = unchecked((int)snapshot.Identity.Birth * 397 ^ (int)((now % 10000) * 1000));
            _duration = Mathf.Max(0.01f, style.chainSeconds);
            _lightningPoints.Clear();
            foreach (var node in path)
            {
                _lightningPoints.Add(node.Position - snapshot.Position);
            }

            dotsFilter.sharedMesh = _electricMesh;
            sortingGroup.sortingOrder = 30000; // 跨多个敌人的短促连线位于角色前方，避免按起点深度遮掉后续链段。
            Sample(0);
        }

        /// <summary>由表现服务按所属时钟采样；不依赖 Actor 的比赛 Tick，不向战斗域登记计时任务。</summary>
        public void Sample(float age)
        {
            if (IsRetiring)
            {
                return;
            }

            if (age >= _duration)
            {
                Despawn();
                return;
            }
            float progress = Mathf.Clamp01(age / _duration);

            float fade = 1 - progress;
            if (_ammunition != 0)
            {
                SampleAmmunition(progress, fade);
                return;
            }
            int count = _death ? MaxDots : 6;
            float seed = (uint)_snapshot.Identity.Birth % 997 * 0.031f;
            for (int dot = 0; dot < MaxDots; dot++)
            {
                float angle = dot * 2.399963f + seed;
                Vector2 axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                float travel = (_death ? 0.38f : 0.22f) * Mathf.Sqrt(progress) * (0.6f + dot % 3 * 0.18f);
                Vector2 center = axis * travel * _snapshot.Scale;
                if (_death)
                {
                    center.y += (0.10f * Mathf.Sin(progress * Mathf.PI) - 0.06f * progress) * _snapshot.Scale;
                }

                float radius = (_death ? 0.07f : 0.028f) * (0.75f + dot % 3 * 0.18f) * _snapshot.Scale * (0.7f + 0.3f * fade);
                Color color = _death ? new Color(0.68f, 0.65f, 0.56f, 0.8f * fade) : new Color(1, 0.97f, 0.81f, fade);
                if (dot >= count)
                {
                    color.a = 0;
                }

                int start = dot * VerticesPerDot;
                _vertices[start] = center;
                _colors[start] = color;
                for (int side = 0; side < 8; side++)
                {
                    float rim = side * Mathf.PI / 4;
                    _vertices[start + side + 1] = center + new Vector2(Mathf.Cos(rim), Mathf.Sin(rim)) * radius;
                    _colors[start + side + 1] = new Color(color.r, color.g, color.b, 0);
                }
            }
            _mesh.vertices = _vertices;
            _mesh.colors = _colors;
            _mesh.RecalculateBounds();
            for (int i = 0; i < ghostSprites.Length; i++)
            {
                if (!ghostSprites[i].enabled)
                {
                    continue;
                }

                Color original = _snapshot.Sprites[i].Color;
                ghostSprites[i].color = new Color(original.r * 0.5f, original.g * 0.5f, original.b * 0.5f, original.a * fade);
            }
        }

        private void Hide()
        {
            if (dotsRenderer != null)
            {
                dotsRenderer.enabled = false;
            }

            if (ghostSprites != null)
            {
                foreach (var sprite in ghostSprites)
                {
                    if (sprite != null)
                    {
                        sprite.enabled = false;
                        sprite.sprite = null;
                        sprite.color = Color.white;
                    }
                }
            }
        }

        private void SampleAmmunition(float progress, float fade)
        {
            if (_ammunition == 1)
            {
                SampleLightning(progress, fade);
                return;
            }
            for (int dot = 0; dot < MaxDots; dot++)
            {
                int start = dot * VerticesPerDot;
                float angle = dot * Mathf.PI * 2 / MaxDots;
                Vector2 center = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * _blastRadius * Mathf.Sqrt(progress) * 0.75f;
                _vertices[start] = center;
                _colors[start] = new Color(1, Mathf.Lerp(0.85f, 0.25f, progress), 0.08f, fade);
                for (int side = 0; side < 8; side++)
                {
                    float rim = side * Mathf.PI / 4;
                    _vertices[start + side + 1] = center + new Vector2(Mathf.Cos(rim), Mathf.Sin(rim)) * _blastRadius * (0.3f - progress * 0.15f);
                    _colors[start + side + 1] = new Color(0.8f, 0.14f, 0.03f, 0);
                }
            }
            _mesh.vertices = _vertices;
            _mesh.colors = _colors;
            _mesh.RecalculateBounds();
        }

        private void SampleLightning(float progress, float fade)
        {
            _electricGeometry.Clear();
            double time = BeganAt + progress * _duration;
            float pulse = 0.72f + 0.28f * Mathf.Abs(Mathf.Cos(progress * Mathf.PI * 3));
            float strength = fade * pulse;
            // 敌人很多时减少每段细分与分叉，仍保留完整连接关系；不删减本轮受击目标。
            int segments = System.Math.Max(2, System.Math.Min(48, 1536 / System.Math.Max(1, _lightningPoints.Count - 1)));
            for (int i = 1; i < _lightningPoints.Count; i++)
            {
                _electricGeometry.Bolt(_lightningPoints[i - 1], _lightningPoints[i], time, unchecked(_electricSeed + i * 913), _electricStyle,
                    _electricStyle.chainWidth, _electricStyle.chainJitter, strength, segments, _lightningPoints.Count <= 64 ? _electricStyle.branches : 0);
            }

            if (_lightningPoints.Count <= 64)
            {
                for (int i = 0; i < _lightningPoints.Count; i++)
                {
                    _electricGeometry.Spark(_lightningPoints[i], time, unchecked(_electricSeed + i * 397), _electricStyle.chainWidth, strength, _electricStyle);
                }
            }

            _electricGeometry.Apply(_electricMesh);
        }

        private void ResetLightning()
        {
            _lightningPoints.Clear();
            _electricStyle = null;
            _electricSeed = 0;
            _electricGeometry?.Clear();
            if (_electricMesh != null)
            {
                _electricMesh.Clear(false);
            }

            if (dotsFilter != null)
            {
                dotsFilter.sharedMesh = _mesh;
            }
        }

        protected override void OnPoolAcquire()
        {
            base.OnPoolAcquire();
            Cache();
            EnabledTickPhases = TickPhases.None;
            _owner = null;
            _snapshot = default;
            BeganAt = 0;
            Settlement = _death = false;
            _ammunition = 0;
            _blastRadius = 0;
            ResetLightning();
            Hide();
        }

        protected override void OnRetire()
        {
            Hide();
            _owner?.Forget(this);
            _owner = null;
            base.OnRetire();
        }

        protected override void OnPoolRelease()
        {
            Hide();
            ResetLightning();
            _ammunition = 0;
            _snapshot = default;
            BeganAt = 0;
            Settlement = false;
            base.OnPoolRelease();
        }

        protected override void OnDestroy()
        {
            if (_mesh != null)
            {
                Destroy(_mesh);
            }

            if (_electricMesh != null)
            {
                Destroy(_electricMesh);
            }

            base.OnDestroy();
        }
    }
}
