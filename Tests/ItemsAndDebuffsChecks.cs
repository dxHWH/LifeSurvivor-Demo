using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GamePlayArchitecture.Combat;
using LifeSurvivor;

// 独立托管检查只验证正式逻辑的领取、生命周期、配置和显示快照；不评估强弱或实际 Unity 场景表现。
internal static class ItemsAndDebuffsChecks
{
    private static CombatCatalog _catalog;
    private static int _passed;
    private static void Need(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static void Near(double a, double b, string message) => Need(Math.Abs(a - b) < 1e-8, message);
    private static void Check(string name, Action action) { action(); ++_passed; Console.WriteLine("PASS " + name); }
    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream); return reader.ReadToEnd();
    }
    private static CombatWorld World() => new CombatWorld(_catalog, new CombatRandom(73));
    private static SupplyPickup Supply(Combatant player, string id = "supply.medkit") =>
        new SupplyPickup(_catalog.Get<SupplyDefinition>(id), player.Identity.Session);
    private static ActiveBuffView[] Effects(Combatant player, string id) => player.Buffs.GetActiveEffects().Where(x => x.Definition.Id == id).ToArray();
    private static void Hurt(Combatant player, Combatant enemy) => player.Buffs.Apply("buff.projectileDamage", enemy.Capture(), new EffectExecution(), "test-hit");
    private static void Spit(Combatant player, Combatant enemy, EffectExecution token = null) =>
        SkillExecutor.Execute(_catalog.Get<SkillDefinition>("skill.poisonSpit"), SkillTrigger.Hit,
            enemy.Target, player.Target, enemy.Capture(), token ?? new EffectExecution());
    private static void Invalid(Action<List<Definition>> mutation, string message, List<Definition> original)
    {
        var values = original.Select(x => x.Copy()).ToList(); mutation(values);
        Need(CombatCatalog.Validate(values).Count > 0, message);
    }
    public static int Main(string[] args)
    {
        try
        {
            var files = CombatCsv.FileNames.ToDictionary(x => x, x => ReadShared(Path.Combine("Assets/CombatConfig/Tables", x)));
            var definitions = CombatCsv.Read(files); _catalog = new CombatCatalog(definitions);
            Check("正式配置引用和既有金币经验奖励", () =>
            {
                Need(files.ContainsKey("supplies.csv") && files.ContainsKey("supply_drops.csv"), "缺少正式表");
                Need(_catalog.All<SupplyDefinition>().Count(x => x.Reward == SupplyReward.Buff) == 2, "Buff 补给定义不完整");
                var normal = _catalog.Get<DropTableDefinition>("drop.normal");
                Need(normal.Experience == 1 && normal.Gold == 1 && normal.GoldChance == .25, "改变既有普通奖励");
                Need(_catalog.Get<DropTableDefinition>("drop.elite").Gold == 5 && _catalog.Get<DropTableDefinition>("drop.boss").Gold == 20, "改变 Boss 奖励");
                Need(normal.Supplies.Count(x => x.Supply == "supply.medkit") == 1 && _catalog.Get<DropTableDefinition>("drop.elite").Supplies.Single().Chance == 1, "没有正式补给来源");
            });
            Check("无效补给和叠加策略阻止整批配置提交", () =>
            {
                Invalid(v => v.OfType<SupplyDefinition>().First().Buff = "missing.buff", "漏校验效果引用", definitions);
                Invalid(v => v.OfType<DropTableDefinition>().First(x => x.Supplies.Length > 0).Supplies[0].Supply = "missing.supply", "漏校验补给引用", definitions);
                Invalid(v => v.OfType<DropTableDefinition>().First(x => x.Supplies.Length > 0).Supplies[0].Chance = double.NaN, "漏校验非有限概率", definitions);
                Invalid(v => v.OfType<DropTableDefinition>().First(x => x.Supplies.Length > 0).Supplies[0].Count = 0, "漏校验掉落数量", definitions);
                Invalid(v => { var d = v.OfType<DropTableDefinition>().First(x => x.Supplies.Length > 0); d.Supplies = new[] { d.Supplies[0], d.Supplies[0].Copy() }; }, "漏校验重复掉落行", definitions);
                Invalid(v => v.OfType<SupplyDefinition>().Single(x => x.Id == "supply.medkit").Buff = "buff.stimulant", "满血限制指向非治疗", definitions);
                Invalid(v => v.OfType<BuffDefinition>().Single(x => x.Id == "buff.stimulant").Modifiers[0].Scope = ModifierScope.WeaponInstance, "目标唯一混入武器专属范围", definitions);
            });
            Check("Catalog 深拷贝补给与掉落子行", () =>
            {
                var source = definitions.Select(x => x.Copy()).ToList(); var catalog = new CombatCatalog(source);
                source.OfType<DropTableDefinition>().Single(x => x.Id == "drop.normal").Supplies[0].Supply = "changed";
                source.OfType<SupplyDefinition>().First().Buff = "changed";
                Need(catalog.Get<DropTableDefinition>("drop.normal").Supplies[0].Supply == "supply.medkit", "共享掉落子行");
                Need(catalog.All<SupplyDefinition>().All(x => x.Buff != "changed"), "共享补给定义");
            });
            Check("正式 CSV 写出再读保留补给子表和叠加策略", () =>
            {
                var roundtrip = new CombatCatalog(CombatCsv.Read(CombatCsv.Write(definitions)));
                Need(roundtrip.Get<DropTableDefinition>("drop.normal").Supplies.Count(x => x.Supply == "supply.medkit") == 1, "掉落子表往返丢失");
                Need(roundtrip.Get<SupplyDefinition>("supply.medkit").RequiresMissingHealth, "满血规则往返丢失");
                Need(roundtrip.Get<BuffDefinition>("buff.poisonSlow").Stacking == BuffStackingPolicy.UniquePerTarget, "目标唯一策略往返丢失");
            });
            Check("满血不消费急救包，受伤后同一份可领取", () =>
            {
                var world = World(); var player = world.Spawn("player"); var enemy = world.Spawn("enemy"); var item = Supply(player);
                Need(!item.CanCollect(player.Target) && item.TryCollect(player.Target) == null, "满血消耗补给");
                Hurt(player, enemy); int effects = player.Buffs.Count; var healed = item.TryCollect(player.Target);
                Need(healed != null && healed.Healing > 0 && player.Health <= player.MaximumHealth, "治疗没有提交或溢出上限");
                Need(player.Buffs.Count == effects && Effects(player, "buff.supplyHeal").Length == 0, "即时治疗生成常驻状态"); world.End();
            });
            Check("生命通知重入与重复领取只治疗一次", () =>
            {
                var world = World(); var player = world.Spawn("player"); var enemy = world.Spawn("enemy"); Hurt(player, enemy);
                var item = Supply(player); int callbacks = 0;
                player.HealthChanged += () => { ++callbacks; Need(item.TryCollect(player.Target) == null, "通知重入重复领取"); };
                Need(item.TryCollect(player.Target)?.Healing > 0, "首次治疗失败");
                Need(callbacks == 1 && item.TryCollect(player.Target) == null, "重复领取改变生命"); world.End();
            });
            Check("暂停不领取也不消耗票据", () =>
            {
                var world = World(); var player = world.Spawn("player"); var item = Supply(player, "supply.stimulant");
                world.Paused = true; Need(item.TryCollect(player.Target) == null, "暂停领取了补给");
                world.Paused = false; Need(item.TryCollect(player.Target)?.Applied == true, "暂停拒绝消费了票据"); world.End();
            });
            Check("退休票据失效，新租用票据独立", () =>
            {
                var world = World(); var player = world.Spawn("player"); var old = Supply(player, "supply.stimulant"); old.Retire();
                var fresh = Supply(player, "supply.stimulant");
                Need(old.TryCollect(player.Target) == null && fresh.TryCollect(player.Target)?.Applied == true, "池租用票据串用");
                Need(old.TryCollect(player.Target) == null, "旧票据被新租用复活"); world.End();
            });
            Check("兴奋剂作用所有自动武器并保留局内永久贡献", () =>
            {
                var world = World(); var player = world.Spawn("player"); var weapon = _catalog.Get<WeaponDefinition>("weapon.starter");
                long first = player.Stats.AddWeapon(weapon.Stats);
                player.Buffs.ApplyGrowth("growth.frequency", 2, player.Capture(first), first);
                player.Buffs.ApplyGrowth("growth.permanentDamage", 1, player.Capture());
                double before = player.Stats.Get(StatRole.AttackFrequency, first), attack = player.Stats.Get(StatRole.Attack, first);
                Supply(player, "supply.stimulant").TryCollect(player.Target);
                Need(player.Stats.Get(StatRole.AttackFrequency, first) > before, "未提高现有武器频率");
                long next = player.Stats.AddWeapon(weapon.Stats); double boosted = player.Stats.Get(StatRole.AttackFrequency, next);
                world.Advance(10);
                Near(player.Stats.Get(StatRole.AttackFrequency, first), before, "到期丢失原攻速成长");
                Near(player.Stats.Get(StatRole.Attack, first), attack, "到期丢失永久伤害");
                Need(player.Stats.Get(StatRole.AttackFrequency, next) < boosted, "后续武器未共享临时增益"); world.End();
            });
            Check("重复兴奋剂刷新一份效果，暂停冻结原到期时刻", () =>
            {
                var world = World(); var player = world.Spawn("player"); Supply(player, "supply.stimulant").TryCollect(player.Target);
                long handle = Effects(player, "buff.stimulant").Single().Handle;
                world.Advance(3); Supply(player, "supply.stimulant").TryCollect(player.Target);
                var effect = Effects(player, "buff.stimulant").Single(); Need(effect.Handle == handle, "重复拾取产生新层"); Near(effect.ExpiresAt, 13, "未刷新完整时长");
                world.Paused = true; world.Advance(100); Near(world.Time, 3, "暂停推进时间");
                world.Paused = false; world.Advance(9); Need(Effects(player, "buff.stimulant").Length == 1, "恢复后提前到期");
                world.Advance(1); Need(Effects(player, "buff.stimulant").Length == 0, "到期残留"); world.End();
            });
            Check("毒液只在实际扣血后迟缓，无敌命中不刷新", () =>
            {
                var world = World(); var player = world.Spawn("player"); var enemy = world.Spawn("spitter");
                double speed = player.Stats.Get(StatRole.MoveSpeed); var token = new EffectExecution(); Spit(player, enemy, token);
                Need(player.Stats.Get(StatRole.MoveSpeed) < speed, "有效命中未减速");
                double expires = Effects(player, "buff.poisonSlow").Single().ExpiresAt;
                world.Advance(.1); Spit(player, enemy); Spit(player, enemy, token);
                Near(Effects(player, "buff.poisonSlow").Single().ExpiresAt, expires, "无敌/重复命中延长迟缓"); world.End();
            });
            Check("不同喷毒怪刷新同一迟缓，保留真实最新来源", () =>
            {
                var world = World(); var player = world.Spawn("player"); var a = world.Spawn("spitter"); var b = world.Spawn("spitter");
                Spit(player, a); long handle = Effects(player, "buff.poisonSlow").Single().Handle;
                world.Advance(.6); Spit(player, b); var effect = Effects(player, "buff.poisonSlow").Single();
                Need(effect.Handle == handle && effect.Source.Equals(b.Identity), "跨来源叠层或丢失归属"); Near(effect.ExpiresAt, 2.6, "跨来源没有刷新");
                b.Invalidate(); world.Advance(1.9); Need(Effects(player, "buff.poisonSlow").Length == 1, "来源退休提前解除");
                world.Advance(.1); Need(Effects(player, "buff.poisonSlow").Length == 0, "迟缓未到期解除"); world.End();
            });
            Check("旧 Buff 默认来源隔离保持不变", () =>
            {
                var world = World(); var player = world.Spawn("player"); var a = world.Spawn("enemy"); var b = world.Spawn("enemy");
                player.Buffs.Apply("demo.slow", a.Capture(), new EffectExecution(), "a");
                player.Buffs.Apply("demo.slow", b.Capture(), new EffectExecution(), "b");
                Need(Effects(player, "demo.slow").Length == 2, "默认策略被改成全来源合并"); world.End();
            });
            Check("主动移除只撤销对应贡献和计时", () =>
            {
                var world = World(); var player = world.Spawn("player"); var enemy = world.Spawn("enemy");
                double speed = player.Stats.Get(StatRole.MoveSpeed);
                player.Buffs.ApplyGrowth("growth.permanentHealth", 1, player.Capture());
                var slow = player.Buffs.Apply("buff.poisonSlow", enemy.Capture(), new EffectExecution(), "slow");
                Need(player.Buffs.Remove(slow.Handle) && !player.Buffs.Remove(slow.Handle), "移除不幂等");
                Near(player.Stats.Get(StatRole.MoveSpeed), speed, "移除未恢复速度");
                Need(world.Timers.Count == 0 && Effects(player, "buff.growth.permanentHealth").Length == 1, "移除影响永久贡献或残留计时"); world.End();
            });
            Check("死亡清空效果和后续回调，尸体不领取", () =>
            {
                var world = World(); var player = world.Spawn("player"); var enemy = world.Spawn("enemy");
                Supply(player, "supply.stimulant").TryCollect(player.Target); var item = Supply(player);
                var lethal = new AttackSnapshot(enemy.Identity, enemy.Faction, 1e6, 0, 1);
                player.Buffs.Apply("buff.projectileDamage", lethal, new EffectExecution(), "fatal");
                Need(!player.IsAlive && player.Buffs.Count == 0 && world.Timers.Count == 0 && item.TryCollect(player.Target) == null, "死亡后残留效果/领取"); world.End();
            });
            Check("结束并重开隔离旧会话、来源和领取票据", () =>
            {
                var old = World(); var player = old.Spawn("player"); var enemy = old.Spawn("enemy"); var item = Supply(player, "supply.stimulant");
                var attack = enemy.Capture(); Supply(player, "supply.stimulant").TryCollect(player.Target); old.End(); old.End();
                Need(old.Timers.IsDisposed && old.Timers.Count == 0 && player.Buffs.Count == 0, "会话结束清理失败");
                var next = World(); var fresh = next.Spawn("player"); Need(next.Time == 0 && !fresh.Identity.Equals(player.Identity), "新局身份或时间残留");
                Need(item.TryCollect(fresh.Target) == null, "旧物品进入新局");
                Need(!fresh.Buffs.Apply("buff.poisonSlow", attack, new EffectExecution(), "old").Applied, "旧来源进入新局"); next.End();
            });
            Check("UI 读取同一权威实例与到期信息，刷新不伪装叠层", () =>
            {
                var world = World(); var player = world.Spawn("player"); int added = 0, refreshed = 0, removed = 0;
                player.Buffs.Changed += change => { if (change.Kind == BuffChangeKind.Added) ++added; if (change.Kind == BuffChangeKind.Refreshed) ++refreshed; if (change.Kind == BuffChangeKind.Removed) ++removed; };
                Supply(player, "supply.stimulant").TryCollect(player.Target); world.Advance(1); Supply(player, "supply.stimulant").TryCollect(player.Target);
                var row = SurvivalEffectReader.Read(player.Buffs.GetActiveEffects(), Array.Empty<GrowthDefinition>(), Array.Empty<GrowthDefinition>(), null, null).Single();
                Need(row.BuffId == "buff.stimulant" && row.Effects.Length == 1 && row.Timed, "状态行身份或层数错误"); Near(row.ExpiresAt, 11, "显示使用另一份期限");
                world.Advance(10); Need(added == 1 && refreshed == 1 && removed == 1, "事件次数/到期通知错误"); world.End();
            });
            Need(files.All(x => x.Value == ReadShared(Path.Combine("Assets/CombatConfig/Tables", x.Key))), "运行期间配置变化，需要重跑检查");
            string output = args.Length > 0 ? args[0] : "Builds/Items-Debuffs";
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, "Catalog.json"), JsonSerializer.Serialize(definitions.Cast<object>().ToArray(),
                new JsonSerializerOptions { IncludeFields = true, WriteIndented = true }));
            Console.WriteLine("PASS TOTAL " + _passed); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
