using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GamePlayArchitecture.Combat;
using LifeSurvivor;
using UnityEngine;

// 检查真实战斗入口的表现票据与实际几何构建器；离线网格预览不等同 Unity Play 或数值平衡验收。
internal static class ElectricChainChecks
{
    private static int _passed;
    private static CombatCatalog _catalog;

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

    private static CombatWorld World() => new CombatWorld(_catalog, new CombatRandom(19));

    private static Combatant Tank(CombatWorld world) => world.Spawn("enemy", beforeFill: enemy => enemy.Buffs.Apply(
        new BuffSpec("buff.roundScaling", enemy.Capture(), new EffectExecution(), "test.health",
            parameters: new Dictionary<string, double>
            {
                ["HealthGrowth"] = 100,
                ["DamageGrowth"] = 0
            })));

    private static void Hit(Combatant source, AutoWeapon weapon, Combatant target, View view)
        => new ProjectileDelivery(source, weapon.Instance, weapon.Skill, geometry: view).TryHit(target.Target);

    private sealed class View : IAmmunitionGeometry
    {
        public readonly List<Ticket> Tickets = new List<Ticket>();
        public Action<CombatTarget> Included;

        public IEnumerable<CombatTarget> TargetsInRadius(double radius) => Array.Empty<CombatTarget>();

        public void Knockback(CombatTarget target, long handle, double speed, bool radial)
        {
        }

        public void Explosion(double radius)
        {
        }

        public ILightningChainPresentation BeginLightning(CombatTarget origin)
        {
            var result = new Ticket(this, origin);
            Tickets.Add(result);
            return result;
        }
    }

    private sealed class Ticket : ILightningChainPresentation
    {
        private readonly View _view;
        public readonly CombatIdentity Origin;
        public readonly bool OriginAlive;
        public readonly List<CombatIdentity> Targets = new List<CombatIdentity>();
        public int Completions;

        public Ticket(View view, CombatTarget origin)
        {
            _view = view;
            Origin = origin.Identity;
            OriginAlive = origin.IsAlive;
        }

        public void Include(CombatTarget target)
        {
            Need(target.IsAlive, "位置捕获晚于目标死亡");
            Targets.Add(target.Identity);
            _view.Included?.Invoke(target);
        }

        public void Complete()
        {
            Completions++;
        }
    }

    private static LightningNode Node(Guid session, long birth, float x, float y)
        => new LightningNode(new CombatIdentity(session, birth), new Vector3(x, y, 0));

    private static void GeometryValid(ElectricArcGeometry value)
    {
        Need(value.Vertices.Count > 0 && value.Vertices.Count == value.Colors.Count, "缺少几何/顶点颜色");
        Need(value.Triangles.Count % 3 == 0 && value.Triangles.All(i => i >= 0 && i < value.Vertices.Count), "三角形索引越界");
        Need(value.Vertices.All(p => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsInfinity(p.x) && !float.IsInfinity(p.y)), "非有限顶点");
    }

    private static bool Same(Vector3 a, Vector3 b) => Math.Abs(a.x - b.x) < 1e-6 && Math.Abs(a.y - b.y) < 1e-6 && Math.Abs(a.z - b.z) < 1e-6;

