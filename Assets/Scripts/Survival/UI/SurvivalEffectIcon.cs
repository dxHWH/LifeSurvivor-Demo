using UnityEngine;
using UnityEngine.UI;

namespace LifeSurvivor
{
    /// <summary>缩放清晰的简笔图标；配置指定 Sprite 时由同格的 Image 代替，不依赖运行时贴图生成。</summary>
    public sealed class SurvivalEffectIcon : MaskableGraphic
    {
        [SerializeField]
        private SurvivalEffectSymbol symbol;

        public void SetSymbol(SurvivalEffectSymbol value)
        {
            if (symbol != value)
            {
                symbol = value;
                SetVerticesDirty();
            }
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            switch (symbol)
            {
                case SurvivalEffectSymbol.Damage:
                    Line(mesh, .2f, .15f, .8f, .85f);
                    Line(mesh, .8f, .85f, .48f, .72f);
                    Line(mesh, .8f, .85f, .7f, .5f);
                    Line(mesh, .12f, .4f, .4f, .12f);
                    break;
                case SurvivalEffectSymbol.Speed:
                    Line(mesh, .65f, .95f, .27f, .5f);
                    Line(mesh, .27f, .5f, .7f, .5f);
                    Line(mesh, .7f, .5f, .35f, .05f);
                    break;
                case SurvivalEffectSymbol.Multishot:
                    Arrow(mesh, .5f, .08f, .5f, .9f);
                    Arrow(mesh, .25f, .15f, .08f, .72f);
                    Arrow(mesh, .75f, .15f, .92f, .72f);
                    break;
                case SurvivalEffectSymbol.Pierce:
                    Arrow(mesh, .08f, .5f, .94f, .5f);
                    Line(mesh, .38f, .1f, .38f, .9f);
                    Line(mesh, .65f, .1f, .65f, .9f);
                    break;
                case SurvivalEffectSymbol.Health:
                    Line(mesh, .5f, .1f, .5f, .9f, .2f);
                    Line(mesh, .1f, .5f, .9f, .5f, .2f);
                    break;
                case SurvivalEffectSymbol.Pickup:
                    Line(mesh, .2f, .85f, .2f, .3f, .14f);
                    Line(mesh, .2f, .3f, .5f, .12f, .14f);
                    Line(mesh, .5f, .12f, .8f, .3f, .14f);
                    Line(mesh, .8f, .3f, .8f, .85f, .14f);
                    break;
                case SurvivalEffectSymbol.Shield:
                    Line(mesh, .12f, .85f, .88f, .85f);
                    Line(mesh, .12f, .85f, .2f, .35f);
                    Line(mesh, .88f, .85f, .8f, .35f);
                    Line(mesh, .2f, .35f, .5f, .08f);
                    Line(mesh, .8f, .35f, .5f, .08f);
                    break;
                case SurvivalEffectSymbol.Poison:
                    Line(mesh, .5f, .95f, .2f, .45f);
                    Line(mesh, .2f, .45f, .22f, .2f);
                    Line(mesh, .22f, .2f, .5f, .08f);
                    Line(mesh, .5f, .08f, .78f, .2f);
                    Line(mesh, .78f, .2f, .8f, .45f);
                    Line(mesh, .8f, .45f, .5f, .95f);
                    break;
                case SurvivalEffectSymbol.Slow:
                    Arrow(mesh, .5f, .9f, .5f, .18f);
                    Line(mesh, .15f, .08f, .85f, .08f);
                    break;
                case SurvivalEffectSymbol.Stun:
                    for (int i = 0; i < 5; i++)
                    {
                        float a = (90 + i * 144) * Mathf.Deg2Rad;

                        float b = (90 + (i + 1) * 144) * Mathf.Deg2Rad;
                        Line(mesh, .5f + Mathf.Cos(a) * .45f, .5f + Mathf.Sin(a) * .45f, .5f + Mathf.Cos(b) * .45f, .5f + Mathf.Sin(b) * .45f, .07f);
                    }
                    break;
                case SurvivalEffectSymbol.Dodge:
                    Line(mesh, .1f, .15f, .42f, .5f);
                    Line(mesh, .42f, .5f, .1f, .85f);
                    Line(mesh, .48f, .15f, .8f, .5f);
                    Line(mesh, .8f, .5f, .48f, .85f);
                    break;
                case SurvivalEffectSymbol.Grenade:
                    Line(mesh, .34f, .75f, .68f, .75f);
                    Line(mesh, .68f, .75f, .84f, .52f);
                    Line(mesh, .84f, .52f, .76f, .16f);
                    Line(mesh, .76f, .16f, .5f, .06f);
                    Line(mesh, .5f, .06f, .24f, .16f);
                    Line(mesh, .24f, .16f, .16f, .52f);
                    Line(mesh, .16f, .52f, .34f, .75f);
                    Line(mesh, .4f, .75f, .4f, .92f);
                    Line(mesh, .4f, .92f, .7f, .92f);
                    Line(mesh, .7f, .92f, .88f, .62f);
                    Line(mesh, .3f, .39f, .7f, .39f, .07f);
                    Line(mesh, .5f, .19f, .5f, .65f, .07f);
                    break;
                default:
                    Line(mesh, .5f, .95f, .08f, .5f);
                    Line(mesh, .08f, .5f, .5f, .05f);
                    Line(mesh, .5f, .05f, .92f, .5f);
                    Line(mesh, .92f, .5f, .5f, .95f);
                    break;
            }
        }

        private void Arrow(VertexHelper mesh, float x, float y, float endX, float endY)
        {
            Line(mesh, x, y, endX, endY);
            var direction = new Vector2(endX - x, endY - y).normalized;
            var side = new Vector2(-direction.y, direction.x) * .16f;
            var back = new Vector2(endX, endY) - direction * .22f;
            Line(mesh, endX, endY, back.x + side.x, back.y + side.y);
            Line(mesh, endX, endY, back.x - side.x, back.y - side.y);
        }

        private void Line(VertexHelper mesh, float x, float y, float endX, float endY, float thickness = .1f)
        {
            Rect rect = rectTransform.rect;
            var start = new Vector2(rect.x + x * rect.width, rect.y + y * rect.height);
            var end = new Vector2(rect.x + endX * rect.width, rect.y + endY * rect.height);
            var delta = end - start;
            var side = new Vector2(-delta.y, delta.x).normalized * Mathf.Min(rect.width, rect.height) * thickness * .5f;
            int index = mesh.currentVertCount;
            mesh.AddVert(start - side, color, Vector2.zero);
            mesh.AddVert(start + side, color, Vector2.zero);
            mesh.AddVert(end + side, color, Vector2.zero);
            mesh.AddVert(end - side, color, Vector2.zero);
            mesh.AddTriangle(index, index + 1, index + 2);
            mesh.AddTriangle(index, index + 2, index + 3);
        }
    }
}
