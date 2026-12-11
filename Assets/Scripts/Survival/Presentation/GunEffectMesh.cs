using System.Collections.Generic;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>少量固定三角形绘制枪口闪光与地面阴影；只创建一次网格，不新增贴图或逐枪生成物体。</summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class GunEffectMesh : MonoBehaviour
    {
        public enum Shape
        {
            Shadow,
            Muzzle
        }

        [SerializeField]
        private Shape shape;
        private Mesh _mesh;

        private void Awake()
        {
            var vertices = new List<Vector3>();
            var colors = new List<Color>();
            var indices = new List<int>();
            if (shape == Shape.Shadow)
            {
                var rim = new Vector2[32];
                for (int i = 0; i < rim.Length; i++)
                {
                    float angle = i * Mathf.PI * 2 / rim.Length;
                    rim[i] = new Vector2(Mathf.Cos(angle) * 0.25f, Mathf.Sin(angle) * 0.047f);
                }
                AddFan(vertices, colors, indices, Vector2.zero, rim, new Color32(62, 72, 80, 47));
            }
            else
            {
                AddFan(vertices, colors, indices, new Vector2(0.06f, 0), new[]
                {
                    Vector2.zero,
                    new Vector2(0.05f, -0.035f),
                    new Vector2(0.045f, -0.075f),
                    new Vector2(0.12f, -0.03f),
                    new Vector2(0.19f, 0),
                    new Vector2(0.115f, 0.03f),
                    new Vector2(0.09f, 0.075f),
                    new Vector2(0.045f, 0.03f)
                }, new Color32(239, 158, 67, 255));
                AddFan(vertices, colors, indices, new Vector2(0.06f, 0), new[]
                {
                    new Vector2(0.008f, 0),
                    new Vector2(0.06f, -0.025f),
                    new Vector2(0.14f, 0),
                    new Vector2(0.06f, 0.03f)
                }, new Color32(255, 240, 174, 255));
            }
            _mesh = new Mesh
            {
                name = "Shooter " + shape
            };
            _mesh.SetVertices(vertices);
            _mesh.SetColors(colors);
            _mesh.SetTriangles(indices, 0);
            _mesh.uv = new Vector2[vertices.Count];
            _mesh.RecalculateBounds();
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }

        private static void AddFan(List<Vector3> vertices, List<Color> colors, List<int> indices,
            Vector2 center, Vector2[] rim, Color color)
        {
            int start = vertices.Count;
            vertices.Add(center);
            colors.Add(color);
            foreach (var point in rim)
            {
                vertices.Add(point);
                colors.Add(color);
            }
            for (int i = 0; i < rim.Length; i++)
            {
                indices.Add(start);
                indices.Add(start + 1 + i);
                indices.Add(start + 1 + (i + 1) % rim.Length);
            }
        }

        private void OnDestroy()
        {
            if (_mesh != null)
            {
                Destroy(_mesh);
            }
        }
    }
}
