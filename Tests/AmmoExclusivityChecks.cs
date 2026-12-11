using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GamePlayArchitecture.Combat;
using LifeSurvivor;

// 检查实际候选规则、单弹种快照与成长保留；不代替 Unity 提交、碰撞或数值平衡验收。
internal static class AmmoExclusivityChecks
{
    private static CombatCatalog _catalog;
    private static int _passed;

    private static void Need(bool ok, string message)
    {
        if (!ok)
        {
            throw new Exception(message);
        }
    }

    private static void Near(double a, double b, string message) => Need(Math.Abs(a - b) < 1e-7, message + ": " + a + " != " + b);

    private static void Check(string name, Action action)
    {
        action();
        ++_passed;
        Console.WriteLine("PASS " + name);
    }

    private static CombatWorld World() => new CombatWorld(_catalog, new CombatRandom(73));

    private static Combatant Tank(CombatWorld world) => world.Spawn("enemy", beforeFill: x => x.Buffs.Apply(new BuffSpec(
        "buff.roundScaling", x.Capture(), new EffectExecution(), "test.health", parameters: new Dictionary<string, double>
        {
            {
            "HealthGrowth",
            100
            },
            {
            "DamageGrowth",
            0
            }
        })));

    private static void Grow(Combatant owner, AutoWeapon weapon, string id, int level = 1)
        => Need(owner.Buffs.ApplyGrowth(id, level, owner.Capture(weapon.Instance), weapon.Instance).Applied, "成长未提交 " + id);

    private static ProjectileDelivery Shot(Combatant owner, AutoWeapon weapon, Geometry geometry = null)
        => new ProjectileDelivery(owner, weapon.Instance, weapon.Skill, geometry: geometry);

    private static ActiveBuffView Effect(Combatant owner, string id)
    {
        Need(owner.Buffs.TryGet(id, out var effect), "缺少效果 " + id);
        return effect;
    }

    private sealed class Geometry : IAmmunitionGeometry
    {
        public CombatTarget[] Targets = Array.Empty<CombatTarget>();
        public int Blasts;

        public IEnumerable<CombatTarget> TargetsInRadius(double radius) => Targets;

        public void Knockback(CombatTarget target, long handle, double speed, bool radial)
        {
        }

        public void Explosion(double radius) => ++Blasts;

        public ILightningChainPresentation BeginLightning(CombatTarget target) => null;
    }

