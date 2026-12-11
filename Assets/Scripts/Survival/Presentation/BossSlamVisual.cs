using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 砸地动作与地面圆环只读取同一次能力的进度，由 CharacterVisual 统一驱动。
    /// 圆的世界半径与实际伤害范围一致；一个池对象只创建一个网格，不逐次生成特效对象。
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class BossSlamVisual : MonoBehaviour
    {
        [SerializeField]
        private Sprite[] frames;
        private const int Segments = 64;
        private Mesh _mesh;
        private MeshRenderer _renderer;
        private readonly Vector3[] _vertices = new Vector3[Segments * 2 + 1];
        private readonly Color[] _colors = new Color[Segments * 2 + 1];

        public bool Ready => frames != null && frames.Length == 48 && System.Array.TrueForAll(frames, frame => frame != null);

        private void EnsureMesh()
        {
            if (_mesh != null)
            {
                return;
            }

            _renderer = GetComponent<MeshRenderer>();
            var indices = new int[Segments * 9];
            for (int i = 0; i < Segments; i++)
            {
                int inner = 1 + i * 2;

                int outer = inner + 1;

                int nextInner = 1 + ((i + 1) % Segments) * 2;
                int offset = i * 9;
                indices[offset] = 0;
                indices[offset + 1] = inner;
                indices[offset + 2] = nextInner;
                indices[offset + 3] = inner;
                indices[offset + 4] = outer;
                indices[offset + 5] = nextInner;
                indices[offset + 6] = outer;
                indices[offset + 7] = nextInner + 1;
                indices[offset + 8] = nextInner;
            }
            _mesh = new Mesh
            {
                name = "Boss Slam Ground"
            };
            _mesh.MarkDynamic();
            _mesh.vertices = _vertices;
            _mesh.colors = _colors;
            _mesh.triangles = indices;
            _mesh.uv = new Vector2[_vertices.Length];
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }

        public Sprite Show(BossSlam.Presentation state)
        {
            EnsureMesh();
            // 抵消 Boss 根比例，预警与范围判定始终使用相同的 XY 世界单位。
            transform.position = state.Origin;
            transform.rotation = Quaternion.identity;
            Vector3 scale = transform.parent.lossyScale;
            transform.localScale = new Vector3(1 / Mathf.Abs(scale.x), 1 / Mathf.Abs(scale.y), 1);
            float progress = Mathf.Clamp01((float)(state.Elapsed / state.Windup));
            float afterImpact = (float)(state.Elapsed - state.Windup);
            float radius = state.Released ? state.Radius * Mathf.Lerp(0.18f, 1, Mathf.Clamp01(afterImpact / 0.2f)) : state.Radius;
            float alpha = state.Released ? 0.85f * (1 - Mathf.Clamp01(afterImpact / 0.6f)) : 0.3f + 0.3f * progress;
            Color edge = state.Released ? new Color(0.92f, 0.72f, 0.39f, alpha) : new Color(0.95f, 0.3f, 0.08f, alpha);
            Color fill = edge;
            fill.a *= state.Released ? 0.05f : 0.18f;
            _vertices[0] = Vector3.zero;
            _colors[0] = fill;
            for (int i = 0; i < Segments; i++)
            {
                float angle = i * Mathf.PI * 2 / Segments;
                Vector3 direction = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                int inner = 1 + i * 2;
                _vertices[inner] = direction * radius * 0.965f;
                _vertices[inner + 1] = direction * radius;
                _colors[inner] = fill;
                _colors[inner + 1] = edge;
            }
            _mesh.vertices = _vertices;
            _mesh.colors = _colors;
            _mesh.RecalculateBounds();
            _renderer.enabled = alpha > 0;
            // 0～27 对应蓄力/下砸，28～47 对应冲击/收招；实际命中仅由能力前摇到期提交一次。
            int index = !state.Released ? Mathf.Min(27, (int)(progress * 28)) :
                28 + Mathf.Min(19, (int)(Mathf.Clamp01(afterImpact / (float)state.Recovery) * 20));
            return frames[index];
        }

        public void Hide()
        {
            if (_renderer == null)
            {
                _renderer = GetComponent<MeshRenderer>();
            }

            if (_renderer != null)
            {
                _renderer.enabled = false;
            }
        }

        private void OnDisable() => Hide();

        private void OnDestroy()
        {
            if (_mesh != null)
            {
                Destroy(_mesh);
            }
        }
    }
}
