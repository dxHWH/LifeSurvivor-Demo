using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GamePlayArchitecture.Combat;
using LifeSurvivor;

// 检查正式托管实现的技能准入、效果、消耗事务与计时；不做数值平衡或模拟 Unity 原生物理。
internal static class PlayerSkillChecks
{
    private static CombatCatalog _catalog;
    private static List<Definition> _definitions;
    private static int _passed;
    private static void Need(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Near(double a, double b, string message) => Need(Math.Abs(a - b) < 1e-7, message + ": " + a + " / " + b);
    private static void Check(string name, Action action) { action(); ++_passed; Console.WriteLine("PASS " + name); }
    private static CombatWorld World() => new CombatWorld(_catalog, new CombatRandom(19));
    private static PlayerSkillRuntime Skills(Combatant source) => new PlayerSkillRuntime(source, _catalog.Get<PlayerSkillDefinition>("player.skills"));
    private static SupplyPickup Supply(Combatant source) => new SupplyPickup(_catalog.Get<SupplyDefinition>("supply.fragGrenade"), source.Identity.Session);
    private static bool Has(Combatant source, string id) => source.Buffs.GetActiveEffects().Any(x => x.Definition.Id == id);
    private static void Hit(Combatant target, Combatant attacker) => target.Buffs.Apply("buff.projectileDamage", attacker.Capture(), new EffectExecution(), "hit");
    private static void Invalid(Action<List<Definition>> edit)
    {
        var copy = _definitions.Select(x => x.Copy()).ToList(); edit(copy);
        Need(CombatCatalog.Validate(copy).Count > 0, "非法配置未被拒绝");
    }
    public static int Main(string[] args)
    {
        try
        {
            var files = CombatCsv.FileNames.ToDictionary(x => x, x => File.ReadAllText("Assets/CombatConfig/Tables/" + x));
            _definitions = CombatCsv.Read(files); _catalog = new CombatCatalog(_definitions);
            Check("正式 CSV 往返与补给配置", () =>
            {
                var roundtrip = new CombatCatalog(CombatCsv.Read(CombatCsv.Write(_definitions)));
                var settings = roundtrip.Get<PlayerSkillDefinition>("player.skills");
                Need(settings.GrenadeInitial == 3 && settings.GrenadeCapacity == 5, "初始数量或上限不符");
                Need(roundtrip.Get<SupplyDefinition>("supply.fragGrenade").Reward == SupplyReward.FragGrenade, "补给类型丢失");
                var normal = roundtrip.Get<DropTableDefinition>("drop.normal");
                Need(normal.Supplies.Any(x => x.Supply == "supply.fragGrenade") && normal.Supplies.Any(x => x.Supply == "supply.medkit"), "新旧补给来源丢失");
                Need(normal.Experience == 1 && normal.Gold == 1 && normal.GoldChance == .25, "改变旧经验金币");
            });
            Check("无敌期限错配和非法库存配置阻止导入", () =>
            {
                Invalid(x => x.OfType<BuffDefinition>().Single(v => v.Id == "buff.playerDodgeInvulnerability").Duration = .5);
                Invalid(x => x.OfType<PlayerSkillDefinition>().Single().GrenadeInitial = 99);
                Invalid(x => x.OfType<PlayerSkillDefinition>().Single().GrenadeFlightSeconds = 0);
                Invalid(x => x.OfType<SupplyDefinition>().Single(v => v.Id == "supply.fragGrenade").Buff = "buff.levelHeal");
                Invalid(x => x.OfType<SupplyDefinition>().Single(v => v.Id == "supply.fragGrenade").Amount = 0);
            });
            Check("闪避无敌拒绝伤害与毒液迟缓", () =>
            {
                var world = World(); var player = world.Spawn("player"); var enemy = world.Spawn("spitter"); using var skills = Skills(player);
                double hp = player.Health, speed = player.Stats.Get(StatRole.MoveSpeed);
                Need(skills.TryDodge() && skills.IsDodging, "闪避未启动");
                SkillExecutor.Execute(_catalog.Get<SkillDefinition>("skill.poisonSpit"), SkillTrigger.Hit, enemy.Target, player.Target, enemy.Capture(), new EffectExecution());
                Near(player.Health, hp, "闪避期间受到伤害"); Need(!Has(player, "buff.poisonSlow"), "闪避期间附加迟缓");
                Near(player.Stats.Get(StatRole.MoveSpeed), speed, "闪避污染普通移动属性");
                world.Advance(.21); Need(!skills.IsDodging && !player.Buffs.IsInvulnerable, "闪避到期未清理");
                Hit(player, enemy); Need(player.Health < hp, "无敌残留"); world.End();
            });
            Check("闪避暂停冻结与冷却拒绝重入", () =>
            {
                var world = World(); var player = world.Spawn("player"); using var skills = Skills(player);
                Need(skills.TryDodge() && !skills.TryDodge(), "同次闪避被重复接受"); world.Advance(.1);
                world.Paused = true; world.Advance(50); Need(skills.IsDodging && player.Buffs.IsInvulnerable, "暂停推进了无敌");
                world.Paused = false; world.Advance(.11); Need(!skills.IsDodging && !skills.TryDodge(), "冷却提前结束");
                world.Advance(2); Need(skills.TryDodge(), "冷却后不能再次使用"); world.End();
            });
            Check("取消闪避保留独立受伤无敌", () =>
            {
                var world = World(); var player = world.Spawn("player"); var enemy = world.Spawn("enemy"); Hit(player, enemy);
                using var skills = Skills(player); Need(skills.TryDodge(), "未启动");
                Need(player.Abilities.Cancel(skills.DodgeAbility), "不能取消");
                Need(!skills.IsDodging && !Has(player, "buff.playerDodgeInvulnerability") && Has(player, "buff.hurtInvulnerability"), "移除了其他来源无敌"); world.End();
            });
            Check("投递失败和异常不扣弹不开始冷却", () =>
            {
                var world = World(); var player = world.Spawn("player"); using var skills = Skills(player);
                Need(!skills.TryThrow(_ => false) && skills.Grenades == 3 && skills.GrenadeCooldownEndsAt == 0, "失败仍扣弹或冷却");
                try { skills.TryThrow(_ => throw new InvalidOperationException("delivery")); throw new Exception("没有抛出投递错误"); }
                catch (InvalidOperationException error) { Need(error.Message == "delivery", "错误被替换"); }
                Need(skills.Grenades == 3 && skills.GrenadeCooldownEndsAt == 0, "异常没有恢复预留");
                Need(skills.TryThrow(_ => true) && skills.Grenades == 2, "异常后不能再次投递"); world.End();
            });
            Check("成功投掷一次扣一颗，重复请求受冷却限制", () =>
            {
                var world = World(); var player = world.Spawn("player"); using var skills = Skills(player);
                int sent = 0; bool Deliver(AbilityExecution run) { ++sent; Need(!skills.TryThrow(_ => true), "投递回调重入成功"); return true; }
                Need(skills.TryThrow(Deliver) && skills.Grenades == 2 && sent == 1, "消耗不正确");
                Need(!skills.TryThrow(Deliver) && sent == 1, "冷却重复投递");
                world.Advance(.36); Need(skills.TryThrow(Deliver) && skills.Grenades == 1, "第二颗未正常投递");
                world.Advance(.36); Need(skills.TryThrow(Deliver) && skills.Grenades == 0, "第三颗未正常投递");
                world.Advance(.36); Need(!skills.TryThrow(Deliver) && sent == 3, "空库存仍投递"); world.End();
            });
            Check("四到五、满额保留、消耗后同一补给可领取", () =>
            {
                var world = World(); var player = world.Spawn("player"); using var skills = Skills(player);
                Need(skills.TryReceive(SupplyReward.FragGrenade, 1, player.Target) && skills.Grenades == 4, "补充失败");
                var first = Supply(player); Need(first.TryCollectConsumable(player.Target, skills) && skills.Grenades == 5, "4到5失败");
                var waiting = Supply(player); Need(!waiting.CanCollect(player.Target, skills) && !waiting.TryCollectConsumable(player.Target, skills), "满额消费补给");
                Need(skills.TryThrow(_ => true) && waiting.TryCollectConsumable(player.Target, skills) && skills.Grenades == 5, "满额拒绝破坏了票据");
                Need(!waiting.TryCollectConsumable(player.Target, skills), "重复补充"); world.End();
            });
            Check("补给重入与通知异常不能重复领取", () =>
            {
                var world = World(); var player = world.Spawn("player"); using var skills = Skills(player); var item = Supply(player);
                Action reenter = () => Need(!item.TryCollectConsumable(player.Target, skills), "数量通知重入领取");
                skills.Changed += reenter; Need(item.TryCollectConsumable(player.Target, skills) && skills.Grenades == 4, "数量没有先提交"); skills.Changed -= reenter;
                var second = Supply(player); skills.Changed += () => throw new InvalidOperationException("listener");
                try { second.TryCollectConsumable(player.Target, skills); } catch (InvalidOperationException) { }
                Need(skills.Grenades == 5 && !second.TryCollectConsumable(player.Target, skills), "异常撤销了消费锁"); world.End();
            });
            Check("暂停、旧会话、退休票据拒绝补给", () =>
            {
                var world = World(); var player = world.Spawn("player"); using var skills = Skills(player); var item = Supply(player);
                world.Paused = true; Need(!item.TryCollectConsumable(player.Target, skills), "暂停领取"); world.Paused = false;
                var other = World(); var nextPlayer = other.Spawn("player"); using var next = Skills(nextPlayer);
                Need(!item.TryCollectConsumable(nextPlayer.Target, next) && !skills.TryReceive(SupplyReward.FragGrenade, 1, nextPlayer.Target), "跨局领取");
                item.Retire(); Need(!item.TryCollectConsumable(player.Target, skills), "退休仍领取"); world.End(); other.End();
            });
            Check("手雷引信暂停冻结，范围结算按身份去重", () =>
            {
                var world = World(); var player = world.Spawn("player"); var enemy = world.Spawn("boss"); var friend = world.Spawn("player");
                using var skills = Skills(player); GrenadeFlight flight = null; int blasts = 0, retired = 0;
                double hp = enemy.Health, friendlyHp = friend.Health;
                Need(skills.TryThrow(run =>
                {
                    flight = new GrenadeFlight(player, run.Attack, skills.Settings, f =>
                    { ++blasts; AreaDelivery.Apply(player, 0, run.Definition, new[] { enemy.Target, enemy.Target, friend.Target }, f.Attack, f.Effects); }, () => ++retired);
                    return true;
                }), "投出失败");
                world.Advance(.7); Need(blasts == 0, "提前爆炸"); world.Paused = true; world.Advance(20); Need(blasts == 0, "暂停仍爆炸");
                world.Paused = false; world.Advance(.11); Need(blasts == 1 && flight.Exploded, "没有准时爆炸");
                Near(hp - enemy.Health, 60, "同目标重复受伤"); Near(friend.Health, friendlyHp, "误伤友方");
                world.Advance(10); Need(blasts == 1 && retired == 1, "重复爆炸或重复归还"); flight.Dispose(); world.End();
            });
            Check("旧手雷退休取消回调，新租用正常引爆", () =>
            {
                var world = World(); var player = world.Spawn("player"); using var skills = Skills(player); int old = 0, next = 0;
                var first = new GrenadeFlight(player, player.Capture(), skills.Settings, _ => ++old, () => ++old);
                first.Dispose(); using var second = new GrenadeFlight(player, player.Capture(), skills.Settings, _ => ++next, () => ++next);
                world.Advance(2); Need(old == 0 && next == 2, "旧手雷回调污染新租用"); world.End();
            });
            Check("结束和重开不保留数量、无敌或延迟爆炸", () =>
            {
                var world = World(); var player = world.Spawn("player"); var skills = Skills(player); int blasts = 0;
                Need(skills.TryDodge(), "未启动闪避");
                using var flight = new GrenadeFlight(player, player.Capture(), skills.Settings, _ => ++blasts, () => { });
                skills.TryThrow(_ => true); skills.Dispose(); Need(!Has(player, "buff.playerDodgeInvulnerability"), "停用残留无敌"); world.End();
                world.Advance(20); Need(blasts == 0 && world.Timers.Count == 0, "结束残留任务");
                var nextWorld = World(); var nextPlayer = nextWorld.Spawn("player"); using var next = Skills(nextPlayer);
                Need(next.Grenades == 3 && next.TryDodge(), "新局没有复位"); nextWorld.End();
            });
            Check("独立输入门控拒绝重复、暂停前和旧局命令", () =>
            {
                var dodge = new UICommandGate(); var grenade = new UICommandGate(); var session = Guid.NewGuid();
                var d = dodge.Issue(session, SurvivalPhase.Playing); var g = grenade.Issue(session, SurvivalPhase.Playing);
                Need(dodge.TryAccept(d, session, SurvivalPhase.Playing) && grenade.TryAccept(g, session, SurvivalPhase.Playing), "两种独立操作互相吞掉");
                Need(!dodge.TryAccept(d, session, SurvivalPhase.Playing), "重复命令生效");
                d = dodge.Issue(session, SurvivalPhase.Playing); dodge.Invalidate(); Need(!dodge.TryAccept(d, session, SurvivalPhase.Playing), "暂停前旧命令复活");
                g = grenade.Issue(session, SurvivalPhase.Playing); Need(!grenade.TryAccept(g, Guid.NewGuid(), SurvivalPhase.Playing), "跨局命令生效");
            });
            Check("释放与就绪通知读取原冷却和已提交数量", () =>
            {
                var world = World(); var player = world.Spawn("player"); using var skills = Skills(player); int changes = 0;
                skills.Changed += () => { ++changes; Need(skills.Grenades == 2, "通知早于数量提交"); };
                Need(skills.TryThrow(_ => true) && changes == 1 && skills.GrenadeCooldownEndsAt > world.Time, "释放通知缺失");
                world.Advance(.36); Need(changes == 2, "缺少就绪通知"); world.End();
            });
            var options = new JsonSerializerOptions { IncludeFields = true, WriteIndented = true };
            // 每轮验证可指定独立证据目录，避免覆盖先前开发记录。
            string output = args.Length > 0 ? args[0] : "Builds/Player-Skills";
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, "Catalog.json"), JsonSerializer.Serialize(_definitions.Select(x =>
                new { Type = x.GetType().Name, Data = JsonSerializer.SerializeToElement(x, x.GetType(), options) }), options));
            Console.WriteLine("PASS TOTAL " + _passed); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
