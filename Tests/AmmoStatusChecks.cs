using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using LifeSurvivor;

// 验证实际效果读取器与原事件队列；不把托管检查当作 Unity 界面或数值平衡验收。
internal static class AmmoStatusChecks
{
    private static CombatCatalog _catalog;
    private static GrowthDefinition[] _run, _permanent;
    private static int _passed;
    private static readonly IReadOnlyDictionary<string, int> Empty = new Dictionary<string, int>();
    private static void Need(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static void Check(string name, Action action) { action(); ++_passed; Console.WriteLine("PASS " + name); }
    private static CombatWorld World() => new CombatWorld(_catalog, new CombatRandom(37));
    private static BuffResult Grow(Combatant player, AutoWeapon weapon, string id, int level)
    {
        var result = player.Buffs.ApplyGrowth(id, level, player.Capture(weapon.Instance), weapon.Instance);
        Need(result.Applied, "未提交成长 " + id); return result;
    }
    private static List<SurvivalEffectRow> Read(Combatant player, IReadOnlyDictionary<string, int> levels,
        IReadOnlyDictionary<string, int> permanent = null) => SurvivalEffectReader.Read(player.Buffs.GetActiveEffects(),
            _run, _permanent, levels, permanent ?? Empty);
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
            var tables = CombatCsv.FileNames.ToDictionary(x => x, x => File.ReadAllText("Assets/CombatConfig/Tables/" + x));
            _catalog = new CombatCatalog(CombatCsv.Read(tables));
            _run = _catalog.All<GrowthDefinition>().Where(x => !x.Id.StartsWith("growth.permanent", StringComparison.Ordinal)).ToArray();
            _permanent = _catalog.All<GrowthDefinition>().Where(x => x.Id.StartsWith("growth.permanent", StringComparison.Ordinal)).ToArray();
            Check("五种弹药分别选定后只显示当前一格 通用永久与临时效果保持", () =>
            {
                foreach (var selected in _run.Where(x => !string.IsNullOrEmpty(x.UnlockWeapon)))
                {
                    var world = World(); var player = world.Spawn("player"); using var weapon = new AutoWeapon(player, selected.UnlockWeapon);
                    var levels = _run.Where(x => x.Id == selected.Id || x.RequiredWeapon == selected.UnlockWeapon ||
                        string.IsNullOrEmpty(x.UnlockWeapon) && string.IsNullOrEmpty(x.RequiredWeapon)).ToDictionary(x => x.Id, x => 1);
                    foreach (var level in levels) Grow(player, weapon, level.Key, level.Value);
                    player.Buffs.ApplyGrowth("growth.permanentHealth", 2, player.Capture());
                    player.Buffs.Apply("demo.slow", player.Capture(), new EffectExecution(), "temporary");
                    var hud = SurvivalEffectReader.HudRows(Read(player, levels, new Dictionary<string, int> { ["growth.permanentHealth"] = 2 }));
                    Need(hud.Count == 6, "HUD 重复显示专属强化或丢失其他效果");
                    Need(hud.First().Growth.Id == selected.Id && hud.Count(x => x.Kind == SurvivalEffectKind.Ammunition) == 1, "出现其他弹种或顺序改变");
                    Need(hud.Count(x => x.Kind == SurvivalEffectKind.PermanentUpgrade) == 1 && hud.Any(x => x.BuffId == "demo.slow"), "其他状态漏项");
                    world.End();
                }
            });
            Check("未获得 零级和未生效弹药不占格 不回落成普通 Buff", () =>
            {
                // 注入不完整的读取样本，检查显示过滤；正常选择入口不允许同时解锁多个弹种。
                var world = World(); var player = world.Spawn("player"); using var weapon = new AutoWeapon(player, "weapon.starter");
                Grow(player, weapon, "growth.ammo.fire", 1); Grow(player, weapon, "growth.ammo.electric", 1);
                Grow(player, weapon, "growth.ammo.frost", 0); Grow(player, weapon, "growth.ammo.explosive", 1);
                var levels = new Dictionary<string, int> { ["growth.ammo.fire"] = 1, ["growth.ammo.electric"] = 1,
                    ["growth.ammo.frost"] = 0, ["growth.ammo.armor"] = 1 };
                var hud = SurvivalEffectReader.HudRows(Read(player, levels));
                Need(hud.Count == 2 && hud.All(x => x.Kind == SurvivalEffectKind.Ammunition), "零级 缺失等级或缺失活跃实例被展示");
                world.End();
            });
            Check("角标累计本弹种等级 明细保留各等级 不伪造叠层", () =>
            {
                var world = World(); var player = world.Spawn("player"); using var weapon = new AutoWeapon(player, "weapon.ammo.fire");
                var levels = new Dictionary<string, int> { ["growth.ammo.fire"] = 1, ["growth.ammo.burnTime"] = 3,
                    ["growth.ammo.burnDamage"] = 3, ["growth.damage"] = 9 };
                foreach (var level in levels) Grow(player, weapon, level.Key, level.Value);
                var rows = Read(player, levels); var fire = rows.Single(x => x.Kind == SurvivalEffectKind.Ammunition);
                Need(fire.BadgeAt(0) == "7级" && fire.Level == 1, "混入通用等级或覆盖了解锁等级");
                Need(fire.RelatedUpgrades.Count == 2 && fire.RelatedUpgrades.All(x => x.Level == 3), "专属等级明细丢失");
                Need(fire.Effects.Length == 1 && !fire.Timed, "把专属 Buff 合并成假层数或倒计时");
                Need(rows.Count == 4 && SurvivalEffectReader.HudRows(rows).Count == 2, "暂停详情或 HUD 去重不正确");
                world.End();
            });
            Check("同一弹种武器实例重建后图标与专属总等级保持 显示键不变", () =>
            {
                var world = World(); var player = world.Spawn("player"); var old = new AutoWeapon(player, "weapon.ammo.fire");
                var levels = new Dictionary<string, int> { ["growth.ammo.fire"] = 1, ["growth.ammo.burnTime"] = 2 };
                foreach (var level in levels) Grow(player, old, level.Key, level.Value);
                var before = SurvivalEffectReader.HudRows(Read(player, levels)).Select(x => x.Key + ":" + x.BadgeAt(0)).ToArray();
                old.Dispose(); using var next = new AutoWeapon(player, "weapon.ammo.fire");
                foreach (var level in levels) Grow(player, next, level.Key, level.Value);
                var after = SurvivalEffectReader.HudRows(Read(player, levels));
                Need(before.SequenceEqual(after.Select(x => x.Key + ":" + x.BadgeAt(0))), "重绑丢失或复制了当前弹药图标");
                Need(after.Count == 1 && after.All(x => x.Effects.Length == 1), "出现重复弹药效果");
                world.End();
            });
            Check("专属升级反馈只关联所属弹药 读取不改属性或预约", () =>
            {
                var world = World(); var player = world.Spawn("player"); using var weapon = new AutoWeapon(player, "weapon.ammo.fire");
                var levels = new Dictionary<string, int> { ["growth.ammo.fire"] = 1, ["growth.damage"] = 1, ["growth.ammo.burnTime"] = 2 };
                foreach (var level in levels) Grow(player, weapon, level.Key, level.Value);
                var handle = player.Buffs.GetActiveEffects().Single(x => x.Definition.Id == "buff.growth.ammo.burnTime").Handle;
                var attack = player.Capture(weapon.Instance).Attack; int timers = world.Timers.Count, active = player.Buffs.Count;
                var hud = SurvivalEffectReader.HudRows(Read(player, levels));
                Need(hud.Single(x => x.Growth.Id == "growth.ammo.fire").AffectedBy(handle), "专属升级没有反馈到火焰图标");
                Need(!hud.Single(x => x.Growth.Id == "growth.damage").AffectedBy(handle) && !hud.Any(x => x.AffectedBy(0)), "反馈误点亮无关强化");
                Need(player.Capture(weapon.Instance).Attack == attack && world.Timers.Count == timers && player.Buffs.Count == active, "显示读取修改了玩法");
                world.End();
            });
            Check("暂停中升级经原事件队列读取最新等级 不依赖战斗时钟推进", () =>
            {
                var bus = Bus(); var world = World(); var player = world.Spawn("player"); using var weapon = new AutoWeapon(player, "weapon.starter");
                var levels = new Dictionary<string, int>(); int updates = 0; long shown = 0;
                using var subscriptions = new UIEventSubscriptions(bus);
                subscriptions.Listen<RunGrowthCommitted>(change =>
                {
                    if (!ReferenceEquals(change.Run, player)) return;
                    ++updates; shown = SurvivalEffectReader.HudRows(Read(player, levels)).Single().AmmunitionLevel;
                });
                world.Paused = true;
                Grow(player, weapon, "growth.ammo.fire", 1); levels["growth.ammo.fire"] = 1;
                bus.Trigger(new RunGrowthCommitted(null, player, 1));
                Need(updates == 0, "绕过事件队列同步写显示"); Dispatch(bus);
                Need(updates == 1 && shown == 1, "暂停中解锁不显示");
                Grow(player, weapon, "growth.ammo.burnTime", 2); levels["growth.ammo.burnTime"] = 2;
                bus.Trigger(new RunGrowthCommitted(null, player, 2)); Dispatch(bus);
                Need(updates == 2 && shown == 3 && world.Time == 0, "专属升级后等级未刷新或推进了战斗时间");
                world.End();
            });
            Check("关闭订阅后旧弹药通知失效 新局事件只读取新状态", () =>
            {
                var bus = Bus(); var world = World(); var player = world.Spawn("player"); int updates = 0;
                var old = new UIEventSubscriptions(bus); old.Listen<RunGrowthCommitted>(_ => ++updates);
                bus.Trigger(new RunGrowthCommitted(null, player, 1)); old.Dispose(); world.End();
                var next = World(); var fresh = next.Spawn("player");
                using var current = new UIEventSubscriptions(bus);
                current.Listen<RunGrowthCommitted>(change =>
                {
                    if (!ReferenceEquals(change.Run, fresh)) return;
                    ++updates; Need(SurvivalEffectReader.HudRows(Read(fresh, Empty)).Count == 0, "新局残留旧弹药");
                });
                bus.Trigger(new RunGrowthCommitted(null, player, 2)); bus.Trigger(new RunGrowthCommitted(null, fresh, 3)); Dispatch(bus);
                Need(updates == 1, "旧通知污染新局或已关闭订阅复活"); next.End();
            });
            Check("移除或结束后不凭历史等级保留弹药图标", () =>
            {
                var world = World(); var player = world.Spawn("player"); using var weapon = new AutoWeapon(player, "weapon.ammo.fire");
                var levels = new Dictionary<string, int> { ["growth.ammo.fire"] = 1, ["growth.damage"] = 1 };
                var fire = Grow(player, weapon, "growth.ammo.fire", 1); Grow(player, weapon, "growth.damage", 1);
                player.Buffs.Remove(fire.Handle);
                Need(SurvivalEffectReader.HudRows(Read(player, levels)).Single().Growth.Id == "growth.damage", "已移除弹药仍显示或通用强化丢失");
                world.End(); Need(Read(player, levels).Count == 0, "结束后保留幽灵图标");
            });
            Need(tables.All(x => x.Value == File.ReadAllText("Assets/CombatConfig/Tables/" + x.Key)), "检查期间配置被更新");
            Console.WriteLine("PASS TOTAL " + _passed); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
