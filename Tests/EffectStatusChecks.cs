using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using LifeSurvivor;

// 只验证状态栏新增的数据读取、通知与显示调度；不把托管检查写成 Unity Play 或数值验收。
internal static class EffectStatusChecks
{
    private static CombatCatalog _catalog;
    private static int _passed;
    private static readonly IReadOnlyDictionary<string, int> Empty = new Dictionary<string, int>();
    private static readonly GrowthDefinition[] None = Array.Empty<GrowthDefinition>();

    private static void Need(bool ok, string message)
    {
        if (!ok)
        {
            throw new Exception(message);
        }
    }

    private static void Equal(double actual, double expected, string message) => Need(Math.Abs(actual - expected) < 1e-7, message + ": " + actual);

    private static void Check(string title, Action action)
    {
        action();
        ++_passed;
        Console.WriteLine("PASS " + title);
    }

    private static CombatWorld World() => new CombatWorld(_catalog, new CombatRandom(17));

    private static BuffResult Apply(Combatant target, string id, Combatant source = null, long weapon = 0) =>
        target.Buffs.Apply(id, (source ?? target).Capture(), new EffectExecution(), "status-check", weapon: weapon);

    private static List<SurvivalEffectRow> Rows(Combatant player) => SurvivalEffectReader.Read(player.Buffs.GetActiveEffects(), None, None, Empty, Empty);

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private sealed class Notice : AbstractEventArgs
    {
    }

    private static EventSystem Bus()
    {
        var bus = (EventSystem)RuntimeHelpers.GetUninitializedObject(typeof(EventSystem));
        typeof(EventSystem).GetField("PRIORITY_LEVEL_NUM", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bus, (int)Priority.Max + 1);
        typeof(EventSystem).GetField("MAX_EVENTQUEUE_LENGTH", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bus, 2000);
        typeof(EventSystem).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(bus, null);
        return bus;
    }

    private static void Dispatch(EventSystem bus) => typeof(EventSystem).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(bus, null);

