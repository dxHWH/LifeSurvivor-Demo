using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using LifeSurvivor;
using UnityEngine;

// 使用实际几何构建器检查复用、暂停取样和体型适配；不声称验证 Unity 渲染或数值平衡。
internal static class BurningVisualChecks
{
    private static int _passed;

    private static void Need(bool value, string message)
    {
        if (!value)
        {
            throw new Exception(message);
        }
    }

    private static void Check(string name, Action run)
    {
        run();
        _passed++;
        Console.WriteLine("PASS " + name);
    }

    private static bool Same(Vector3 a, Vector3 b) => Math.Abs(a.x - b.x) < 1e-6 && Math.Abs(a.y - b.y) < 1e-6 && Math.Abs(a.z - b.z) < 1e-6;

    private static void Valid(BurningFlameLayer layer)
    {
        Need(layer.Vertices.Count > 0 && layer.Vertices.Count == layer.Colors.Count, "缺少顶点或颜色");
        Need(layer.Triangles.Count % 3 == 0 && layer.Triangles.All(i => i >= 0 && i < layer.Vertices.Count), "无效三角形索引");
        Need(layer.Vertices.All(v => !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsInfinity(v.x) && !float.IsInfinity(v.y)), "非法顶点");
        Need(layer.Colors.All(c => !float.IsNaN(c.a) && c.a >= 0 && c.a <= 1), "非法透明度");
    }

    public static int Main(string[] args)
    {
        try
        {
            var style = new BurningFlameStyle();
            var center = new Vector3(0, .3f, 0);
            var size = new Vector2(.25f, .4f);
            Check("前后层有效且清理后没有残留的网格数据", () =>
{
    var geometry = new BurningFlameGeometry();
    geometry.Build(center, size, .4, 23, style);
    Valid(geometry.Back);
    Valid(geometry.Front);
    geometry.Clear();
    Need(geometry.Back.Vertices.Count == 0 && geometry.Front.Vertices.Count == 0 && geometry.Back.Triangles.Count == 0 && geometry.Front.Triangles.Count == 0, "池复用残留");
    geometry.Build(center, size, .4, 53, style);
    Valid(geometry.Back);
    Valid(geometry.Front);
});
            Check("暂停保持同一外观，时间推进才流动，重复取样不累积", () =>
{
    var geometry = new BurningFlameGeometry();
    geometry.Build(center, size, 1.25, 81, style);
    var saved = geometry.Front.Vertices.ToArray();
    var tint = BurningFlameGeometry.BodyTint(1.25, 81, style);
    geometry.Build(center, size, 1.25, 81, style);
    Need(saved.Length == geometry.Front.Vertices.Count && saved.Where((p, i) => !Same(p, geometry.Front.Vertices[i])).Count() == 0, "相同时间形状变化");
    var again = BurningFlameGeometry.BodyTint(1.25, 81, style);
    Need(tint.r == again.r && tint.g == again.g && tint.b == again.b, "暂停仍闪烁");
    geometry.Build(center, size, 1.55, 81, style);
    Need(saved.Where((p, i) => !Same(p, geometry.Front.Vertices[i])).Any(), "火焰不流动");
});
            Check("按角色体型缩放，出生种子隔离外观并保留显示位置", () =>
{
    var geometry = new BurningFlameGeometry();
    geometry.Build(Vector3.zero, size, .7, 9, style);
    var small = geometry.Back.Vertices.ToArray();
    var offset = new Vector3(2, -3, 0);
    geometry.Build(offset, new Vector2(size.x * 2, size.y * 2), .7, 9, style);
    Need(small.Length == geometry.Back.Vertices.Count && small.Where((p, i) => !Same(p * 2 + offset, geometry.Back.Vertices[i])).Count() == 0, "体型或位置适配错误");
    geometry.Build(Vector3.zero, size, .7, 10, style);
    Need(small.Where((p, i) => !Same(p, geometry.Back.Vertices[i])).Any(), "所有敌人同步燃烧");
});
            Check("失效边界不保留旧火焰，烟与火星可独立关闭", () =>
{
    var geometry = new BurningFlameGeometry();
    geometry.Build(center, size, .2, 5, style);
    geometry.Build(center, size, double.NaN, 5, style);
    Need(geometry.Front.Vertices.Count == 0 && geometry.Back.Vertices.Count == 0, "失效时间留下旧网格");
    var clean = new BurningFlameStyle
    {
        embers = 0,
        smokePuffs = 0
    };
    geometry.Build(center, size, .2, 5, clean);
    Valid(geometry.Back);
    Need(geometry.Front.Vertices.Count == 0, "关闭火星后身前仍有遮挡火焰");
    geometry.Build(center, Vector2.zero, .2, 5, style);
    Need(geometry.Front.Vertices.Count == 0 && geometry.Back.Vertices.Count == 0, "无效体型仍生成火焰");
});
            string folder = args.Length > 0 ? args[0] : "Builds/Burning-Visual";
            Directory.CreateDirectory(folder);
            var frames = new List<object>();
            for (int frame = 0; frame < 18; frame++)
            {
                double time = frame / 15.0;
                var geometry = new BurningFlameGeometry();
                geometry.Build(center, size, time, 23, style);
                var arc = new ElectricArcGeometry();
                arc.Corona(center, new Vector2(size.x * .9f, size.y * .92f), time, 23, 1, new ElectricArcStyle());
                var tint = BurningFlameGeometry.BodyTint(time, 23, style);
                frames.Add(new
                {
                    time,
                    tint = new[]
                    {
                        tint.r,
                        tint.g,
                        tint.b
                    },
                    back = Export(geometry.Back),
                    front = Export(geometry.Front),
                    arc = new
                    {
                        vertices = arc.Vertices.Select(p => new[]
                        {
                            p.x,
                            p.y,
                            p.z
                        }),
                        colors = arc.Colors.Select(c => new[]
                        {
                            c.r,
                            c.g,
                            c.b,
                            c.a
                        }),
                        triangles = arc.Triangles
                    }
                });
            }
            File.WriteAllText(Path.Combine(folder, "PreviewFrames.json"), JsonSerializer.Serialize(new
            {
                note = "实际燃烧与电弧几何的离线预览，不是 Unity Play",
                center = new[]
                {
                    center.x,
                    center.y
                },
                frames
            }));
            Console.WriteLine("PASS TOTAL " + _passed);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static object Export(BurningFlameLayer layer) => new
    {
        vertices = layer.Vertices.Select(p => new[]
        {
            p.x,
            p.y,
            p.z
        }),
        colors = layer.Colors.Select(c => new[]
        {
            c.r,
            c.g,
            c.b,
            c.a
        }),
        triangles = layer.Triangles
    };
}
