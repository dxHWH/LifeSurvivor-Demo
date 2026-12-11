using UnityEngine;
using UnityEngine.UI;

namespace LifeSurvivor
{
    /// <summary>浅红屏边和死亡压暗的纯显示网格；在正式 Canvas 中位于菜单文字之后方，不接收点击。</summary>
    [DisallowMultipleComponent]
    public sealed class DamageScreenFeedback : MaskableGraphic
    {
        [SerializeField]
        private Color hurtTint = new Color(0.8f, 0.12f, 0.08f, 0.24f);
        [SerializeField]
        private Color deathTint = new Color(0, 0, 0, 0.24f);
        [SerializeField, Range(0.01f, 0.25f)]
        private float borderFraction = 0.06f;
        private float _hit;
        private float _death;

        public override Texture mainTexture => Texture2D.whiteTexture;

        protected override void Awake()
        {
            base.Awake();
            raycastTarget = false;
        }

        public void SetFeedback(float hit, float death)
        {
            hit = Mathf.Clamp01(hit);
            death = Mathf.Clamp01(death);
            if (Mathf.Approximately(hit, _hit) && Mathf.Approximately(death, _death))
            {
                return;
            }

            _hit = hit;
            _death = death;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect r = rectTransform.rect;
            Vector2 a = new Vector2(r.xMin, r.yMin);

            Vector2 b = new Vector2(r.xMax, r.yMin);
            Vector2 c = new Vector2(r.xMax, r.yMax);

            Vector2 d = new Vector2(r.xMin, r.yMax);
            Color dim = deathTint;
            dim.a *= _death;
            if (_death > 0)
            {
                Quad(mesh, a, b, c, d, dim, dim, dim, dim);
            }

            if (_hit <= 0)
            {
                return;
            }

            float width = Mathf.Min(r.width, r.height) * borderFraction;
            Vector2 ia = a + Vector2.one * width;

            Vector2 ib = b + new Vector2(-width, width);
            Vector2 ic = c - Vector2.one * width;

            Vector2 id = d + new Vector2(width, -width);
            Color edge = hurtTint;
            edge.a *= _hit;
            Color clear = edge;
            clear.a = 0;
            Quad(mesh, a, b, ib, ia, edge, edge, clear, clear);
            Quad(mesh, b, c, ic, ib, edge, edge, clear, clear);
            Quad(mesh, c, d, id, ic, edge, edge, clear, clear);
            Quad(mesh, d, a, ia, id, edge, edge, clear, clear);
        }

        private static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ca, Color cb, Color cc, Color cd)
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(a, ca, Vector2.zero);
            mesh.AddVert(b, cb, Vector2.zero);
            mesh.AddVert(c, cc, Vector2.zero);
            mesh.AddVert(d, cd, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }
    }
}