    public static int Main(string[] args)
    {
        try
        {
            _catalog = new CombatCatalog(CombatCsv.Read(CombatCsv.FileNames.ToDictionary(x => x, x => File.ReadAllText(Path.Combine("Assets/CombatConfig/Tables", x)))));
            Check("首次挂标记不创建链，再次命中一次性完成全体快照", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = new AutoWeapon(source, "weapon.ammo.electric");
    var view = new View();
    var a = Tank(world);
    var b = Tank(world);
    var c = Tank(world);
    foreach (var target in new[]
    {
        a,
        b,
        c
    })
    {
        Hit(source, weapon, target, view);
    }

    Need(view.Tickets.Count == 0, "首次标记创建闪电");
    double health = b.Health;
    Hit(source, weapon, b, view);
    var ticket = view.Tickets.Single();
    Need(ticket.Origin.Equals(b.Identity) && ticket.OriginAlive && ticket.Completions == 1, "起点或提交次数错误");
    Need(ticket.Targets.Distinct().Count() == 3 && ticket.Targets.Count == 3, "目标缺失或重复");
    Need(Math.Abs(health - b.Health - 16) < 1e-7, "表现改动影响伤害");
    world.End();
});
            Check("直接击杀保留起点，连锁击杀在死亡前捕获目标", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = new AutoWeapon(source, "weapon.ammo.electric");
    var view = new View();
    var a = Tank(world);
    var b = Tank(world);
    var c = Tank(world);
    foreach (var target in new[]
    {
        a,
        b,
        c
    })
    {
        Hit(source, weapon, target, view);
        if (target != c)
        {
            target.Buffs.Apply("buff.projectileDamage", new AttackSnapshot(source.Identity, source.Faction, target.Health - 5, 0, 1), new EffectExecution(), "test.lower");
        }
    }
    Hit(source, weapon, a, view);
    var ticket = view.Tickets.Single();
    Need(ticket.OriginAlive && !a.IsAlive && !b.IsAlive && ticket.Origin.Equals(a.Identity), "致死起点丢失");
    Need(ticket.Targets.SequenceEqual(new[]
    {
        b.Identity,
        c.Identity
    }) && ticket.Completions == 1, "连锁致死位置丢失");
    world.End();
});
            Check("结算过程中结束本局，不提交迟到的连线", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = new AutoWeapon(source, "weapon.ammo.electric");
    var view = new View();
    var a = Tank(world);
    var b = Tank(world);
    Hit(source, weapon, a, view);
    Hit(source, weapon, b, view);
    view.Included = target => world.End();
    Hit(source, weapon, a, view);
    Need(view.Tickets.Single().Completions == 0, "结束后仍提交特效");
});
            Check("暂停不能生成新链，恢复后的重复触发各持独立票据", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = new AutoWeapon(source, "weapon.ammo.electric");
    var view = new View();
    source.Buffs.ApplyGrowth("growth.ammo.arcCharges", 1, source.Capture(weapon.Instance), weapon.Instance);
    var a = Tank(world);
    var b = Tank(world);
    Hit(source, weapon, a, view);
    Hit(source, weapon, b, view);
    world.Paused = true;
    Hit(source, weapon, a, view);
    Need(view.Tickets.Count == 0, "暂停仍有连锁");
    world.Paused = false;
    Hit(source, weapon, a, view);
    Hit(source, weapon, b, view);
    Need(view.Tickets.Count == 2 && view.Tickets.All(x => x.Completions == 1 && x.Targets.Count == 2), "并发票据串线");
    world.End();
});
            Check("从命中者逐个选择最近目标，不形成起点放射", () =>
{
    var session = Guid.NewGuid();
    var root = Node(session, 1, 0, 0);
    var path = LightningChainPath.Order(root, new[]
    {
        Node(session,3,10,0),
        Node(session,5,2,1),
        root,
        Node(session,4,2,0),
        Node(session,2,1,0)
    });
    Need(path.Select(x => x.Identity.Birth).SequenceEqual(new long[]
    {
        1,
        2,
        4,
        5,
        3
    }), "最近邻链顺序错误");
});
            Check("等距按出生身份排序，输入枚举顺序不影响视觉", () =>
{
    var session = Guid.NewGuid();
    var root = Node(session, 1, 0, 0);
    var points = new[]
    {
        Node(session,3,1,0),
        Node(session,2,-1,0)
    };
    var a = LightningChainPath.Order(root, points);
    var b = LightningChainPath.Order(root, points.Reverse());
    Need(a.Select(x => x.Identity).SequenceEqual(b.Select(x => x.Identity)) && a[1].Identity.Birth == 2, "等距抖动");
});
            Check("去重、旧会话与非法坐标过滤，不改变有效路径", () =>
{
    var session = Guid.NewGuid();
    var root = Node(session, 1, 0, 0);
    var target = Node(session, 2, 1, 0);
    var path = LightningChainPath.Order(root, new[]
    {
        root,
        root,
        target,
        target,
        Node(Guid.NewGuid(),4,2,0),
        Node(session,5,float.NaN,0)
    });
    Need(path.Length == 2 && path[1].Identity.Equals(target.Identity), "旧局或重复点混入");
    Need(LightningChainPath.Order(root, Array.Empty<LightningNode>()).Length == 0, "空触发生成连线");
});
            Check("单个目标保留就地火花，死亡起点仍可连接其他快照", () =>
{
    var session = Guid.NewGuid();
    var root = Node(session, 1, 0, 0);
    var second = Node(session, 2, 2, 1);
    Need(LightningChainPath.Order(root, new[]
    {
        root
    }).Length == 1, "单目标缺失");
    var path = LightningChainPath.Order(root, new[]
    {
        second
    });
    Need(path.Length == 2 && path[0].Identity.Equals(root.Identity), "死亡起点缺失");
    var same = LightningChainPath.Order(root, new[]
    {
        root,
        Node(session,2,0,0)
    });
    Need(same.Length == 2, "重叠敌人被当成同一身份");
});
            Check("亮芯与渐隐柔光形成连续三角带，两端固定在敌人位置", () =>
{
    var mesh = new ElectricArcGeometry();
    var style = new ElectricArcStyle();
    var a = new Vector3(-2, 1, 0);
    var b = new Vector3(3, -1, 0);
    mesh.Bolt(a, b, .1, 9, style, style.chainWidth, style.chainJitter, 1);
    GeometryValid(mesh);
    Need(Same(mesh.Vertices[3], a) && Same(mesh.Vertices[mesh.Vertices.Count - 4], b), "端点抖动偏离敌人");
    Need(mesh.Colors[0].a == 0 && mesh.Colors[3].a > mesh.Colors[1].a, "没有亮芯/渐隐柔光");
});
            Check("相同本局时间保持同一形状，时间推进才改变电弧", () =>
{
    var mesh = new ElectricArcGeometry();
    var style = new ElectricArcStyle();
    var end = new Vector3(3, 1, 0);
    mesh.Bolt(Vector3.zero, end, 1.25, 53, style, .02f, .15f, 1, 48, 2);
    var saved = mesh.Vertices.ToArray();
    mesh.Clear();
    mesh.Bolt(Vector3.zero, end, 1.25, 53, style, .02f, .15f, 1, 48, 2);
    Need(saved.Length == mesh.Vertices.Count && saved.Where((p, i) => !Same(p, mesh.Vertices[i])).Count() == 0, "暂停时间外观变化");
    mesh.Clear();
    mesh.Bolt(Vector3.zero, end, 1.35, 53, style, .02f, .15f, 1, 48, 2);
    Need(saved.Where((p, i) => !Same(p, mesh.Vertices[i])).Any(), "没有动态闪烁");
    GeometryValid(mesh);
});
            Check("零长连接不产生非法网格，清理后可复用为附着电弧", () =>
{
    var mesh = new ElectricArcGeometry();
    var style = new ElectricArcStyle();
    mesh.Bolt(Vector3.zero, Vector3.zero, 0, 1, style, .02f, .1f, 1);
    Need(mesh.Vertices.Count == 0, "零长除零");
    mesh.Spark(Vector3.zero, 0, 1, .02f, 1, style);
    GeometryValid(mesh);
    mesh.Clear();
    Need(mesh.Vertices.Count == 0 && mesh.Colors.Count == 0 && mesh.Triangles.Count == 0, "回收残留几何");
    mesh.Corona(Vector3.zero, new Vector2(.25f, .4f), 2, 11, 1, style);
    GeometryValid(mesh);
    Need(mesh.Vertices.Any(p => p.x < 0) && mesh.Vertices.Any(p => p.x > 0) && mesh.Vertices.Any(p => p.y < 0) && mesh.Vertices.Any(p => p.y > 0), "附着电弧没有覆盖体型四周");
});
            string output = args.Length > 0 ? args[0] : "Builds/Electric-Chain";
            Directory.CreateDirectory(output);
            ExportPreview(output);
            Console.WriteLine("PASS TOTAL " + _passed);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void ExportPreview(string output)
    {
        var session = Guid.NewGuid();
        var nodes = new[]
        {
            Node(session,1,-2.7f,.1f),
            Node(session,4,2.7f,.4f),
            Node(session,3,.9f,-.6f),
            Node(session,2,-.9f,.85f)
        };
        var path = LightningChainPath.Order(nodes[0], nodes);
        var style = new ElectricArcStyle();
        var frames = new List<object>();
        for (int frame = 0; frame < 16; frame++)
        {
            double time = frame / 30.0;
            var mesh = new ElectricArcGeometry();
            if (frame < 3)
            {
                foreach (var point in path)
                {
                    mesh.Corona(point.Position, new Vector2(.23f, .38f), time, unchecked((int)point.Identity.Birth * 59), 1, style);
                }
            }

            if (frame >= 3 && frame <= 9)
            {
                float age = (frame - 3) / 30f;

                float fade = 1 - age / style.chainSeconds;
                for (int i = 1; i < path.Length; i++)
                {
                    mesh.Bolt(path[i - 1].Position, path[i].Position, time, i * 913, style, style.chainWidth, style.chainJitter, fade, 48, style.branches);
                }

                foreach (var point in path)
                {
                    mesh.Spark(point.Position, time, (int)point.Identity.Birth, style.chainWidth, fade, style);
                }
            }
            frames.Add(new
            {
                time,
                vertices = mesh.Vertices.Select(p => new[]
                {
                    p.x,
                    p.y,
                    p.z
                }),
                colors = mesh.Colors.Select(c => new[]
                {
                    c.r,
                    c.g,
                    c.b,
                    c.a
                }),
                triangles = mesh.Triangles
            });
        }
        File.WriteAllText(Path.Combine(output, "PreviewFrames.json"), JsonSerializer.Serialize(new
        {
            note = "实际几何构建器离线预览，非 Unity Play 截图",
            nodes = path.Select(n => new[]
            {
                n.Position.x,
                n.Position.y
            }),
            frames
        }));
    }
}
