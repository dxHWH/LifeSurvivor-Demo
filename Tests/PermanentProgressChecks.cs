using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using GamePlayArchitecture.Combat;
using LifeSurvivor;

// 独立进程检查正式编译产物的存档事务，不启动 Unity、不访问玩家的 persistentDataPath。
internal static class PermanentProgressChecks
{
    private static CombatCatalog _catalog;
    private static string _directory;
    private static int _passed;
    private const string Offer = "offer.permanentDamage";
    private sealed class FaultStore : IProgressStore
    {
        internal readonly ProgressStore Disk;
        internal bool Fail;
        internal FaultStore(string path) { Disk = new ProgressStore(path); }
        public PermanentProgress Load(out string notice) => Disk.Load(out notice);
        public void Commit(PermanentProgress expected, PermanentProgress next)
        { if (Fail) throw new IOException("检查用写盘失败"); Disk.Commit(expected, next); }
    }
    private static void Need(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Check(string name, Action action) { action(); _passed++; Console.WriteLine("PASS " + name); }
    private static string PathFor(string name)
    {
        string folder = Path.Combine(_directory, name); Directory.CreateDirectory(folder);
        return Path.Combine(folder, "progress.sav");
    }
    private static PermanentUpgradeService Service(IProgressStore store)
    {
        var service = new PermanentUpgradeService(store, _catalog);
        Need(service.Reload(), service.Error); return service;
    }
    private static PermanentUpgradeService Service(string path) => Service(new ProgressStore(path));
    private static RunProgress Run(int gold, bool stop = true, RunEndReason reason = RunEndReason.Defeated)
    {
        var run = new RunProgress(Guid.NewGuid(), _catalog.All<RunLevelDefinition>().Single());
        typeof(RunProgress).GetMethod("TryAddPickup", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(run, new object[] { run.SessionId, PickupKind.Gold, gold });
        if (stop) typeof(RunProgress).GetMethod("Stop", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(run, new object[] { 12d, reason });
        return run;
    }
    private static void Reject(Action action)
    {
        try { action(); } catch { return; }
        throw new Exception("Expected rejection");
    }
    private static byte[] Bytes(string path) => File.ReadAllBytes(path);
    private static bool Same(byte[] before, string path) => before.SequenceEqual(Bytes(path));
    private static void Corrupt(string path) { var b = Bytes(path); b[10] ^= 0x71; File.WriteAllBytes(path, b); }
    private static string Seed(string name)
    {
        string path = PathFor(name); var service = Service(path);
        service.Settle(Run(1000)); service.Settle(Run(1)); return path;
    }
    public static int Main()
    {
        try
        {
            _directory = Path.Combine("Builds", "M7-PermanentProgress", "Checks-" + Guid.NewGuid().ToString("N"));
            var files = Directory.GetFiles("Assets/CombatConfig/Tables", "*.csv").ToDictionary(Path.GetFileName, File.ReadAllText);
            var definitions = CombatCsv.Read(files); _catalog = new CombatCatalog(definitions);
            Check("正式 CSV 预检与数据往返（不执行 Unity 资产导入）", () =>
            {
                var second = CombatCsv.Read(CombatCsv.Write(definitions));
                Need(CombatCsv.Write(second).OrderBy(x => x.Key).SequenceEqual(CombatCsv.Write(definitions).OrderBy(x => x.Key)), "CSV roundtrip");
                Need(_catalog.All<PermanentOfferDefinition>().Count() == 3, "formal offers");
                foreach (var offer in _catalog.All<PermanentOfferDefinition>())
                {
                    string yaml = File.ReadAllText("Assets/CombatConfig/Definitions/" + offer.Id + ".asset").Replace("\r", "");
                    Need(yaml.Contains("    Growth: " + offer.Growth + "\n"), "SO growth reference");
                    foreach (var price in offer.Prices) Need(yaml.Contains("    - Level: " + price.Level + "\n      Gold: " + price.Gold + "\n"), "SO price entry");
                }
            });
            Check("全新进度与未结束对局不会落盘", () =>
            {
                string path = PathFor("fresh"); var service = Service(path); var running = Run(123, false);
                Reject(() => service.Settle(running));
                Need(service.State.Revision == 0 && !File.Exists(path), "active run committed");
                Need(Service(path).State.Gold == 0, "unsettled run carried out");
            });
            Check("死亡与主动结束共用结算，重读保持同一状态", () =>
            {
                string path = PathFor("settlement"); var service = Service(path);
                var death = Run(17); var voluntary = Run(19, true, RunEndReason.Voluntary);
                service.Settle(death); service.Settle(voluntary); var reload = Service(path);
                Need(reload.State.Gold == service.State.Gold && reload.State.HasSettled(death.SessionId) && reload.State.HasSettled(voluntary.SessionId), "settlement persistence");
            });
            Check("重复结算在同进程及重启后都不再写盘", () =>
            {
                string path = PathFor("dedup"); var service = Service(path); var run = Run(23);
                service.Settle(run); var before = Bytes(path); long revision = service.State.Revision;
                service.Settle(run); var restarted = Service(path); restarted.Settle(run);
                Need(Same(before, path) && restarted.State.Revision == revision, "duplicate settlement");
            });
            Check("购买写盘、旧凭据及重新读取后的凭据失效", () =>
            {
                string path = Seed("purchase"); var service = Service(path); var quote = service.Quote(Offer);
                Need(service.Purchase(quote) == PermanentPurchaseResult.Purchased, "purchase");
                var before = Bytes(path);
                Need(service.Purchase(quote) == PermanentPurchaseResult.StaleQuote && Same(before, path), "duplicate purchase");
                var next = service.Quote(Offer); service.Reload();
                Need(service.Purchase(next) == PermanentPurchaseResult.StaleQuote && Same(before, path), "reload quote");
                Need(Service(path).State.Level("growth.permanentDamage") == service.State.Level("growth.permanentDamage"), "saved level");
            });
            Check("不足与满级拒绝时不改变文件", () =>
            {
                string empty = PathFor("insufficient"); var poor = Service(empty);
                Need(poor.Purchase(poor.Quote(Offer)) == PermanentPurchaseResult.InsufficientGold && !File.Exists(empty), "insufficient rejection");
                string path = Seed("cap"); var service = Service(path);
                while (!service.Quote(Offer).AtCap) Need(service.Purchase(service.Quote(Offer)) == PermanentPurchaseResult.Purchased, "advance fixture");
                var before = Bytes(path);
                Need(service.Purchase(service.Quote(Offer)) == PermanentPurchaseResult.MaxLevel && Same(before, path), "cap rejection");
            });
            Check("购买写盘失败保留原快照，恢复后只提交一次", () =>
            {
                string path = Seed("purchase-failure"); var store = new FaultStore(path); var service = Service(store);
                var snapshot = service.State; var before = Bytes(path); var quote = service.Quote(Offer); store.Fail = true;
                Need(service.Purchase(quote) == PermanentPurchaseResult.SaveFailed && ReferenceEquals(snapshot, service.State) && Same(before, path), "failed purchase mutated");
                store.Fail = false; Need(service.Purchase(quote) == PermanentPurchaseResult.Purchased, "purchase retry");
                Need(service.Purchase(quote) == PermanentPurchaseResult.StaleQuote, "purchase retry replay");
            });
            Check("结算写盘失败保留冻结结果，恢复后可重试", () =>
            {
                string path = Seed("settle-failure"); var store = new FaultStore(path); var service = Service(store);
                var snapshot = service.State; var before = Bytes(path); var run = Run(29); store.Fail = true;
                Reject(() => service.Settle(run));
                Need(ReferenceEquals(snapshot, service.State) && !service.State.HasSettled(run.SessionId) && Same(before, path), "failed settlement mutated");
                store.Fail = false; service.Settle(run); before = Bytes(path); service.Settle(run);
                Need(Same(before, path), "settlement retry replay");
            });
            Check("真实文件替换失败保留主档与备份", () =>
            {
                string path = Seed("replace-lock"); var service = Service(path); var before = Bytes(path); var backup = Bytes(path + ".bak");
                var snapshot = service.State;
                using (var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Need(service.Purchase(service.Quote(Offer)) == PermanentPurchaseResult.SaveFailed, "replace should fail under lock");
                Need(ReferenceEquals(snapshot, service.State) && Same(before, path) && Same(backup, path + ".bak"), "replace failure lost data");
            });
            Check("读取被占用时禁止操作并保留已知快照", () =>
            {
                string path = Seed("read-lock"); var service = Service(path); var snapshot = service.State;
                using (var held = new FileStream(path + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Need(!service.Reload() && !service.IsReady && ReferenceEquals(snapshot, service.State), "load failure reset state");
                Need(service.Reload(), "load retry");
            });
            Check("主档损坏时恢复备份并保存原件", () =>
            {
                string path = Seed("recover"); var backup = Bytes(path + ".bak"); Corrupt(path); var corrupt = Bytes(path);
                var service = Service(path);
                Need(service.Notice.Length > 0 && Same(backup, path), "backup recovery");
                string archive = Directory.GetFiles(Path.GetDirectoryName(path), "*.corrupt-*").Single();
                Need(Same(corrupt, archive), "corrupt original not preserved");
                Need(service.Purchase(service.Quote(Offer)) == PermanentPurchaseResult.Purchased, "cannot commit recovered progress");
            });
            Check("主档缺失时读取已有备份", () =>
            {
                string path = Seed("missing"); var backup = Bytes(path + ".bak"); File.Move(path, path + ".removed-for-check");
                var service = Service(path); Need(service.Notice.Length > 0 && Same(backup, path), "missing main recovery");
            });
            Check("双重损坏不清零也不覆盖", () =>
            {
                string path = Seed("broken"); Corrupt(path); Corrupt(path + ".bak"); var main = Bytes(path); var backup = Bytes(path + ".bak");
                var service = new PermanentUpgradeService(new ProgressStore(path), _catalog);
                Need(!service.Reload() && !service.IsReady && service.State == null && Same(main, path) && Same(backup, path + ".bak"), "corruption reset");
            });
            Check("未知版本保持原件且不回退旧备份", () =>
            {
                string path = Seed("version"); var bytes = Bytes(path); Array.Copy(BitConverter.GetBytes(999), 0, bytes, 4, 4);
                using (var hash = SHA256.Create()) Array.Copy(hash.ComputeHash(bytes, 0, bytes.Length - 32), 0, bytes, bytes.Length - 32, 32);
                File.WriteAllBytes(path, bytes); var service = new PermanentUpgradeService(new ProgressStore(path), _catalog);
                Need(!service.Reload() && Same(bytes, path) && service.Error.Contains("版本"), "version downgrade");
            });
            Check("多实例冲突不覆盖，重读后旧购买凭据仍失效", () =>
            {
                string path = Seed("conflict"); var first = Service(path); var second = Service(path); var stale = second.Quote(Offer);
                Need(first.Purchase(first.Quote(Offer)) == PermanentPurchaseResult.Purchased, "first writer"); var before = Bytes(path);
                Need(second.Purchase(stale) == PermanentPurchaseResult.SaveFailed && Same(before, path), "lost update");
                Need(second.Reload() && second.Purchase(stale) == PermanentPurchaseResult.StaleQuote, "conflict stale quote");
            });
            Check("已知存档消失时不以空白进度替换内存", () =>
            {
                string path = PathFor("disappeared"); var service = Service(path); service.Settle(Run(31)); var snapshot = service.State;
                File.Move(path, path + ".removed-for-check");
                Need(!service.Reload() && !service.IsReady && ReferenceEquals(snapshot, service.State) && !File.Exists(path), "missing save reset memory");
            });
            Check("配置不兼容时不裁剪已保存等级或覆盖文件", () =>
            {
                string path = Seed("config-incompatible"); var service = Service(path);
                service.Purchase(service.Quote(Offer)); service.Purchase(service.Quote(Offer)); var before = Bytes(path);
                var changed = CombatCsv.Read(files);
                changed.OfType<GrowthDefinition>().Single(x => x.Id == "growth.permanentDamage").LevelCap = 1;
                var offer = changed.OfType<PermanentOfferDefinition>().Single(x => x.Id == Offer);
                offer.Prices = offer.Prices.Where(x => x.Level == 1).ToArray();
                var incompatible = new PermanentUpgradeService(new ProgressStore(path), new CombatCatalog(changed));
                Need(!incompatible.Reload() && !incompatible.IsReady && Same(before, path), "incompatible save overwritten");
            });
            Console.WriteLine("Completed " + _passed + " persistence/configuration checks. No Unity Play, combat balancing, controller or build validation.");
            Console.WriteLine("Fixtures: " + _directory); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