    public static int Main()
    {
        try
        {
            _catalog = new CombatCatalog(CombatCsv.Read(CombatCsv.FileNames.ToDictionary(x => x, x => File.ReadAllText("Assets/CombatConfig/Tables/" + x))));
            Check("开局五种可选 选定任意一种后全部解锁卡退出 仅开放自身专属", () =>
{
    var defs = _catalog.All<GrowthDefinition>().ToArray();
    var unlocks = defs.Where(x => !string.IsNullOrEmpty(x.UnlockWeapon)).ToArray();
    Need(unlocks.Length == 5 && unlocks.All(x => RunGrowthRules.CanChoose(x, 0, null)), "开局缺少弹种");
    Need(defs.Where(x => !string.IsNullOrEmpty(x.RequiredWeapon)).All(x => !RunGrowthRules.CanChoose(x, 0, null)), "未选弹种开放专属");
    foreach (var selected in unlocks)
    {
        Need(unlocks.All(x => !RunGrowthRules.CanChoose(x, 0, selected.UnlockWeapon)), "其他或相同弹种仍可解锁");
        foreach (var branch in defs.Where(x => !string.IsNullOrEmpty(x.RequiredWeapon)))
        {
            Need(RunGrowthRules.CanChoose(branch, 0, selected.UnlockWeapon) == (branch.RequiredWeapon == selected.UnlockWeapon), "专属前置不匹配");
        }

        foreach (var id in new[]
        {
            "growth.damage",
            "growth.frequency",
            "growth.multishot"
        })
        {
            Need(RunGrowthRules.CanChoose(_catalog.Get<GrowthDefinition>(id), 0, selected.UnlockWeapon), "通用强化被屏蔽");
        }
    }
});
            Check("旧解锁候选重新校验会拒绝 等级上限保留 角标累计不决定换弹", () =>
{
    var fire = _catalog.Get<GrowthDefinition>("growth.ammo.fire");
    var electric = _catalog.Get<GrowthDefinition>("growth.ammo.electric");
    Need(RunGrowthRules.CanChoose(electric, 0, null), "初始候选缺失");
    Need(!RunGrowthRules.CanChoose(electric, 0, fire.UnlockWeapon), "旧候选绕过锁定");
    foreach (var branch in _catalog.All<GrowthDefinition>().Where(x => x.RequiredWeapon == fire.UnlockWeapon))
    {
        Need(!RunGrowthRules.CanChoose(branch, branch.LevelCap, fire.UnlockWeapon), "满级仍可提交");
    }

    var levels = new Dictionary<string, int>
    {
        {
        fire.Id,
        1
        },
        {
        "growth.ammo.burnTime",
        2
        },
        {
        "growth.ammo.burnDamage",
        1
        },
        {
        "growth.damage",
        99
        }
    };
    Near(RunGrowthRules.TotalLevel(_catalog.All<GrowthDefinition>(), levels, fire.UnlockWeapon), 4, "角标混入通用等级");
});
            Check("出膛只捕获实际武器弹种 外来解锁 Buff 不能合成其他效果", () =>
{
    foreach (var kind in new[]
    {
        "fire",
        "electric",
        "frost",
        "armor",
        "explosive"
    })
    {
        var world = World();
        var player = world.Spawn("player");
        using var weapon = new AutoWeapon(player, "weapon.ammo." + kind);
        // 故意注入所有解锁以验证核心隔离，不代表合法的游戏获取流程。
        foreach (var other in new[]
        {
            "fire",
            "electric",
            "frost",
            "armor",
            "explosive"
        })
        {
            Grow(player, weapon, "growth.ammo." + other);
        }

        var shot = Shot(player, weapon);
        var expected = _catalog.All<AmmunitionDefinition>().Single(x => x.Skill == weapon.Skill.Id).Kind;
        foreach (var data in _catalog.All<AmmunitionDefinition>())
        {
            Need(shot.Ammunition.Has(data.Kind) == (data.Kind == expected), "合成了其他弹种");
        }

        Need(shot.Ammunition.UnlimitedPierce == (kind == "armor"), "非穿甲弹取得无限穿透");
        world.End();
    }
});
            Check("基础弹不读取解锁标记 选弹前已发出的弹保持基础命中", () =>
{
    var world = World();
    var player = world.Spawn("player");
    var starter = new AutoWeapon(player, "weapon.starter");
    var before = Shot(player, starter);
    Grow(player, starter, "growth.ammo.fire");
    Need(Shot(player, starter).Ammunition == null, "基础武器偷取解锁效果");
    starter.Dispose();
    using var fire = new AutoWeapon(player, "weapon.ammo.fire");
    var after = Shot(player, fire);
    var a = Tank(world);
    var b = Tank(world);
    Need(before.TryHit(a.Target) && after.TryHit(b.Target), "换弹后旧弹失效");
    Need(!a.Buffs.TryGet("buff.ammoBurn", out _), "旧基础弹被修改");
    Effect(b, "buff.ammoBurn");
    world.End();
});
            Check("选定穿甲保留通用永久成长与冷却 穿甲倍率不影响独立技能", () =>
{
    var world = World();
    var player = world.Spawn("player");
    var old = new AutoWeapon(player, "weapon.starter");
    player.Buffs.ApplyGrowth("growth.permanentDamage", 2, player.Capture());
    Grow(player, old, "growth.damage", 4);
    Grow(player, old, "growth.frequency", 2);
    Grow(player, old, "growth.multishot", 2);
    double baseline = player.Capture(old.Instance).Attack;

    double independent = player.Capture().Attack;
    double count = player.Stats.Get(StatRole.ProjectileCount, old.Instance);
    old.RestoreProgress(.4);
    double progress = old.Progress;
    old.Dispose();
    using var armor = new AutoWeapon(player, "weapon.ammo.armor");
    armor.RestoreProgress(progress);
    Grow(player, armor, "growth.damage", 4);
    Grow(player, armor, "growth.frequency", 2);
    Grow(player, armor, "growth.multishot", 2);
    Grow(player, armor, "growth.ammo.armor");
    Near(armor.Progress, .4, "换弹重置冷却");
    Near(player.Capture(armor.Instance).Attack, baseline * 1.5, "通用永久加成丢失或倍率重复");
    Near(player.Stats.Get(StatRole.ProjectileCount, armor.Instance), count, "多发丢失");
    Near(armor.Range, 9, "穿甲射程丢失");
    Near(player.Capture().Attack, independent, "影响独立技能");
    world.End();
});
            Check("专属升级只影响新弹 原燃烧快照与类型保持", () =>
{
    var world = World();
    var player = world.Spawn("player");
    using var weapon = new AutoWeapon(player, "weapon.ammo.fire");
    Grow(player, weapon, "growth.ammo.fire");
    var before = Shot(player, weapon);
    Grow(player, weapon, "growth.ammo.burnTime", 2);
    var after = Shot(player, weapon);
    var a = Tank(world);
    var b = Tank(world);
    before.TryHit(a.Target);
    after.TryHit(b.Target);
    Near(Effect(a, "buff.ammoBurn").RemainingAt(0), 3, "旧弹读取新时长");
    Near(Effect(b, "buff.ammoBurn").RemainingAt(0), 5, "新弹未读取升级");
    Need(before.Ammunition.Kind == AmmunitionKind.Fire && after.Ammunition.Kind == AmmunitionKind.Fire, "专属升级换弹种");
    world.End();
});
            Check("榴弹首触回收 范围目标去重 不取得穿透或其他元素", () =>
{
    var world = World();
    var player = world.Spawn("player");
    using var weapon = new AutoWeapon(player, "weapon.ammo.explosive");
    Grow(player, weapon, "growth.ammo.explosive");
    var a = Tank(world);
    var b = Tank(world);
    var view = new Geometry
    {
        Targets = new[]
        {
            a.Target,
            b.Target,
            b.Target,
            player.Target
        }
    };
    double hp = a.Health;

    double other = b.Health;
    var shot = Shot(player, weapon, view);
    Need(shot.TryHit(a.Target), "没有触爆");
    Near(hp - a.Health, shot.Attack.Attack, "接触与范围重复伤害");
    Near(other - b.Health, shot.Attack.Attack, "范围目标重复伤害");
    Need(shot.Ended && !shot.TryHit(b.Target) && view.Blasts == 1, "榴弹继续穿透触爆");
    foreach (var enemy in new[]
    {
        a,
        b
    })
    {
        foreach (var id in new[]
        {
            "buff.ammoBurn",
            "buff.ammoArc",
            "buff.ammoSlow"
        })
        {
            Need(!enemy.Buffs.TryGet(id, out _), "榴弹混入元素");
        }
    }

    world.End();
});
            Check("结束清空状态计时 新局基础弹与候选恢复 旧弹拒绝新出生", () =>
{
    var old = World();
    var player = old.Spawn("player");
    using var fire = new AutoWeapon(player, "weapon.ammo.fire");
    var target = Tank(old);
    var shot = Shot(player, fire);
    shot.TryHit(target.Target);
    Effect(target, "buff.ammoBurn");
    var stale = Shot(player, fire);
    old.End();
    Need(old.Timers.Count == 0, "旧局燃烧计时残留");
    var fresh = World();
    var next = fresh.Spawn("player");
    using var starter = new AutoWeapon(next, "weapon.starter");
    Need(Shot(next, starter).Ammunition == null, "新局不是基础弹");
    Need(!stale.TryHit(Tank(fresh).Target), "旧弹命中新局");
    Need(_catalog.All<GrowthDefinition>().Where(x => !string.IsNullOrEmpty(x.UnlockWeapon)).All(x => RunGrowthRules.CanChoose(x, 0, null)), "新局候选仍被锁定");
    fresh.End();
});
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
