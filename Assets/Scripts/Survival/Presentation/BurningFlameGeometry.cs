using System;
using System.Collections.Generic;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>燃烧外观由原反馈组件集中维护；高度、宽度相对角色显示尺寸，不影响燃烧伤害与期限。</summary>
    [Serializable]
    public sealed class BurningFlameStyle
    {
        [Range(0, 6)]
        public int tongues = 3;
        [Range(0.1f, 1.5f)]
        public float heightScale = 0.22f;
        [Range(0.03f, 0.4f)]
        public float widthScale = 0.055f;
        [Range(0, 0.4f)]
        public float sway = 0.035f;
        [Range(0.1f, 4)]
        public float flowSpeed = 1;
        [Range(0, 16)]
        public int embers = 8;
        [Range(0, 6)]
        public int smokePuffs = 1;
        [Range(0, 0.2f)]
        public float bodyPulse = 0.025f;
        public Color core = new Color(1, 0.84f, 0.4f, 0.75f);
        public Color flame = new Color(1, 0.33f, 0.045f, 0.62f);
        public Color ember = new Color(1, 0.7f, 0.22f, 0.88f);
        public Color smoke = new Color(0.31f, 0.3f, 0.27f, 0.08f);
        public Color bodyTint = new Color(1, 0.78f, 0.65f, 1);
    }

    /// <summary>同一池角色反复填写并提交的纯显示数据，不持有角色、Buff 或任何计时句柄。</summary>
    public sealed class BurningFlameLayer
    {
        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Color> _colors = new List<Color>();
        private readonly List<int> _triangles = new List<int>();

        public IReadOnlyList<Vector3> Vertices => _vertices;

        public IReadOnlyList<Color> Colors => _colors;

        public IReadOnlyList<int> Triangles => _triangles;

        internal int Vertex(Vector3 position, Color color)
        {
            int index = _vertices.Count;
            _vertices.Add(position);
            _colors.Add(color);
            return index;
        }

        internal void Triangle(int a, int b, int c)
        {
            _triangles.Add(a);
            _triangles.Add(b);
            _triangles.Add(c);
        }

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
    }

    /// <summary>
    /// 燃烧以零散火星为主，只在身体背后保留小火苗；身前不绘制火舌，避免遮住角色。
    /// 只取本局时间和出生种子；不使用战斗随机数、粒子计时器、协程或独立 Update。
    /// </summary>
    public sealed class BurningFlameGeometry
    {
        public BurningFlameLayer Back
        {
            get;
        } = new BurningFlameLayer();

        public BurningFlameLayer Front
        {
            get;
        } = new BurningFlameLayer();

        private static readonly float[] Cross =
        {
            -1.55f,
            -1.05f,
            -0.67f,
            -0.3f,
            0,
            0.3f,
            0.67f,
            1.05f,
            1.55f
        };

        public void Clear()
        {
            Back.Clear();
            Front.Clear();
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static float Value(float value, float min, float max, float fallback)
            => Finite(value) ? Math.Max(min, Math.Min(max, value)) : fallback;

        private static double Fraction(double value) => value - Math.Floor(value);

        private static float Random(int seed, int index)
        {
            unchecked
            {
                uint value = (uint)seed ^ (uint)(index + 1) * 0x9e3779b9u;
                value ^= value >> 16;
                value *= 0x7feb352du;
                value ^= value >> 15;
                value *= 0x846ca68bu;
                value ^= value >> 16;
                return (value & 0xffff) / 65535f;
            }
        }

        private static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return new Color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, a.a + (b.a - a.a) * t);
        }

        private static Color Opacity(Color color, float alpha)
        {
            color.a *= alpha;
            return color;
        }

        public static Color BodyTint(double time, int seed, BurningFlameStyle style)
        {
            if (style == null)
            {
                return Color.white;
            }

            double t = Finite(time) ? time : 0;
            float pulse = (float)(0.5 + 0.5 * Math.Sin(t * 5.1 + Random(seed, 91) * Math.PI * 2));
            return Mix(style.bodyTint, Color.white, pulse * Value(style.bodyPulse, 0, 0.2f, 0.025f));
        }

        public void Build(Vector3 center, Vector2 extent, double time, int seed, BurningFlameStyle style)
        {
            Clear();
            if (style == null || !Finite(time) || !Finite(center.x) || !Finite(center.y) || !Finite(center.z) ||
                !Finite(extent.x) || !Finite(extent.y) || extent.x <= 0 || extent.y <= 0)
            {
                return;
            }

            float width = extent.x * 2;

            float height = extent.y * 2;
            float speed = Value(style.flowSpeed, 0.1f, 4, 1);
            double t = time * speed;
            int smoke = Math.Max(0, Math.Min(6, style.smokePuffs));
            // 烟先画到背层；出生与消散边缘均透明，不在循环边界突然跳出一团烟。
            for (int i = 0; i < smoke; i++)
            {
                float age = (float)Fraction(t * 0.29 + Random(seed, i + 201));
                float fade = (float)Math.Pow(Math.Sin(age * Math.PI), 1.6);
                float drift = (float)Math.Sin(age * 3.7 + Random(seed, i + 211) * 6) * width * 0.09f;
                var position = center + new Vector3((Random(seed, i + 221) - 0.5f) * width * 0.65f + drift,
                    height * (0.1f + age * 0.55f), 0);
                SoftPuff(Back, position, width * (0.04f + age * 0.07f), height * (0.03f + age * 0.045f),
                    Opacity(style.smoke, fade), seed + i * 31, t);
            }
            int count = Math.Max(0, Math.Min(6, style.tongues));
            for (int i = 0; i < count; i++)
            {
                // 小火苗贴在身体后方两侧，不再从腰部向上覆盖整个人形。
                float x = (i & 1) == 0 ? -0.86f : 0.86f;
                float y = -0.5f + (i / 2) * 0.36f + (Random(seed, i + 3) - 0.5f) * 0.12f;
                float phase = Random(seed, i + 51) * (float)Math.PI * 2;
                float breathe = 0.91f + 0.12f * (float)Math.Sin(t * 4.8 + phase) + 0.06f * (float)Math.Sin(t * 8.1 + phase * 1.7);
                float flameHeight = height * Value(style.heightScale, 0.1f, 1.5f, 0.22f) * (0.72f + Random(seed, i + 81) * 0.42f) * breathe;
                float flameWidth = width * Value(style.widthScale, 0.03f, 0.4f, 0.055f) * (0.8f + Random(seed, i + 101) * 0.35f);
                Tongue(Back, center + new Vector3(x * extent.x, y * extent.y, 0),
                    flameHeight, flameWidth, width * Value(style.sway, 0, 0.4f, 0.035f), t, phase, style);
            }
            int embers = Math.Max(0, Math.Min(16, style.embers));
            for (int i = 0; i < embers; i++)
            {
                float age = (float)Fraction(t * (0.51 + Random(seed, i + 301) * 0.18) + Random(seed, i + 311));
                float fade = (float)Math.Pow(Math.Sin(age * Math.PI), 0.75);
                var position = center + new Vector3((Random(seed, i + 321) - 0.5f) * width * 0.95f + (float)Math.Sin(age * 4.4 + i) * width * 0.07f,
                    height * (-0.3f + age * 0.95f), 0);
                SoftPuff(Front, position, width * (0.009f + Random(seed, i + 331) * 0.006f),
                    height * (0.009f + age * 0.005f), Opacity(style.ember, fade), seed + i * 67, t);
            }
        }

        private static void Tongue(BurningFlameLayer layer, Vector3 root, float height, float width, float sway,
            double time, float phase, BurningFlameStyle style)
        {
            const int rows = 12;

            const int columns = 9;
            int first = layer.Vertices.Count;
            for (int row = 0; row <= rows; row++)
            {
                float u = row / (float)rows;
                float wave = (float)(Math.Sin(u * 5.1 - time * 4.2 + phase) - Math.Sin(-time * 4.2 + phase));
                float curl = (float)Math.Sin(u * 8.7 - time * 2.8 + phase * 1.3) * u * u;
                var center = root + new Vector3(sway * (wave * u * 0.7f + curl * 0.4f), height * u, 0);
                float taper = (float)Math.Pow(1 - u, 0.9) * (0.48f + u * 1.6f);
                float ripple = 0.9f + 0.1f * (float)Math.Sin(u * 11 - time * 5.2 + phase);
                float opacity = Math.Min(1, u * 10) * (float)Math.Pow(1 - u, 0.2);
                for (int band = 0; band < columns; band++)
                {
                    float distance = Math.Abs(Cross[band]);
                    Color color = Mix(style.core, style.flame, Math.Min(1, u * 1.35f + distance * 0.6f));
                    float edge = band == 0 || band == columns - 1 ? 0 : band == 1 || band == columns - 2 ? 0.17f : band == 2 || band == columns - 3 ? 0.76f : 1;
                    layer.Vertex(center + new Vector3(Cross[band] * width * taper * ripple, 0, 0), Opacity(color, opacity * edge));
                }
                if (row == 0)
                {
                    continue;
                }

                int previous = first + (row - 1) * columns;
                for (int band = 0; band < columns - 1; band++)
                {
                    int a = previous + band;

                    int b = a + columns;
                    layer.Triangle(a, b, a + 1);
                    layer.Triangle(a + 1, b, b + 1);
                }
            }
        }

        private static void SoftPuff(BurningFlameLayer layer, Vector3 center, float rx, float ry, Color color, int seed, double time)
        {
            const int sides = 12;
            int first = layer.Vertex(center, color);
            for (int ring = 1; ring <= 2; ring++)
            {
                for (int side = 0; side < sides; side++)
                {
                    double angle = side * Math.PI * 2 / sides;
                    float ripple = 1 + (float)Math.Sin(angle * 3 + time * 1.5 + Random(seed, 0) * 6) * 0.12f;
                    float radius = ring == 1 ? 0.5f : 1;
                    layer.Vertex(center + new Vector3((float)Math.Cos(angle) * rx * radius * ripple,
                        (float)Math.Sin(angle) * ry * radius * ripple, 0), Opacity(color, ring == 1 ? 0.55f : 0));
                }
            }

            for (int side = 0; side < sides; side++)
            {
                int a = first + 1 + side;

                int b = first + 1 + (side + 1) % sides;
                layer.Triangle(first, a, b);
                layer.Triangle(a, a + sides, b);
                layer.Triangle(b, a + sides, b + sides);
            }
        }
    }
}
