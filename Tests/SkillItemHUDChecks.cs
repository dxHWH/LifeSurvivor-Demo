using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GamePlayArchitecture.Combat;
using LifeSurvivor;

// 本轮只验证 HUD 的权威读数、显示预约和生命周期，不代替真实 Unity 画面或数值平衡验收。
internal static class SkillItemHUDChecks
{
    private static CombatCatalog _catalog;
    private static int _passed;
    private static void Need(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static void Near(double a, double b, string message) => Need(Math.Abs(a-b) < 1e-7, message + ": " + a + " / " + b);
    private static void Check(string title, Action run) { run(); ++_passed; Console.WriteLine("PASS " + title); }
    private static CombatWorld World() => new CombatWorld(_catalog, new CombatRandom(31));
    private static PlayerSkillRuntime Skills(CombatWorld world) =>
        new PlayerSkillRuntime(world.Spawn("player"), _catalog.Get<PlayerSkillDefinition>("player.skills"));
    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream); return reader.ReadToEnd();
    }
    public static int Main()
    {
        try
        {
            var files = CombatCsv.FileNames.ToDictionary(x => x, x => ReadShared("Assets/CombatConfig/Tables/"+x));
            _catalog = new CombatCatalog(CombatCsv.Read(files));
            Check("开局直接读取原手雷数量与就绪状态，读取不推进时间或增加任务", () =>
            {
                var world = World(); using var run = Skills(world);
                int tasks = world.Timers.Count;
                for (int i=0;i<20;i++)
                {
                    var read = SurvivalSkillHUDReading.Read(run);
                    Need(read.Grenades == run.Settings.GrenadeInitial && read.GrenadeCapacity == run.GrenadeCapacity, "库存读数不一致");
                    Need(read.DodgeRemaining == 0 && read.GrenadeRemaining == 0, "开局伪造冷却");
                }
                Need(world.Time == 0 && world.Timers.Count == tasks, "读取改变玩法或计时"); world.End();
            });
            Check("成功投掷与补给后显示原库存，满额和失败不产生虚假余量", () =>
            {
                var world = World(); using var run = Skills(world); int before = run.Grenades;
                Need(!run.TryThrow(_ => false), "失败投递被接受");
                Need(SurvivalSkillHUDReading.Read(run).Grenades == before, "失败时显示扣弹");
                Need(run.TryThrow(_ => true), "成功投递失败");
                Need(SurvivalSkillHUDReading.Read(run).Grenades == before-1, "成功后余量未更新");
                Need(run.TryReceive(SupplyReward.FragGrenade, 99, run.Owner.Target), "补给未提交");
                Need(SurvivalSkillHUDReading.Read(run).Grenades == run.GrenadeCapacity, "补给读数越过上限");
                Need(!run.TryReceive(SupplyReward.FragGrenade, 1, run.Owner.Target), "满额仍接收补给"); world.End();
            });
            Check("库存耗尽显示零，手雷冷却与数量保持各自语义", () =>
            {
                var world = World(); using var run = Skills(world);
                while(run.Grenades > 0)
                {
                    Need(run.TryThrow(_ => true), "消耗失败");
                    if(run.Grenades > 0) world.Advance(run.GrenadeCooldownEndsAt-world.Time);
                }
                var read = SurvivalSkillHUDReading.Read(run);
                Need(read.Grenades == 0 && read.GrenadeRemaining > 0, "空库存覆盖了正在进行的冷却");
                world.Advance(read.GrenadeRemaining);
                read = SurvivalSkillHUDReading.Read(run);
                Need(read.Grenades == 0 && read.GrenadeRemaining == 0, "就绪伪造弹药"); world.End();
            });
            Check("短投掷冷却显示小数，并在实际显示边界通知", () =>
            {
                var world = World(); using var run = Skills(world); world.Advance(.27);
                var seen = new List<double>(); using var clock = new SurvivalSkillHUDClock(run, () => seen.Add(world.Time));
                Need(run.TryThrow(_ => true), "投掷失败");
                double endsAt = run.GrenadeCooldownEndsAt, now = world.Time;
                double remaining = endsAt-now;
                string original = SurvivalSkillHUDReading.Seconds(remaining);
                Need(original.Contains(".") && original.EndsWith("秒"), "短冷却缺少精度");
                double first = endsAt-(Math.Ceiling(remaining*10-1e-8)-1)/10;
                world.Advance((first-now)*.5); Need(seen.Count == 0, "过早显示通知");
                world.Advance(first-world.Time); Need(seen.Count == 1, "漏掉显示边界");
                Near(seen[0],first,"采用了全局整秒");
                Need(SurvivalSkillHUDReading.Seconds(SurvivalSkillHUDReading.Read(run).GrenadeRemaining) != original, "边界未改变读数"); world.End();
            });
            Check("闪避无敌结束后继续显示原技能冷却", () =>
            {
                var world = World(); using var run = Skills(world); Need(run.TryDodge(), "闪避失败");
                double endsAt = run.DodgeCooldownEndsAt;
                world.Advance(run.DodgeDuration);
                Need(!run.IsDodging, "闪避阶段没有结束");
                var read = SurvivalSkillHUDReading.Read(run);
                Near(read.DodgeRemaining, endsAt-world.Time, "把 Buff 期限当成技能冷却");
                Need(read.DodgeRemaining > 0, "无敌结束即显示技能就绪"); world.End();
            });
            Check("两项冷却共用一份显示预约，全部就绪后不继续轮询", () =>
            {
                var withHUD = World(); var withoutHUD = World();
                using var run = Skills(withHUD); using var control = Skills(withoutHUD);
                int pulses = 0; using var clock = new SurvivalSkillHUDClock(run, () => ++pulses);
                Need(withHUD.Timers.Count == withoutHUD.Timers.Count, "空闲时仍预约轮询");
                Need(run.TryDodge() && control.TryDodge(), "闪避失败");
                Need(run.TryThrow(_=>true) && control.TryThrow(_=>true), "投掷失败");
                Need(withHUD.Timers.Count == withoutHUD.Timers.Count+1, "显示创建了多份预约");
                double finish = Math.Max(run.DodgeCooldownEndsAt,run.GrenadeCooldownEndsAt);
                withHUD.Advance(finish); withoutHUD.Advance(finish);
                Need(withHUD.Timers.Count == withoutHUD.Timers.Count, "就绪后残留显示任务");
                int settled = pulses; withHUD.Advance(3); Need(pulses == settled, "就绪后继续轮询");
                withHUD.End(); withoutHUD.End();
            });
            Check("暂停冻结显示和原技能，恢复后读取剩余期限", () =>
            {
                var world = World(); using var run = Skills(world); int pulses = 0;
                using var clock = new SurvivalSkillHUDClock(run, () => ++pulses);
                Need(run.TryDodge() && run.TryThrow(_=>true), "技能未启动"); world.Advance(.03);
                var before = SurvivalSkillHUDReading.Read(run); world.Paused = true; world.Advance(5);
                var after = SurvivalSkillHUDReading.Read(run);
                Need(pulses == 0, "暂停期间刷新了冷却"); Near(after.DodgeRemaining,before.DodgeRemaining,"闪避暂停扣秒");
                Near(after.GrenadeRemaining,before.GrenadeRemaining,"手雷暂停扣秒");
                world.Paused = false; world.Advance(.1); Need(pulses > 0,"继续后未恢复显示边界"); world.End();
            });
            Check("隐藏 HUD 只取消自身任务，不取消真实冷却", () =>
            {
                var world = World(); using var run = Skills(world); int pulses = 0;
                var clock = new SurvivalSkillHUDClock(run,()=>++pulses); Need(run.TryDodge(),"闪避失败");
                clock.Dispose(); double end = run.DodgeCooldownEndsAt;
                Need(!run.TryDodge(),"HUD 释放错误清掉冷却"); world.Advance(end);
                Need(pulses == 0 && run.TryDodge(),"原技能就绪被取消或旧显示仍触发"); world.End();
            });
            Check("显示回调内关闭后不重新预约", () =>
            {
                var world = World(); using var run = Skills(world); int pulses = 0;
                SurvivalSkillHUDClock clock = null;
                clock = new SurvivalSkillHUDClock(run,()=>{++pulses;clock.Dispose();});
                Need(run.TryDodge(),"闪避失败"); world.Advance(run.DodgeCooldownEndsAt);
                Need(pulses == 1,"关闭后的回调复活"); world.End();
            });
            Check("旧局释放后不能取消新局显示预约", () =>
            {
                var oldWorld = World(); using var oldRun = Skills(oldWorld); int oldCount = 0, nextCount = 0;
                var oldClock = new SurvivalSkillHUDClock(oldRun,()=>++oldCount); Need(oldRun.TryDodge(),"旧局未启动");
                oldClock.Dispose(); oldRun.Dispose(); oldWorld.End();
                var nextWorld = World(); using var nextRun = Skills(nextWorld);
                using var nextClock = new SurvivalSkillHUDClock(nextRun,()=>++nextCount); Need(nextRun.TryDodge(),"新局未启动");
                oldClock.Dispose(); nextWorld.Advance(.11);
                Need(oldCount == 0 && nextCount == 1,"新旧时域或句柄串联"); nextWorld.End();
            });
            Check("就绪不显示负值，小数边界稳定且保留原图标枚举", () =>
            {
                Need(SurvivalSkillHUDReading.Seconds(0)=="" && SurvivalSkillHUDReading.Seconds(-1)=="","就绪显示残留数字");
                Need(SurvivalSkillHUDReading.Seconds(.30000000000000004)=="0.3秒","浮点尾差导致跳秒");
                Need(SurvivalSkillHUDReading.Seconds(.01)=="0.1秒","短冷却被画成就绪");
                Need((int)SurvivalEffectSymbol.Shield==7 && (int)SurvivalEffectSymbol.Stun==10,"追加图形改变既有资源编号");
            });
            Need(files.All(x=>x.Value==ReadShared("Assets/CombatConfig/Tables/"+x.Key)),"检查期间配置改变，请按最新配置重跑");
            Console.WriteLine("PASS TOTAL "+_passed); return 0;
        }
        catch(Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
