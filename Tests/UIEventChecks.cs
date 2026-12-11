using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using LifeSurvivor;

// 独立托管检查：调用正式编译产物的事件队列、订阅域、命令凭据和 TimerScope。
// 不创建 Unity 场景/输入设备，不把此结果当作 Play、键鼠或手柄验收。
internal static class UIEventChecks
{
    private sealed class Probe : AbstractEventArgs
    {
        internal readonly string Name;
        internal Probe(string name, Priority priority = Priority.Appearance) { Name = name; Priority = priority; }
    }
    private static int _passed;
    private static CombatCatalog _catalog;
    private static void Need(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Check(string name, Action run) { run(); ++_passed; Console.WriteLine("PASS " + name); }
    private static string ReadShared(string path)
    {
        // 编辑器可能持有共享写句柄；只读文件，并在检查结束时比对配置未发生变化。
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream); return reader.ReadToEnd();
    }
    private static EventSystem Bus()
    {
        // 只初始化现有 EventSystem 的托管队列，绕过 MonoBehaviour 原生构造；不模拟 Unity 生命周期。
        var bus = (EventSystem)RuntimeHelpers.GetUninitializedObject(typeof(EventSystem));
        // 跳过构造器也会跳过字段初始化，按框架现有常量补齐这两个队列参数。
        typeof(EventSystem).GetField("PRIORITY_LEVEL_NUM", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bus, (int)Priority.Max + 1);
        typeof(EventSystem).GetField("MAX_EVENTQUEUE_LENGTH", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(bus, 2000);
        typeof(EventSystem).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(bus, null);
        return bus;
    }
    private static void Dispatch(EventSystem bus) => typeof(EventSystem)
        .GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(bus, null);
    private static RunProgress EarnedRun(int gold)
    {
        var run = new RunProgress(Guid.NewGuid(), _catalog.All<RunLevelDefinition>().Single());
        typeof(RunProgress).GetMethod("TryAddPickup", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(run, new object[] { run.SessionId, PickupKind.Gold, gold });
        typeof(RunProgress).GetMethod("Stop", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(run, new object[] { 1d, RunEndReason.Voluntary });
        return run;
    }
    private sealed class FaultStore : IProgressStore
    {
        internal readonly ProgressStore Disk;
        internal bool Fail;
        internal FaultStore(string path) { Disk = new ProgressStore(path); }
        public PermanentProgress Load(out string notice) => Disk.Load(out notice);
        public void Commit(PermanentProgress expected, PermanentProgress next)
        { if (Fail) throw new IOException("检查用保存失败"); Disk.Commit(expected, next); }
    }
    public static int Main()
    {
        try
        {
            var files = Directory.GetFiles("Assets/CombatConfig/Tables", "*.csv").ToDictionary(Path.GetFileName, ReadShared);
            _catalog = new CombatCatalog(CombatCsv.Read(files));
            Check("总线延迟派发，逻辑优先于显示", () =>
            {
                var bus = Bus(); var seen = new List<string>();
                using var scope = new UIEventSubscriptions(bus);
                scope.Listen<Probe>(e => seen.Add(e.Name));
                bus.Trigger(new Probe("显示")); bus.Trigger(new Probe("命令", Priority.Logic));
                Need(seen.Count == 0, "同步执行了排队事件"); Dispatch(bus);
                Need(string.Join(",", seen) == "命令,显示", "优先级错误");
            });
            Check("回调中新通知留到下一次派发", () =>
            {
                var bus = Bus(); var seen = new List<string>();
                using var scope = new UIEventSubscriptions(bus);
                scope.Listen<Probe>(e => { seen.Add(e.Name); if (e.Name == "购买") bus.Trigger(new Probe("结果")); });
                bus.Trigger(new Probe("购买", Priority.Logic)); Dispatch(bus);
                Need(seen.Count == 1, "发生同帧重入"); Dispatch(bus); Need(seen.Count == 2, "结果丢失");
            });
            Check("关闭订阅域使已入队回调失效", () =>
            {
                var bus = Bus(); int count = 0; var scope = new UIEventSubscriptions(bus);
                scope.Listen<Probe>(e => ++count); bus.Trigger(new Probe("旧通知")); scope.Dispose(); Dispatch(bus);
                Need(count == 0, "关闭后仍收到排队回调");
            });
            Check("重新启用不复活旧回调且不重复订阅", () =>
            {
                var bus = Bus(); int oldCount = 0, newCount = 0;
                var old = new UIEventSubscriptions(bus); old.Listen<Probe>(e => ++oldCount);
                bus.Trigger(new Probe("旧面板")); old.Dispose();
                using var current = new UIEventSubscriptions(bus); current.Listen<Probe>(e => ++newCount);
                bus.Trigger(new Probe("新面板")); Dispatch(bus);
                Need(oldCount == 0 && newCount == 1, "新旧订阅混用");
            });
            Check("同一显示凭据只执行一次按钮命令", () =>
            {
                var gate = new UICommandGate(); var session = Guid.NewGuid();
                var ticket = gate.Issue(session, SurvivalPhase.Playing);
                Need(gate.TryAccept(ticket, session, SurvivalPhase.Playing), "首个命令被拒");
                Need(!gate.TryAccept(ticket, session, SurvivalPhase.Playing), "重复命令被接纳");
            });
            Check("旧会话、旧阶段和已关闭界面的命令被拒绝", () =>
            {
                var gate = new UICommandGate(); var session = Guid.NewGuid();
                var ticket = gate.Issue(session, SurvivalPhase.Playing);
                Need(!gate.TryAccept(ticket, Guid.NewGuid(), SurvivalPhase.Playing), "旧会话命令进入新局");
                Need(!gate.TryAccept(ticket, session, SurvivalPhase.Settlement), "旧命令进入结算页");
                gate.Invalidate(); Need(!gate.TryAccept(ticket, session, SurvivalPhase.Playing), "关闭后旧命令仍有效");
            });
            Check("两次排队购买保留同一报价且只扣款一次", () =>
            {
                string path = Path.Combine("Builds/UI-Events", "Purchase-" + Guid.NewGuid().ToString("N"), "progress.sav");
                var service = new PermanentUpgradeService(new ProgressStore(path), _catalog);
                Need(service.Reload(), service.Error); service.Settle(EarnedRun(100));
                var quote = service.Quote("offer.permanentDamage"); var bus = Bus(); var gate = new UICommandGate();
                var ticket = gate.Issue(Guid.Empty, SurvivalPhase.MainMenu); int purchased = 0;
                using var scope = new UIEventSubscriptions(bus);
                scope.Listen<PermanentPurchaseRequested>(e =>
                {
                    if (gate.TryAccept(e.Ticket, Guid.Empty, SurvivalPhase.MainMenu) && service.Purchase(e.Quote) == PermanentPurchaseResult.Purchased)
                        ++purchased;
                });
                bus.Trigger(new PermanentPurchaseRequested(null, ticket, quote));
                bus.Trigger(new PermanentPurchaseRequested(null, ticket, quote)); Dispatch(bus);
                Need(purchased == 1 && service.State.Gold == 100 - quote.Price, "排队购买重复扣款");
                Need(service.Quote(quote.OfferId).Level == quote.Level + 1, "跨过了显示等级");
            });
            Check("购买失败通过结果事件保留钱包和错误", () =>
            {
                string path = Path.Combine("Builds/UI-Events", "Failure-" + Guid.NewGuid().ToString("N"), "progress.sav");
                var store = new FaultStore(path); var service = new PermanentUpgradeService(store, _catalog);
                Need(service.Reload(), service.Error); service.Settle(EarnedRun(100)); var original = service.State;
                var bus = Bus(); PermanentPurchaseFinished received = null;
                using var scope = new UIEventSubscriptions(bus);
                scope.Listen<PermanentPurchaseFinished>(e => received = e);
                store.Fail = true; var result = service.Purchase(service.Quote("offer.permanentDamage"));
                bus.Trigger(new PermanentPurchaseFinished(null, 1, result, service.Error)); Dispatch(bus);
                Need(received?.Result == PermanentPurchaseResult.SaveFailed && received.Error.Length > 0, "错误结果丢失");
                Need(ReferenceEquals(original, service.State), "失败却替换了钱包");
            });
            Check("HUD 整秒通知使用本局时间并随暂停冻结", () =>
            {
                using var timers = new TimerScope(); int count = 0;
                using var clock = new SurvivalUIClock(timers, () => ++count);
                timers.Advance(0.5, 0); Need(count == 0, "提前刷新整秒");
                timers.Paused = true; timers.Advance(5, 0); Need(count == 0, "暂停时继续计时");
                timers.Paused = false; timers.Advance(0.5, 0); Need(count == 1, "恢复后时间不正确");
                timers.Advance(2, 0); Need(count == 3, "显示通知占用战斗预算或丢失整秒");
            });
            Check("关闭显示时钟只移除自身任务", () =>
            {
                using var timers = new TimerScope(); int clockCount = 0, combatCount = 0;
                timers.ScheduleAt(1, () => ++combatCount);
                var clock = new SurvivalUIClock(timers, () => ++clockCount); clock.Dispose();
                timers.Advance(1, 1); Need(clockCount == 0 && combatCount == 1, "错误取消了战斗计时器");
            });
            Check("时钟回调内结束与新局使用独立时域", () =>
            {
                using var oldTimers = new TimerScope(); int count = 0;
                SurvivalUIClock old = null;
                old = new SurvivalUIClock(oldTimers, () => { ++count; old.Dispose(); });
                oldTimers.Advance(2, 0); Need(count == 1 && oldTimers.Count == 0, "结束后重新安排旧任务");
                oldTimers.Dispose(); using var nextTimers = new TimerScope();
                using var next = new SurvivalUIClock(nextTimers, () => ++count);
                nextTimers.Advance(1, 0); Need(count == 2, "新局时钟被旧句柄取消");
            });
            Check("血条所需的受伤、治疗和生命上限通知均来自真实战斗状态", () =>
            {
                var world = new CombatWorld(_catalog, new CombatRandom(1)); var player = world.Spawn("player"); var enemy = world.Spawn("enemy");
                int health = 0, stats = 0; player.HealthChanged += () => ++health; player.Stats.Changed += () => ++stats;
                player.Buffs.Apply("buff.projectileDamage", enemy.Capture(), new EffectExecution(), "ui-damage");
                Need(health > 0, "伤害没有生命通知"); int afterDamage = health;
                player.Buffs.Apply("buff.levelHeal", player.Capture(), new EffectExecution(), "ui-heal");
                Need(health > afterDamage, "治疗没有生命通知");
                int beforeStats = stats; player.Buffs.ApplyGrowth("growth.permanentHealth", 1, player.Capture());
                Need(stats > beforeStats, "生命上限没有属性通知"); world.End();
            });
            Need(files.All(pair => pair.Value == ReadShared(Path.Combine("Assets/CombatConfig/Tables", pair.Key))), "检查期间配置被修改，请重跑");
            Console.WriteLine("PASS TOTAL " + _passed); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
