using System;
using System.IO;
using System.Linq;
using GamePlayArchitecture.Combat;

// 正式配置与纯战斗能力链检查；不启动 Unity、不修改参数，不作为数值平衡或物理/动画验收。
internal static class EnemySkillChecks
{
    private static CombatCatalog _catalog;
    private static int _passed;
    private static void Need(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Check(string name, Action action) { action(); ++_passed; Console.WriteLine("PASS " + name); }
    private static string Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file); return reader.ReadToEnd();
    }
    private static CombatWorld World() => new CombatWorld(_catalog, new CombatRandom(1));
    public static int Main()
    {
        try
        {
            var files = Directory.GetFiles("Assets/CombatConfig/Tables", "*.csv").ToDictionary(Path.GetFileName, Read);
            var definitions = CombatCsv.Read(files); _catalog = new CombatCatalog(definitions);
            var slam = _catalog.Get<SkillDefinition>("skill.bossSlam");
            Check("正式配置预检与 CSV 往返保留新砸地技能", () =>
            {
                var written = CombatCsv.Write(definitions);
                var roundtrip = new CombatCatalog(CombatCsv.Read(written)).Get<SkillDefinition>(slam.Id);
                Need(roundtrip.TargetPolicy == AbilityTargetPolicy.Self && roundtrip.Delivery == DeliveryPolicy.InstantArea, "砸地不是自身中心范围技能");
                Need(roundtrip.AreaRadius == slam.AreaRadius && roundtrip.WindupSeconds == slam.WindupSeconds &&
                    roundtrip.RecoverySeconds == slam.RecoverySeconds && roundtrip.CooldownSeconds == slam.CooldownSeconds, "参数往返不一致");
                string yaml = Read("Assets/CombatConfig/Definitions/skill.bossSlam.asset").Replace("\r", "");
                foreach (var pair in new[] { ("AreaRadius", slam.AreaRadius), ("WindupSeconds", slam.WindupSeconds),
                    ("RecoverySeconds", slam.RecoverySeconds), ("CooldownSeconds", slam.CooldownSeconds) })
                    Need(yaml.Contains("    " + pair.Item1 + ": " + pair.Item2.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n"), "SO 参数未同步");
                Need(slam.Entries.Length == 1 && slam.Entries[0].Buff == "buff.contactDamage", "绕过了原伤害 Buff");
            });
            Check("前摇到期才投递，暂停不推进技能", () =>
            {
                var world = World(); var boss = world.Spawn("boss"); var handle = boss.Abilities.Grant(slam.Id); int releases = 0;
                var result = boss.Abilities.TryActivate(handle, new AbilityRequest(boss.Target, run => { ++releases; return true; }));
                Need(result.Accepted, "启动失败"); world.Advance(slam.WindupSeconds / 2);
                Need(releases == 0, "提前投递"); world.Paused = true; world.Advance(30); Need(releases == 0, "暂停时投递");
                world.Paused = false; world.Advance(slam.WindupSeconds / 2);
                Need(releases == 1 && result.Execution.Committed, "前摇结束未提交"); world.End();
            });
            Check("一次范围投递按出生身份去重并排除友军", () =>
            {
                var world = World(); var boss = world.Spawn("boss"); var ally = world.Spawn("enemy"); var player = world.Spawn("player");
                var handle = boss.Abilities.Grant(slam.Id); int hits = 0, selected = -1;
                player.DamageResolved += result => { if (result.Applied && result.HealthLoss > 0) ++hits; };
                boss.Abilities.TryActivate(handle, new AbilityRequest(boss.Target, run =>
                {
                    selected = AreaDelivery.Apply(boss, 0, run.Definition,
                        new[] { player.Target, player.Target, ally.Target, boss.Target }, run.Attack, run.Effects);
                    return true;
                }));
                world.Advance(slam.WindupSeconds);
                Need(selected == 1 && hits == 1, "重复目标或友军被重复结算"); world.End();
            });
            Check("玩家离开取样范围仍完成空砸与收招", () =>
            {
                var world = World(); var boss = world.Spawn("boss"); var handle = boss.Abilities.Grant(slam.Id); int selected = -1;
                var result = boss.Abilities.TryActivate(handle, new AbilityRequest(boss.Target, run =>
                {
                    // Unity 释放端在前摇结束时按当前位置取样；此处验证空目标仍能提交一次完整技能。
                    selected = AreaDelivery.Apply(boss, 0, run.Definition, Array.Empty<CombatTarget>(), run.Attack, run.Effects);
                    return true;
                }));
                world.Advance(slam.WindupSeconds); Need(selected == 0 && result.Execution.Committed, "空砸被当成失败重试");
                world.Advance(slam.RecoverySeconds); Need(!result.Execution.IsActive, "收招未结束"); world.End();
            });
            Check("同一请求不会重复执行，固定冷却由原能力系统持有", () =>
            {
                var world = World(); var boss = world.Spawn("boss"); var handle = boss.Abilities.Grant(slam.Id); int releases = 0;
                var request = new AbilityRequest(boss.Target, run => { ++releases; return true; });
                Need(boss.Abilities.TryActivate(handle, request).Accepted, "首个请求失败");
                Need(!boss.Abilities.TryActivate(handle, request).Accepted, "重复请求被接纳");
                world.Advance(slam.WindupSeconds + slam.RecoverySeconds);
                var next = new AbilityRequest(boss.Target, run => { ++releases; return true; });
                Need(boss.Abilities.CanActivate(handle, next) == AbilityFailure.Cooldown, "收招结束丢失冷却");
                world.Advance(slam.CooldownSeconds);
                Need(!boss.Abilities.TryActivate(handle, request).Accepted, "过期请求被重用");
                Need(boss.Abilities.TryActivate(handle, next).Accepted && releases == 1, "新请求不能在冷却后启动"); world.End();
            });
            Check("前摇取消后没有延迟冲击", () =>
            {
                var world = World(); var boss = world.Spawn("boss"); var handle = boss.Abilities.Grant(slam.Id); int releases = 0;
                boss.Abilities.TryActivate(handle, new AbilityRequest(boss.Target, run => { ++releases; return true; }));
                Need(boss.Abilities.Cancel(handle), "取消失败"); world.Advance(30);
                Need(releases == 0 && world.Timers.Count == 0, "取消后遗留伤害或计时器"); world.End();
            });
            Check("结束本局清理未释放砸地与所有待办计时", () =>
            {
                var world = World(); var boss = world.Spawn("boss"); var handle = boss.Abilities.Grant(slam.Id); int releases = 0;
                boss.Abilities.TryActivate(handle, new AbilityRequest(boss.Target, run => { ++releases; return true; }));
                world.End(); world.Advance(30);
                Need(releases == 0 && world.Timers.IsDisposed && world.Timers.Count == 0, "结束后仍留下技能任务");
            });
            Check("旧出生能力票据不能用于下一次出生", () =>
            {
                var world = World(); var old = world.Spawn("boss"); var handle = old.Abilities.Grant(slam.Id);
                old.Invalidate(); var next = world.Spawn("boss");
                Need(next.Abilities.TryActivate(handle, new AbilityRequest(next.Target, run => true)).Failure == AbilityFailure.InvalidHandle,
                    "旧出生票据进入新生命"); world.End();
            });
            Need(files.All(pair => pair.Value == Read(Path.Combine("Assets/CombatConfig/Tables", pair.Key))), "检查期间配置被修改，请重跑");
            Console.WriteLine("PASS TOTAL " + _passed); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