    public static int Main()
    {
        try
        {
            var files = Directory.GetFiles("Assets/CombatConfig/Tables", "*.csv").ToDictionary(Path.GetFileName, ReadShared);
            _catalog = new CombatCatalog(CombatCsv.Read(files));
            Check("增加通知发生在属性、标签与期限提交之后，快照不能改写权威状态", () =>
{
    var world = World();
    var player = world.Spawn("player");
    int added = 0;
    player.Buffs.Changed += change =>
{
    if (change.Kind != BuffChangeKind.Added)
    {
        return;
    }

    ++added;
    var view = player.Buffs.GetActiveEffects().Single();
    Need(view.Handle == change.Handle, "句柄不一致");
    Equal(view.ExpiresAt, 3, "到期未提交");
    Equal(player.Stats.Get(StatRole.MoveSpeed), 3.5, "属性未提交");
};
    Apply(player, "demo.slow");
    Need(added == 1, "增加通知重复或遗漏");
    var detached = player.Buffs.GetActiveEffects().Single();
    detached.Definition.Modifiers[0].Value = -.99;
    Equal(player.Buffs.GetActiveEffects().Single().Definition.Modifiers[0].Value, -.3, "快照泄漏可变定义");
    world.End();
});
            Check("同源重复施加保持同一句柄，刷新期限且不伪造层数", () =>
{
    var world = World();
    var p = world.Spawn("player");
    int refreshed = 0;
    p.Buffs.Changed += c =>
{
    if (c.Kind == BuffChangeKind.Refreshed)
    {
        ++refreshed;
    }
};
    var first = Apply(p, "demo.attack");
    world.Advance(.5);
    var second = Apply(p, "demo.attack");
    Need(first.Handle == second.Handle && p.Buffs.Count == 1 && refreshed == 1, "刷新变成叠加");
    Equal(p.Buffs.GetActiveEffects().Single().ExpiresAt, 3.5, "刷新期限错误");
    world.End();
});
            Check("同类多来源合并显示，保留各自到期且最早到期先减一份", () =>
{
    var world = World();
    var p = world.Spawn("player");
    var a = world.Spawn("enemy");
    var b = world.Spawn("enemy");
    Apply(p, "demo.slow", a);
    world.Advance(1);
    Apply(p, "demo.slow", b);
    var row = Rows(p).Single();
    Need(row.Effects.Length == 2, "未合并同类显示");
    Equal(row.ExpiresAt, 3, "没有显示最早到期");
    world.Advance(2);
    row = Rows(p).Single();
    Need(row.Effects.Length == 1, "独立到期被改变");
    Equal(row.ExpiresAt, 4, "第二份期限被覆盖");
    world.End();
});
            Check("跨来源目标唯一效果读取现有刷新规则，不显示假层数", () =>
{
    var world = World();
    var p = world.Spawn("player");
    var a = world.Spawn("enemy");
    var b = world.Spawn("enemy");
    var first = Apply(p, "buff.poisonSlow", a);
    world.Advance(.5);
    var next = Apply(p, "buff.poisonSlow", b);
    Need(first.Applied && next.Applied && first.Handle == next.Handle, "目标唯一规则未保持");
    var row = Rows(p).Single();
    Need(row.Effects.Length == 1 && row.Effects[0].Source.Equals(b.Identity), "来源或份数错误");
    Equal(row.ExpiresAt, 2.5, "跨来源刷新期限错误");
    world.End();
});
            Check("零级强化不显示，获得后显示真实等级且不重复", () =>
{
    var world = World();
    var p = world.Spawn("player");
    long weapon = p.Stats.AddWeapon(_catalog.Get<WeaponDefinition>("weapon.starter").Stats);
    var run = new[]
    {
        "growth.damage",
        "growth.frequency",
        "growth.multishot",
        "growth.ammo.fire"
    }.Select(_catalog.Get<GrowthDefinition>).ToArray();
    var levels = new Dictionary<string, int>
    {
        {
        "growth.damage",
        0
        },
        {
        "growth.frequency",
        0
        }
    };
    Need(SurvivalEffectReader.Read(p.Buffs.GetActiveEffects(), run, None, levels, Empty).Count == 0, "零级或未获得强化占据状态栏");
    p.Buffs.ApplyGrowth("growth.damage", 3, p.Capture(weapon), weapon);
    levels["growth.damage"] = 3;
    var rows = SurvivalEffectReader.Read(p.Buffs.GetActiveEffects(), run, None, levels, Empty);
    Need(rows.Count == 1 && rows[0].Level == 3 && rows[0].Effects.Length == 1, "等级、零级过滤或去重错误");
    Need(rows[0].BadgeAt(0) == "3级", "徽标不是成长等级");
    p.Buffs.ApplyGrowth("growth.frequency", 1, p.Capture(weapon), weapon);
    levels["growth.frequency"] = 1;
    rows = SurvivalEffectReader.Read(p.Buffs.GetActiveEffects(), run, None, levels, Empty);
    Need(rows.Count == 2 && rows[1].Level == 1, "从零级升级后未显示");
    // 等级恢复为 0 时，即使收到旧效果快照，也不能回落成普通 Buff 图标。
    levels["growth.damage"] = 0;
    levels["growth.frequency"] = 0;
    Apply(p, "demo.slow");
    rows = SurvivalEffectReader.Read(p.Buffs.GetActiveEffects(), run, None, levels, Empty);
    Need(rows.Count == 1 && rows[0].BuffId == "demo.slow" && rows[0].Kind == SurvivalEffectKind.Effect, "零级残留或误隐藏无等级临时效果");
    world.End();
});
            Check("生效永久强化显示原等级，未生效购买项不会冒充 Buff", () =>
{
    var world = World();
    var p = world.Spawn("player");
    p.Buffs.ApplyGrowth("growth.permanentHealth", 2, p.Capture());
    var definitions = new[]
    {
        "growth.permanentHealth",
        "growth.permanentDamage"
    }.Select(_catalog.Get<GrowthDefinition>);
    var levels = new Dictionary<string, int>
    {
        {
        "growth.permanentHealth",
        2
        },
        {
        "growth.permanentDamage",
        1
        }
    };
    var rows = SurvivalEffectReader.Read(p.Buffs.GetActiveEffects(), None, definitions, Empty, levels);
    Need(rows.Count == 1 && rows[0].Level == 2 && rows[0].Kind == SurvivalEffectKind.PermanentUpgrade, "永久显示复制了购买状态");
    levels["growth.permanentHealth"] = 0;
    Need(SurvivalEffectReader.Read(p.Buffs.GetActiveEffects(), None, definitions, Empty, levels).Count == 0, "零级永久强化仍显示");
    world.End();
});
            Check("不同受益武器的同类 Buff 不合并", () =>
{
    var world = World();
    var p = world.Spawn("player");
    var stats = _catalog.Get<WeaponDefinition>("weapon.starter").Stats;
    long a = p.Stats.AddWeapon(stats);

    long b = p.Stats.AddWeapon(stats);
    p.Buffs.ApplyGrowth("growth.damage", 1, p.Capture(a), a);
    p.Buffs.ApplyGrowth("growth.damage", 2, p.Capture(b), b);
    Need(Rows(p).Count == 2, "跨武器错误合并");
    world.End();
});
            Check("瞬时治疗不驻留，短时无敌也完整显示并到期移除", () =>
{
    var world = World();
    var p = world.Spawn("player");
    Apply(p, "buff.levelHeal");
    Need(Rows(p).Count == 0, "瞬时效果留下图标");
    Apply(p, "buff.hurtInvulnerability");
    Need(Rows(p).Single().Effects[0].Definition.Invulnerable, "短时保护被过滤");
    world.Advance(.5);
    Need(Rows(p).Count == 0, "到期图标未移除");
    world.End();
});
            Check("显示边界取自原到期时间，与全局整秒无关", () =>
{
    var world = World();
    var p = world.Spawn("player");
    world.Advance(.25);
    Apply(p, "demo.attack");
    var seen = new List<double>();
    using var clock = new SurvivalEffectClock(p.Buffs, world.Timers, () => seen.Add(world.Time));
    world.Advance(.75);
    Need(seen.Count == 0, "按错误的全局整秒刷新");
    world.Advance(.25);
    Need(seen.Count == 1, "漏掉秒数边界");
    Equal(seen[0], 1.25, "边界错误");
    world.End();
});
            Check("暂停同时冻结效果与显示期限，继续后保持原余量", () =>
{
    var world = World();
    var p = world.Spawn("player");
    Apply(p, "demo.attack");
    int count = 0;
    using var clock = new SurvivalEffectClock(p.Buffs, world.Timers, () => ++count);
    world.Advance(.4);
    world.Paused = true;
    world.Advance(5);
    Need(count == 0 && p.Buffs.Count == 1, "暂停推进了显示或效果");
    Equal(world.Time, .4, "时域未暂停");
    world.Paused = false;
    world.Advance(.6);
    Need(count == 1, "继续后边界偏移");
    world.End();
});
            Check("刷新取消旧显示预约，移除后不残留轮询任务", () =>
{
    var world = World();
    var p = world.Spawn("player");
    Apply(p, "demo.attack");
    int count = 0;
    using var clock = new SurvivalEffectClock(p.Buffs, world.Timers, () => ++count);
    world.Advance(.4);
    var result = Apply(p, "demo.attack");
    world.Advance(.6);
    Need(count == 0, "旧刷新预约仍触发");
    world.Advance(.4);
    Need(count == 1, "新预约未触发");
    p.Buffs.Remove(result.Handle);
    Need(world.Timers.Count == 0, "移除最后一个效果后仍有显示任务");
    world.Advance(3);
    Need(count == 1, "移除后继续轮询");
    world.End();
});
            Check("结束解绑后旧时域和旧效果不能影响下一局", () =>
{
    var old = World();
    var p = old.Spawn("player");
    Apply(p, "demo.attack");
    int count = 0;
    var clock = new SurvivalEffectClock(p.Buffs, old.Timers, () => ++count);
    clock.Dispose();
    old.End();
    var next = World();
    var fresh = next.Spawn("player");
    Apply(fresh, "demo.attack");
    using var current = new SurvivalEffectClock(fresh.Buffs, next.Timers, () => ++count);
    next.Advance(1);
    Need(count == 1 && fresh.Buffs.Count == 1, "新旧会话串联");
    next.End();
});
            Check("属性回调内立即移除时不再发出虚假的增加通知", () =>
{
    var world = World();
    var p = world.Spawn("player");
    bool removing = false;
    int added = 0;

    int removed = 0;
    p.Stats.Changed += () =>
{
    if (removing)
    {
        return;
    }

    var active = p.Buffs.GetActiveEffects();
    if (active.Length == 0)
    {
        return;
    }

    removing = true;
    p.Buffs.Remove(active[0].Handle);
    removing = false;
};
    p.Buffs.Changed += c =>
{
    if (c.Kind == BuffChangeKind.Added)
    {
        ++added;
    }

    if (c.Kind == BuffChangeKind.Removed)
    {
        ++removed;
    }
};
    Apply(p, "demo.attack");
    Need(added == 0 && removed == 1 && p.Buffs.Count == 0, "回调重入留下幽灵效果");
    world.End();
});
            Check("已入队显示通知在关闭后失效，重开只读取新容器", () =>
{
    var bus = Bus();
    var world = World();
    var p = world.Spawn("player");
    int count = 0;
    var old = new UIEventSubscriptions(bus);
    old.Listen<Notice>(_ => ++count);
    bus.Trigger(new Notice());
    old.Dispose();
    using var next = new UIEventSubscriptions(bus);
    next.Listen<Notice>(_ =>
{
    Need(p.Buffs.Count == 0, "失效效果进入重开视图");
    ++count;
});
    bus.Trigger(new Notice());
    Dispatch(bus);
    Need(count == 1, "旧队列回调复活");
    world.End();
});
            Need(files.All(x => x.Value == ReadShared(Path.Combine("Assets/CombatConfig/Tables", x.Key))), "检查期间配置改变，需按最新配置重跑");
            Console.WriteLine("PASS TOTAL " + _passed);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
