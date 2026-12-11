using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GamePlayArchitecture.Combat;
using LifeSurvivor;

// 使用正式 CSV、战斗核心与 TimerScope 检查规则和生命周期；不评估数值强弱或代替 Unity 物理/视觉验收。
internal static class SpecialAmmoChecks
{
    private static CombatCatalog _catalog;
    private static List<Definition> _definitions;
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
        _passed++;
        Console.WriteLine("PASS " + name);
    }

    private static CombatWorld World(CombatCatalog catalog = null) => new CombatWorld(catalog ?? _catalog, new CombatRandom(73));

    private static Combatant Tank(CombatWorld world, string kind = "enemy") => world.Spawn(kind, beforeFill: target =>
        target.Buffs.Apply(new BuffSpec("buff.roundScaling", target.Capture(), new EffectExecution(), "test.health",
            parameters: new Dictionary<string, double>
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

    private static AutoWeapon Weapon(Combatant source, string kind) => new AutoWeapon(source, "weapon.ammo." + kind);

    private static ProjectileDelivery Shot(Combatant source, AutoWeapon weapon, Geometry geometry = null)
        => new ProjectileDelivery(source, weapon.Instance, weapon.Skill, geometry: geometry);

    private static ActiveBuffView Effect(Combatant target, string id)
    {
        Need(target.Buffs.TryGet(id, out var result), "缺少状态 " + id);
        return result;
    }

    private static bool Has(Combatant target, string id) => target.Buffs.TryGet(id, out _);

    private static void Grow(Combatant source, AutoWeapon weapon, string id, int level)
        => source.Buffs.ApplyGrowth("growth.ammo." + id, level, source.Capture(weapon.Instance), weapon.Instance);

    private static CombatCatalog Alter(Action<List<Definition>> change)
    {
        var copy = _definitions.Select(x => x.Copy()).ToList();
        change(copy);
        return new CombatCatalog(copy);
    }

    private sealed class Geometry : IAmmunitionGeometry
    {
        public CombatTarget[] Targets = Array.Empty<CombatTarget>();
        public int Pushes;
        public int Flashes;
        public int Blasts;
        public int Chains;
        public double Radius;

        public IEnumerable<CombatTarget> TargetsInRadius(double radius)
        {
            Radius = radius;
            return Targets;
        }

        public void Knockback(CombatTarget target, long handle, double speed, bool radial)
        {
            Need(target.Entity.Buffs.Contains(handle), "击退先于 Buff 提交");
            Pushes++;
        }

        public ILightningChainPresentation BeginLightning(CombatTarget origin) => new Chain(this);

        private sealed class Chain : ILightningChainPresentation
        {
            private readonly Geometry _owner;

            public Chain(Geometry owner)
            {
                _owner = owner;
            }

            public void Include(CombatTarget target)
            {
                _owner.Flashes++;
            }

            public void Complete()
            {
                _owner.Chains++;
            }
        }

        public void Explosion(double radius)
        {
            Blasts++;
            Radius = radius;
        }
    }

    public static int Main(string[] args)
    {
        try
        {
            var files = CombatCsv.FileNames.ToDictionary(x => x, x => File.ReadAllText(Path.Combine("Assets/CombatConfig/Tables", x)));
            _definitions = CombatCsv.Read(files);
            _catalog = new CombatCatalog(_definitions);
            Check("五种正式弹种与旧穿透强化移除", () =>
{
    Need(_catalog.All<AmmunitionDefinition>().Count() == 5, "弹种数量错误");
    Need(!_catalog.All<GrowthDefinition>().Any(x => x.Id == "growth.pierce"), "旧穿透仍在表中");
    Need(_catalog.All<GrowthDefinition>().Count(x => !string.IsNullOrEmpty(x.UnlockWeapon)) == 5, "缺少弹种卡");
    Need(_catalog.All<GrowthDefinition>().Count(x => !string.IsNullOrEmpty(x.RequiredWeapon)) == 12, "缺少专属强化");
});
            Check("CSV 往返与弹药配置深拷贝", () =>
{
    var copy = CombatCsv.Read(CombatCsv.Write(_definitions));
    var catalog = new CombatCatalog(copy);
    copy.OfType<AmmunitionDefinition>().First().Skill = "changed";
    Need(catalog.All<AmmunitionDefinition>().All(x => x.Skill != "changed"), "共享定义");
    Need(catalog.Get<BuffDefinition>("buff.ammoArc").ChargesParameter == "Charges", "次数参数丢失");
    Need(catalog.Get<CharacterDefinition>("bladeElite").ControlDurationScale == .5, "高速精英抗性丢失");
});
            Check("弹种互斥、专属前置与满级候选", () =>
{
    var fire = _catalog.Get<GrowthDefinition>("growth.ammo.fire");
    var electric = _catalog.Get<GrowthDefinition>("growth.ammo.electric");
    var burn = _catalog.Get<GrowthDefinition>("growth.ammo.burnTime");
    Need(RunGrowthRules.CanChoose(fire, 0, null) && !RunGrowthRules.CanChoose(burn, 0, null), "开局资格错误");
    var unlocked = "weapon.ammo.fire";
    Need(!RunGrowthRules.CanChoose(electric, 0, unlocked) && !RunGrowthRules.CanChoose(fire, 1, unlocked), "互斥失效或重复解锁");
    Need(RunGrowthRules.CanChoose(burn, 0, unlocked) && !RunGrowthRules.CanChoose(burn, 0, "weapon.ammo.electric"), "专属前置错误");
    Need(!RunGrowthRules.CanChoose(burn, 3, unlocked), "满级仍可选");
});
            Check("非法弹药效果契约阻止整批配置提交", () =>
{
    foreach (Action<List<Definition>> change in new Action<List<Definition>>[]
    {
                    values=>values.OfType<BuffDefinition>().Single(x=>x.Id=="buff.ammoArc").ChargesParameter="",
                    values=>values.OfType<AmmunitionDefinition>().First().Skill="missing",
                    values=>values.OfType<BuffDefinition>().Single(x=>x.Id=="buff.ammoBurn").Periodic=false,
                    values=>values.OfType<GrowthDefinition>().Single(x=>x.Id=="growth.ammo.burnTime").RequiredWeapon="missing"
    })
    {
        bool failed = false;
        try
        {
            Alter(change);
        }
        catch (ConfigurationException)
        {
            failed = true;
        }
        Need(failed, "非法弹药配置被接受");
    }
});
            Check("武器实例替换移除旧贡献并保留已发射快照", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var old = new AutoWeapon(source, "weapon.starter");
    source.Buffs.ApplyGrowth("growth.damage", 2, source.Capture(old.Instance), old.Instance);
    var shot = Shot(source, old);
    double attack = shot.Attack.Attack;
    old.Dispose();
    var next = Weapon(source, "armor");
    source.Buffs.ApplyGrowth("growth.damage", 2, source.Capture(next.Instance), next.Instance);
    Near(source.Capture(next.Instance).Attack, attack, "成长丢失或翻倍");
    var target = Tank(world);
    double health = target.Health;
    Need(shot.TryHit(target.Target), "旧弹体随旧武器丢失");
    Near(health - target.Health, attack, "出膛快照变化");
    world.End();
});
            Check("射速成长保持弹种间隔比例和冷却进度", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var starter = new AutoWeapon(source, "weapon.starter");
    var armor = Weapon(source, "armor");
    foreach (var weapon in new[]
    {
        starter,
        armor
    })
    {
        source.Buffs.ApplyGrowth("growth.frequency", 3, source.Capture(weapon.Instance), weapon.Instance);
    }

    Near(starter.Frequency / armor.Frequency, 1.5, "穿甲较慢间隔被覆盖");
    armor.RestoreProgress(.4);
    Near(armor.Progress, .4, "换武器重置冷却");
    double left = armor.Remaining;
    world.Paused = true;
    world.Advance(20);
    Near(armor.Remaining, left, "暂停推进射击冷却");
    world.End();
});
            Check("燃烧单份刷新保持每秒跳伤节奏", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "fire");
    var enemy = Tank(world);
    Shot(source, weapon).TryHit(enemy.Target);
    long handle = Effect(enemy, "buff.ammoBurn").Handle;
    world.Advance(.6);
    Shot(source, weapon).TryHit(enemy.Target);
    double health = enemy.Health;
    Near(Effect(enemy, "buff.ammoBurn").ExpiresAt, 3.6, "燃烧未刷新");
    Need(Effect(enemy, "buff.ammoBurn").Handle == handle, "燃烧重复实例");
    world.Advance(.4);
    Near(health - enemy.Health, 4, "重复命中推迟跳伤");
    world.Advance(2.6);
    Need(!Has(enemy, "buff.ammoBurn"), "燃烧未到期");
    world.End();
});
            Check("燃烧同刻末跳及升级前后弹体数值隔离", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "fire");
    var old = Shot(source, weapon);
    Grow(source, weapon, "burnDamage", 1);
    Grow(source, weapon, "burnTime", 1);
    var a = Tank(world);
    var b = Tank(world);
    old.TryHit(a.Target);
    Shot(source, weapon).TryHit(b.Target);
    double ha = a.Health;

    double hb = b.Health;
    world.Advance(3);
    Near(ha - a.Health, 12, "旧弹燃烧快照错误");
    Near(hb - b.Health, 18, "新弹未获得强化");
    Need(!Has(a, "buff.ammoBurn") && Has(b, "buff.ammoBurn"), "末跳/到期或时长强化错误");
    world.End();
});
            Check("电弧首次挂标记再次命中全体连锁并耗尽", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "electric");
    var a = Tank(world);
    var b = Tank(world);
    var view = new Geometry();
    Shot(source, weapon, view).TryHit(a.Target);
    double ha = a.Health;
    Shot(source, weapon, view).TryHit(b.Target);
    Near(a.Health, ha, "新目标错误触发旧标记");
    Need(view.Flashes == 0, "首次命中触发连锁");
    double hb = b.Health;
    Shot(source, weapon, view).TryHit(a.Target);
    Near(ha - a.Health, 16, "根目标没有直接伤害和一次闪电");
    Near(hb - b.Health, 6, "连锁伤害错误");
    Need(view.Flashes == 2 && view.Chains == 1 && !Has(a, "buff.ammoArc") && !Has(b, "buff.ammoArc"), "连锁递归、分批显示或标记未消耗");
    Shot(source, weapon, view).TryHit(a.Target);
    Need(Has(a, "buff.ammoArc") && view.Flashes == 2, "消耗后未重新挂标记");
    world.End();
});
            Check("电弧次数强化不因重复命中补满", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "electric");
    Grow(source, weapon, "arcCharges", 1);
    var a = Tank(world);
    var b = Tank(world);
    Shot(source, weapon).TryHit(a.Target);
    Shot(source, weapon).TryHit(b.Target);
    world.Advance(100);
    Need(Effect(a, "buff.ammoArc").Charges == 2, "电弧自然到期");
    Shot(source, weapon).TryHit(a.Target);
    Need(Effect(a, "buff.ammoArc").Charges == 1 && Effect(b, "buff.ammoArc").Charges == 1, "次数未消耗");
    Shot(source, weapon).TryHit(b.Target);
    Need(!Has(a, "buff.ammoArc") && !Has(b, "buff.ammoArc"), "重复命中补满次数");
    world.End();
});
            Check("电击致死仍触发其他标记，旧出生不进入新连锁", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "electric");
    var a = Tank(world);
    var b = Tank(world);
    Shot(source, weapon).TryHit(a.Target);
    Shot(source, weapon).TryHit(b.Target);
    a.Buffs.Apply("buff.projectileDamage", new AttackSnapshot(source.Identity, source.Faction, a.Health - 5, 0, 1), new EffectExecution(), "test.lower");
    double health = b.Health;
    Shot(source, weapon).TryHit(a.Target);
    Need(!a.IsAlive, "未致死");
    Near(health - b.Health, 6, "致死没有触发其他标记");
    var reborn = Tank(world);
    Need(!Has(reborn, "buff.ammoArc") && !reborn.Identity.Equals(a.Identity), "池复用身份混入标记");
    world.End();
});
            Check("电弧消费通知重入只能消费一次", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "electric");
    var enemy = Tank(world);
    Shot(source, weapon).TryHit(enemy.Target);
    long handle = Effect(enemy, "buff.ammoArc").Handle;
    int duplicate = 0;
    enemy.Buffs.Changed += change =>
{
    if (change.Kind == BuffChangeKind.Removed && enemy.Buffs.TryConsumeCharge(handle))
    {
        duplicate++;
    }
};
    Need(enemy.Buffs.TryConsumeCharge(handle) && duplicate == 0 && !enemy.Buffs.TryConsumeCharge(handle), "次数消费重入");
    world.End();
});
            Check("普通精英Boss硬控制抗性且减速仍生效", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "electric");
    var normal = Tank(world);
    var elite = Tank(world, "elite");
    var blade = Tank(world, "bladeElite");
    var boss = Tank(world, "boss");
    foreach (var target in new[]
    {
        normal,
        elite,
        blade,
        boss
    })
    {
        Shot(source, weapon).TryHit(target.Target);
    }

    Near(Effect(normal, "buff.ammoStun").ExpiresAt, .08, "普通怪抗性错误");
    Near(Effect(elite, "buff.ammoStun").ExpiresAt, .04, "精英抗性错误");
    Near(Effect(blade, "buff.ammoStun").ExpiresAt, .04, "高速精英抗性错误");
    Need(!Has(boss, "buff.ammoStun") && Has(boss, "buff.ammoArc"), "Boss免疫错误影响电弧");
    var frost = Weapon(source, "frost");
    double speed = boss.Stats.Get(StatRole.MoveSpeed);
    Shot(source, frost).TryHit(boss.Target);
    Near(boss.Stats.Get(StatRole.MoveSpeed), speed * .75, "Boss减速被免疫");
    world.End();
});
            Check("冰冻刷新不叠加，解冻保留剩余减速", () =>
{
    var catalog = Alter(values => values.OfType<WeaponDefinition>().Single(x => x.Id == "weapon.ammo.frost").Stats.Single(x => x.Stat == AmmoStats.FreezeChance).Value = 1);
    var world = World(catalog);
    var source = world.Spawn("player");
    var weapon = Weapon(source, "frost");
    var enemy = Tank(world);
    double speed = enemy.Stats.Get(StatRole.MoveSpeed);
    int released = 0;
    var ability = enemy.Abilities.Grant("skill.poisonSpit");
    var pending = enemy.Abilities.TryActivate(ability, new AbilityRequest(source.Target, _ =>
{
    released++;
    return true;
}));
    Need(pending.Accepted && pending.Execution.IsActive, "测试需要正式喷毒前摇");
    Shot(source, weapon).TryHit(enemy.Target);
    world.Advance(.2);
    Shot(source, weapon).TryHit(enemy.Target);
    Need(!pending.Execution.IsActive && released == 0, "冻结没有打断前摇");
    enemy.Buffs.Apply(new BuffSpec("buff.ammoStun", source.Capture(), new EffectExecution(), "test.overlap", parameters: new Dictionary<string, double>
    {
        {
        "Duration",
        .8
        }
    }));
    Near(enemy.Stats.Get(StatRole.MoveSpeed), speed * .75, "减速比例叠加");
    Near(Effect(enemy, "buff.ammoFreeze").ExpiresAt, .7, "冻结累加时长");
    world.Advance(.5);
    Need(!Has(enemy, "buff.ammoFreeze") && Has(enemy, "buff.ammoSlow"), "解冻清除了减速");
    Need(enemy.Abilities.CanActivate(ability, new AbilityRequest(source.Target, _ => true)) == AbilityFailure.BlockedTags, "解冻误清除了另一份硬控制");
    world.Advance(.3);
    Need(enemy.Abilities.CanActivate(ability, new AbilityRequest(source.Target, _ => true)) == AbilityFailure.None, "控制解除后仍不能攻击");
    world.Advance(1.2);
    Near(enemy.Stats.Get(StatRole.MoveSpeed), speed, "减速未解除");
    world.End();
});
            Check("穿甲无限目标、线性衰减下限与首目标击退", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "armor");
    Grow(source, weapon, "armor", 1);
    var view = new Geometry();
    var shot = Shot(source, weapon, view);
    Near(shot.Range, 9, "穿甲射程未乘 1.5");
    var targets = Enumerable.Range(0, 6).Select(_ => Tank(world)).ToArray();
    double[] expected =
    {
        15,
        11.25,
        7.5,
        3.75,
        3.75,
        3.75
    };
    for (int i = 0; i < targets.Length; i++)
    {
        double health = targets[i].Health;
        Need(shot.TryHit(targets[i].Target), "穿透提前结束");
        Near(health - targets[i].Health, expected[i], "衰减错误");
    }
    Need(!shot.Ended && view.Pushes == 1 && !shot.TryHit(targets[0].Target), "穿透重复命中或多次击退");
    shot.CommitDistance(shot.Range);
    Need(shot.Ended, "无限穿透变成无限射程");
    world.End();
});
            Check("穿甲衰减强化与首目标免疫不转移", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "armor");
    Grow(source, weapon, "armor", 1);
    Grow(source, weapon, "retention", 1);
    var view = new Geometry();
    var shot = Shot(source, weapon, view);
    shot.TryHit(Tank(world, "boss").Target);
    var enemy = Tank(world);
    double health = enemy.Health;
    shot.TryHit(enemy.Target);
    Near(health - enemy.Health, 12, "降低衰减未生效");
    Need(view.Pushes == 0 && !Has(enemy, "buff.ammoKnockback"), "首目标免疫转移击退");
    world.End();
});
            Check("榴弹首触爆炸、范围去重与无额外碰撞伤害", () =>
{
    var catalog = Alter(values => values.OfType<WeaponDefinition>().Single(x => x.Id == "weapon.ammo.explosive").Stats.Single(x => x.Stat == "stat.ExtraPierce").Value = 3);
    var world = World(catalog);
    var source = world.Spawn("player");
    var weapon = Weapon(source, "explosive");
    var a = Tank(world);
    var b = Tank(world);
    var view = new Geometry
    {
        Targets = new[]
        {
            a.Target,
            a.Target,
            b.Target,
            source.Target
        }
    };
    var shot = Shot(source, weapon, view);
    double ha = a.Health;

    double hb = b.Health;

    double hp = source.Health;
    Need(shot.TryHit(a.Target), "没有触爆");
    Near(ha - a.Health, 10, "首触重复伤害");
    Near(hb - b.Health, 10, "范围重复伤害");
    Near(source.Health, hp, "爆炸伤害友方");
    Need(view.Blasts == 1 && view.Pushes == 0 && shot.Ended && !shot.TryHit(b.Target), "爆炸重复或提前解锁击退");
    Near(view.Radius, 1.2, "范围配置未生效");
    world.End();
});
            Check("榴弹专属强化只增强爆炸并遵循击退抗性", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "explosive");
    Grow(source, weapon, "radius", 1);
    Grow(source, weapon, "damage", 1);
    Grow(source, weapon, "knockback", 1);
    var enemy = Tank(world);
    var boss = Tank(world, "boss");
    var view = new Geometry
    {
        Targets = new[]
        {
            enemy.Target,
            boss.Target
        }
    };
    double health = enemy.Health;
    Shot(source, weapon, view).TryHit(enemy.Target);
    Near(health - enemy.Health, 12.5, "爆炸伤害强化错误");
    Near(view.Radius, 1.5, "爆炸范围强化错误");
    Need(view.Pushes == 1 && !Has(boss, "buff.ammoKnockback"), "爆炸击退未尊重免疫");
    world.End();
});
            Check("暂停拒绝命中并冻结燃烧与控制期限", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "fire");
    var enemy = Tank(world);
    Shot(source, weapon).TryHit(enemy.Target);
    double health = enemy.Health;
    var pausedShot = Shot(source, weapon);
    world.Paused = true;
    world.Advance(20);
    Need(!pausedShot.TryHit(enemy.Target), "暂停仍可命中");
    Near(enemy.Health, health, "暂停仍跳伤");
    Near(world.Time, 0, "暂停时钟推进");
    world.Paused = false;
    world.Advance(1);
    Near(health - enemy.Health, 4, "恢复后补算现实时间");
    world.End();
});
            Check("直接命中被无敌拒绝时不附加标记", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "electric");
    var enemy = Tank(world);
    enemy.Buffs.Apply("buff.hurtInvulnerability", enemy.Capture(), new EffectExecution(), "test.invulnerable");
    Shot(source, weapon).TryHit(enemy.Target);
    Need(!Has(enemy, "buff.ammoArc") && !Has(enemy, "buff.ammoStun"), "无伤命中附加状态");
    world.End();
});
            Check("结束回调重入停止剩余范围结算并清计时", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "explosive");
    var a = Tank(world);
    var b = Tank(world);
    var view = new Geometry
    {
        Targets = new[]
        {
            a.Target,
            b.Target
        }
    };
    int damageEvents = 0;
    b.DamageResolved += _ => damageEvents++;
    a.DamageResolved += _ => world.End();
    Shot(source, weapon, view).TryHit(a.Target);
    Need(damageEvents == 0, "结束后继续伤害");
    Need(world.Timers.Count == 0 && view.Blasts == 0, "结束后残留计时或表现");
});
            Check("死亡结束重开和跨会话旧票据隔离", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "fire");
    var enemy = Tank(world);
    var shot = Shot(source, weapon);
    shot.TryHit(enemy.Target);
    enemy.Invalidate();
    Need(enemy.Buffs.Count == 0, "死亡/退休残留 Buff");
    var old = Shot(source, weapon);
    world.End();
    Need(world.Timers.Count == 0 && !old.CanAdvance, "结束后弹体继续");
    var next = World();
    var target = Tank(next);
    Need(!old.TryHit(target.Target), "旧弹体伤害新局");
    var result = target.Buffs.Apply("buff.projectileDamage", shot.Attack, new EffectExecution(), "old");
    Need(!result.Applied, "旧来源影响新局");
    next.End();
});
            Check("次数快照只读且非法持续参数被拒绝", () =>
{
    var world = World();
    var source = world.Spawn("player");
    var weapon = Weapon(source, "electric");
    var enemy = Tank(world);
    Shot(source, weapon).TryHit(enemy.Target);
    var snapshot = Effect(enemy, "buff.ammoArc");
    snapshot.Definition.Charges = 99;
    Need(Effect(enemy, "buff.ammoArc").Charges == 1, "展示改变权威次数");
    var row = SurvivalEffectReader.Read(new[]
    {
        Effect(enemy,"buff.ammoArc")
    }, Array.Empty<GrowthDefinition>(), Array.Empty<GrowthDefinition>(), null, null).Single();
    Need(row.BadgeAt(world.Time) == "1次" && !row.Timed, "次数被误显示为层数或倒计时");
    bool failed = false;
    try
    {
        enemy.Buffs.Apply(new BuffSpec("buff.ammoStun", source.Capture(), new EffectExecution(), "invalid", parameters: new Dictionary<string, double>
        {
            {
            "Duration",
            0
            }
        }));
    }
    catch (ArgumentOutOfRangeException)
    {
        failed = true;
    }
    Need(failed, "非法持续时间进入运行时");
    world.End();
});
            Need(files.All(x => File.ReadAllText(Path.Combine("Assets/CombatConfig/Tables", x.Key)) == x.Value), "检查期间配置变化");
            string output = args.Length > 0 ? args[0] : "Builds/SpecialAmmo";
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, "Catalog.json"), JsonSerializer.Serialize(_definitions.Cast<object>().ToArray(), new JsonSerializerOptions
            {
                IncludeFields = true,
                WriteIndented = true
            }));
            File.WriteAllText(Path.Combine(output, "DefinitionTypes.json"), JsonSerializer.Serialize(_definitions.ToDictionary(x => x.Id, x => x.GetType().Name)));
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
