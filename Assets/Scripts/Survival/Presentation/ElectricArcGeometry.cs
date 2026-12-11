using System;
using System.Collections.Generic;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>电弧外观集中配置于原 CombatFeedbackSystem；仅影响表现，不参与伤害、次数或 Buff 时长。</summary>
    [Serializable]
    public sealed class ElectricArcStyle
    {
        [Min(0.01f)]
        public float chainSeconds = 0.24f;
        [Min(0.001f)]
        public float chainWidth = 0.018f;
        [Min(0.001f)]
        public float attachedWidth = 0.009f;
        [Min(0)]
        public float chainJitter = 0.13f;
        [Min(0)]
        public float attachedJitter = 0.025f;
        [Min(1)]
        public float flickerRate = 24;
        [Range(1, 4)]
        public int attachedArcs = 3;
        [Range(0, 3)]
        public int branches = 2;
        public Color core = new Color(0.88f, 0.99f, 1, 1);
        public Color halo = new Color(0.12f, 0.64f, 1, 0.48f);
    }

    /// <summary>
    /// 非像素电弧几何：连续细亮芯、横向渐隐柔光与短分叉。只按传入时间生成顶点，
    /// 不使用战斗随机数、自己的计时器或 Update；数据缓冲随原表现对象复用。
    /// </summary>
    public sealed class ElectricArcGeometry
    {
        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Color> _colors = new List<Color>();
        private readonly List<int> _triangles = new List<int>();
        private readonly Vector3[] _path = new Vector3[65];
        private static readonly float[] Widths =
        {
            -4,
            -1.9f,
            -0.6f,
            0,
            0.6f,
            1.9f,
            4
        };

        public IReadOnlyList<Vector3> Vertices => _vertices;

        public IReadOnlyList<Color> Colors => _colors;

        public IReadOnlyList<int> Triangles => _triangles;

        public void Clear()
        {
            _vertices.Clear();
            _colors.Clear();
            _triangles.Clear();
        }

        public void Apply(Mesh mesh)
        {
            mesh.Clear(false);
            mesh.SetVertices(_vertices);
            mesh.SetColors(_colors);
            mesh.SetTriangles(_triangles, 0, true);
        }

        private static float Clamp(float value, float min, float max) => Math.Max(min, Math.Min(max, value));

        private static float Noise(int seed, int step, int index)
        {
            unchecked
            {
                uint value = (uint)seed ^ (uint)step * 0x9e3779b9u ^ (uint)(index + 1) * 0x85ebca6bu;
                value ^= value >> 16;
                value *= 0x7feb352du;
                value ^= value >> 15;
                value *= 0x846ca68bu;
                value ^= value >> 16;
                return (value & 0xffff) / 32767.5f - 1;
            }
        }

        private static Vector3 Unit(Vector3 value)
        {
            double length = Math.Sqrt((double)value.x * value.x + (double)value.y * value.y);
            return length > 0.00001 ? new Vector3((float)(value.x / length), (float)(value.y / length), 0) : Vector3.up;
        }

        private void Ribbon(int count, float width, float strength, ElectricArcStyle style)
        {
            int first = _vertices.Count;
            for (int i = 0; i < count; i++)
            {
                Vector3 axis = Unit(_path[Math.Min(count - 1, i + 1)] - _path[Math.Max(0, i - 1)]);
                var normal = new Vector3(-axis.y, axis.x, 0);
                // 收束尖端，内段保持连续亮芯；柔光通过顶点 Alpha 横向渐隐，无需 Bloom 或 URP。
                float tip = i == 0 || i == count - 1 ? 0.24f : 1;
                for (int band = 0; band < Widths.Length; band++)
                {
                    _vertices.Add(_path[i] + normal * (Widths[band] * width * tip));
                    Color color = band >= 2 && band <= 4 ? style.core : style.halo;
                    color.a *= strength * (band == 0 || band == 6 ? 0 : band == 3 ? 1 : band == 2 || band == 4 ? 0.92f : 0.72f);
                    _colors.Add(color);
                }
                if (i == 0)
                {
                    continue;
                }

                int row = first + (i - 1) * 7;
                for (int band = 0; band < 6; band++)
                {
                    int a = row + band;

                    int b = a + 7;
                    _triangles.Add(a);
                    _triangles.Add(b);
                    _triangles.Add(a + 1);
                    _triangles.Add(a + 1);
                    _triangles.Add(b);
                    _triangles.Add(b + 1);
                }
            }
        }

        public void Bolt(Vector3 start, Vector3 end, double time, int seed, ElectricArcStyle style,
            float width, float jitter, float strength, int maximumSegments = 48, int branches = 0)
        {
            var delta = end - start;
            float length = (float)Math.Sqrt((double)delta.x * delta.x + (double)delta.y * delta.y);
            if (length < 0.0001f)
            {
                return;
            }

            int segments = Math.Max(2, Math.Min(Math.Min(64, Math.Max(2, maximumSegments)), (int)Math.Ceiling(length * 12)));
            int step = (int)Math.Floor((time % 10000) * Clamp(style.flickerRate, 1, 60));
            var axis = Unit(delta);
            var normal = new Vector3(-axis.y, axis.x, 0);
            float amplitude = Math.Min(Math.Max(0, jitter), length * 0.16f);
            for (int i = 0; i <= segments; i++)
            {
                float fraction = i / (float)segments;
                float taper = (float)Math.Sin(fraction * Math.PI);
                float offset = (Noise(seed, step, i) * 0.72f + Noise(seed + 19, step / 2, i / 2) * 0.28f) * amplitude * taper;
                _path[i] = start + delta * fraction + normal * offset;
            }
            // 两端严格落在目标快照上，抖动只影响中间段。
            _path[0] = start;
            _path[segments] = end;
            Ribbon(segments + 1, Math.Max(0.0001f, width), Clamp(strength, 0, 1), style);
            Vector3 branch0 = _path[Math.Max(1, (int)(segments * 0.28f))];
            Vector3 branch1 = _path[Math.Max(1, (int)(segments * 0.52f))];
            Vector3 branch2 = _path[Math.Max(1, (int)(segments * 0.76f))];
            // 分叉另用短路径，不递归产生更多分支。
            for (int branch = 0; branch < Math.Min(3, branches); branch++)
            {
                Vector3 branchStart = branch == 0 ? branch0 : branch == 1 ? branch1 : branch2;
                float side = branch % 2 == 0 ? 1 : -1;
                Vector3 branchEnd = branchStart + axis * Math.Min(length * 0.16f, 0.28f) + normal * (side * Math.Min(length * 0.14f, 0.23f));
                Bolt(branchStart, branchEnd, time, seed + branch * 79 + 11, style, width * 0.48f, jitter * 0.35f, strength * 0.68f, 6);
            }
        }

        public void Corona(Vector3 center, Vector2 size, double time, int seed, int charges, ElectricArcStyle style)
        {
            int step = (int)Math.Floor((time % 10000) * Clamp(style.flickerRate, 1, 60));
            int arcs = Math.Max(1, Math.Min(4, style.attachedArcs));
            float rx = Math.Max(0.1f, Math.Abs(size.x));

            float ry = Math.Max(0.12f, Math.Abs(size.y));
            float intensity = 0.66f + Math.Min(4, Math.Max(1, charges)) * 0.06f;
            for (int arc = 0; arc < arcs; arc++)
            {
                double angle = arc * Math.PI * 2 / arcs + time % 1000 * 1.7 + Noise(seed, step / 8, arc) * 0.35;
                const int segments = 9;
                for (int i = 0; i <= segments; i++)
                {
                    double a = angle + (i / (double)segments - 0.5) * 1.3;
                    float jitter = Noise(seed + arc * 71, step, i) * Math.Max(0, style.attachedJitter);
                    _path[i] = center + new Vector3((float)Math.Cos(a) * (rx + jitter), (float)Math.Sin(a) * (ry + jitter), 0);
                }
                Ribbon(segments + 1, Math.Max(0.0001f, style.attachedWidth), intensity * (0.82f + Noise(seed, step, arc + 29) * 0.18f), style);
                Vector3 from = _path[4];
                Vector3 direction = Unit(from - center);
                Bolt(from, from + direction * Math.Min(rx, ry) * 0.45f, time, seed + arc * 97, style,
                    style.attachedWidth * 0.55f, style.attachedJitter, intensity * 0.7f, 4);
            }
        }

        public void Spark(Vector3 center, double time, int seed, float width, float strength, ElectricArcStyle style)
        {
            for (int ray = 0; ray < 3; ray++)
            {
                double angle = ray * Math.PI * 2 / 3 + Noise(seed, 0, ray) * 0.5;
                var end = center + new Vector3((float)Math.Cos(angle) * 0.14f, (float)Math.Sin(angle) * 0.14f, 0);
                Bolt(center, end, time, seed + ray * 31, style, width * 0.7f, 0.02f, strength, 4);
            }
        }
    }
}
