using System;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 每个池角色复用各状态的显示网格。Buff 直接通知后重读状态，采样只做动画，不轮询或结算玩法。
    /// 染色使用独立材质属性，与受击闪白及角色换帧互不覆盖。
    /// </summary>
    internal sealed class AmmunitionStatusVisual : IDisposable
    {
        private static readonly int Tint = Shader.PropertyToID("_StatusTint");
        private readonly SpriteRenderer[] _sprites;
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        private readonly GameObject _root;
        private readonly Mesh _mesh;
        private readonly MeshRenderer _renderer;
        private readonly Material _material;
        private readonly Mesh _arcMesh;
        private readonly MeshRenderer _arcRenderer;
        private readonly ElectricArcGeometry _arcGeometry = new ElectricArcGeometry();
        private ElectricArcStyle _style = new ElectricArcStyle();
        private BurningFlameStyle _burningStyle = new BurningFlameStyle();
        private readonly BurningFlameGeometry _burnGeometry = new BurningFlameGeometry();
        private Mesh _burnFrontMesh;
        private Mesh _burnBackMesh;
        private MeshRenderer _burnFrontRenderer;
        private MeshRenderer _burnBackRenderer;
        private int _seed;
        private readonly Vector3[] _vertices = new Vector3[72];
        private readonly Color[] _colors = new Color[72];
        private BuffContainer _buffs;
        private bool _burn;
        private bool _arc;
        private bool _slow;
        private bool _frozen;
        private bool _stun;
        private int _charges;

        public AmmunitionStatusVisual(Transform parent, SpriteRenderer[] sprites)
        {
            _sprites = sprites;
            _root = new GameObject("Ammunition Status");
            _root.transform.SetParent(parent, false);
            _mesh = new Mesh
            {
                name = "Pooled Ammunition Status"
            };
            _mesh.MarkDynamic();
            _root.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = _root.AddComponent<MeshRenderer>();
            _renderer.sortingOrder = 25;
            _material = new Material(Shader.Find("Sprites/Default"));
            _renderer.sharedMaterial = _material;
            var arc = new GameObject("Attached Electric Arcs");
            arc.transform.SetParent(_root.transform, false);
            _arcMesh = new Mesh
            {
                name = "Pooled Attached Electric Arcs"
            };
            _arcMesh.MarkDynamic();
            arc.AddComponent<MeshFilter>().sharedMesh = _arcMesh;
            _arcRenderer = arc.AddComponent<MeshRenderer>();
            _arcRenderer.sharedMaterial = _material;
            _arcRenderer.sortingOrder = 26;
            _arcRenderer.enabled = false;
            var triangles = new int[8 * 8 * 3];
            for (int dot = 0; dot < 8; dot++)
            {
                for (int side = 0; side < 8; side++)
                {
                    int index = (dot * 8 + side) * 3;

                    int start = dot * 9;
                    triangles[index] = start;
                    triangles[index + 1] = start + side + 1;
                    triangles[index + 2] = start + (side + 1) % 8 + 1;
                }
            }

            _mesh.vertices = _vertices;
            _mesh.colors = _colors;
            _mesh.uv = new Vector2[72];
            _mesh.triangles = triangles;
            _renderer.enabled = false;
        }

        public void Bind(BuffContainer buffs, ElectricArcStyle style, BurningFlameStyle burningStyle, long birth)
        {
            Unbind();
            _style = style ?? new ElectricArcStyle();
            _burningStyle = burningStyle ?? new BurningFlameStyle();
            _seed = unchecked((int)(birth ^ (birth >> 32)));
            _buffs = buffs;
            _buffs.Changed += Changed;
            Refresh();
        }

        private void Changed(BuffChange change) => Refresh();

        private void Refresh()
        {
            _burn = _arc = _slow = _frozen = _stun = false;
            _charges = 0;
            if (_buffs != null)
            {
                foreach (var effect in _buffs.GetActiveEffects())
                {
                    switch (effect.Definition.Id)
                    {
                        case "buff.ammoBurn":
                            _burn = true;
                            break;
                        case "buff.ammoArc":
                            _arc = true;
                            _charges = effect.Charges;
                            break;
                        case "buff.ammoSlow":
                            _slow = true;
                            break;
                        case "buff.ammoFreeze":
                            _frozen = true;
                            break;
                        case "buff.ammoStun":
                            _stun = true;
                            break;
                    }
                }
            }

            Color tint = _frozen ? new Color(0.45f, 0.8f, 1) : _burn ? _burningStyle.bodyTint :
                            _slow ? new Color(0.7f, 0.88f, 1) : _stun ? new Color(0.75f, 0.95f, 1) : Color.white;
            WriteTint(tint);
            if (_renderer != null)
            {
                _renderer.enabled = _slow || _frozen;
            }
            // 电弧与火焰各自显示；元素共存时不再因冻结优先级而隐藏整份燃烧。
            if (_arcRenderer != null)
            {
                _arcRenderer.enabled = _arc;
            }

            if (_burn && _burnFrontRenderer == null && _root != null)
            {
                CreateBurningVisual();
            }

            if (_burnFrontRenderer != null)
            {
                _burnFrontRenderer.enabled = _burn;
            }

            if (_burnBackRenderer != null)
            {
                _burnBackRenderer.enabled = _burn;
            }

            if (!_burn)
            {
                ClearBurning();
            }
        }

        private void WriteTint(Color tint)
        {
            foreach (var sprite in _sprites)
            {
                if (sprite == null)
                {
                    continue;
                }

                sprite.GetPropertyBlock(_block);
                _block.SetColor(Tint, tint);
                sprite.SetPropertyBlock(_block);
            }
        }

        public void Sample(double now)
        {
            bool arc = _arcRenderer != null && _arcRenderer.enabled;
            bool burning = _burnFrontRenderer != null && _burnFrontRenderer.enabled;
            if (arc || burning)
            {
                var bounds = ReadVisualBounds(out int bodyOrder);
                if (arc)
                {
                    SampleArc(now, bounds);
                }

                if (burning)
                {
                    SampleBurning(now, bounds, bodyOrder);
                }
            }
            if (_renderer == null || !_renderer.enabled)
            {
                return;
            }

            float time = (float)(now % 1000);
            for (int dot = 0; dot < 8; dot++)
            {
                int start = dot * 9;
                Color color;
                Vector2 center;
                float width;

                float height;
                if (_frozen)
                {
                    float angle = dot * Mathf.PI / 4;
                    center = new Vector2(Mathf.Cos(angle) * 0.32f, Mathf.Sin(angle) * 0.35f + 0.23f);
                    width = 0.055f;
                    height = 0.14f;
                    color = new Color(0.55f, 0.9f, 1, 0.8f);
                }
                else
                {
                    float angle = dot * Mathf.PI / 4 + time * 0.6f;
                    center = new Vector2(Mathf.Cos(angle) * 0.32f, Mathf.Sin(angle) * 0.07f - 0.03f);
                    width = 0.07f;
                    height = 0.045f;
                    color = new Color(0.55f, 0.85f, 1, 0.5f);
                }
                _vertices[start] = center;
                _colors[start] = color;
                for (int side = 0; side < 8; side++)
                {
                    float angle = side * Mathf.PI / 4;
                    _vertices[start + side + 1] = center + new Vector2(Mathf.Cos(angle) * width, Mathf.Sin(angle) * height);
                    _colors[start + side + 1] = new Color(color.r, color.g, color.b, _frozen ? color.a * 0.5f : 0);
                }
            }
            _mesh.vertices = _vertices;
            _mesh.colors = _colors;
            _mesh.RecalculateBounds();
        }

        private Bounds ReadVisualBounds(out int bodyOrder)
        {
            // 读取的仅是正在绘制的角色边界，适配不同怪物体型与动作；不在这里查询 Buff 或改变玩法。
            Bounds bounds = new Bounds();
            bool found = false;
            bodyOrder = int.MaxValue;
            foreach (var sprite in _sprites)
            {
                if (sprite == null || !sprite.enabled || sprite.sprite == null || !sprite.gameObject.activeInHierarchy || sprite.forceRenderingOff)
                {
                    continue;
                }

                bodyOrder = Math.Min(bodyOrder, sprite.sortingOrder);
                var world = sprite.bounds;
                var min = _root.transform.InverseTransformPoint(world.min);
                var max = _root.transform.InverseTransformPoint(world.max);
                if (!found)
                {
                    bounds = new Bounds(min, Vector3.zero);
                    found = true;
                }
                bounds.Encapsulate(min);
                bounds.Encapsulate(max);
                bounds.Encapsulate(_root.transform.InverseTransformPoint(new Vector3(world.min.x, world.max.y, world.center.z)));
                bounds.Encapsulate(_root.transform.InverseTransformPoint(new Vector3(world.max.x, world.min.y, world.center.z)));
            }
            if (!found)
            {
                bounds = new Bounds(new Vector3(0, 0.25f, 0), new Vector3(0.6f, 0.7f, 0));
                bodyOrder = 0;
            }
            return bounds;
        }

        private void SampleArc(double now, Bounds bounds)
        {
            var center = bounds.center;
            var extent = new Vector2(bounds.extents.x * 0.9f, bounds.extents.y * 0.92f);
            center.z = 0;
            _arcGeometry.Clear();
            _arcGeometry.Corona(center, extent, now, _seed, _charges, _style);
            _arcGeometry.Apply(_arcMesh);
        }

        private void CreateBurningVisual()
        {
            // 首次真正燃烧时创建显示资源；后续重复命中和池复用只填充同一组缓冲。
            _burnBackRenderer = CreateBurningLayer("Attached Fire Back", -1, out _burnBackMesh);
            _burnFrontRenderer = CreateBurningLayer("Attached Fire Front", 24, out _burnFrontMesh);
        }

        private MeshRenderer CreateBurningLayer(string name, int order, out Mesh mesh)
        {
            var layer = new GameObject(name);
            layer.transform.SetParent(_root.transform, false);
            mesh = new Mesh
            {
                name = "Pooled " + name
            };
            mesh.MarkDynamic();
            layer.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = layer.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _material;
            renderer.sortingOrder = order;
            renderer.enabled = false;
            return renderer;
        }

        private void SampleBurning(double now, Bounds bounds, int bodyOrder)
        {
            var center = bounds.center;
            center.z = 0;
            _burnGeometry.Build(center, new Vector2(bounds.extents.x, bounds.extents.y), now, _seed, _burningStyle);
            _burnBackRenderer.sortingOrder = Math.Max(-32760, bodyOrder - 1);
            _burnGeometry.Back.Apply(_burnBackMesh);
            _burnGeometry.Front.Apply(_burnFrontMesh);
            // 只改变既有状态染色属性，保留受击闪白；冻结仍保持原冷色优先级。
            if (!_frozen)
            {
                WriteTint(BurningFlameGeometry.BodyTint(now, _seed, _burningStyle));
            }
        }

        private void ClearBurning()
        {
            _burnGeometry.Clear();
            if (_burnBackMesh != null)
            {
                _burnBackMesh.Clear(false);
            }

            if (_burnFrontMesh != null)
            {
                _burnFrontMesh.Clear(false);
            }
        }

        public void Unbind()
        {
            if (_buffs != null)
            {
                _buffs.Changed -= Changed;
            }

            _buffs = null;
            _seed = 0;
            Refresh();
            _arcGeometry.Clear();
            if (_arcMesh != null)
            {
                _arcMesh.Clear(false);
            }
        }

        public void Dispose()
        {
            Unbind();
            UnityEngine.Object.Destroy(_mesh);
            UnityEngine.Object.Destroy(_arcMesh);
            UnityEngine.Object.Destroy(_material);
            UnityEngine.Object.Destroy(_root);
            if (_burnBackMesh != null)
            {
                UnityEngine.Object.Destroy(_burnBackMesh);
            }

            if (_burnFrontMesh != null)
            {
                UnityEngine.Object.Destroy(_burnFrontMesh);
            }
        }
    }
}
