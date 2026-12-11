using System;
using System.Collections.Generic;
using System.Linq;

namespace GamePlayArchitecture.Combat
{
    /// <summary>Unity 只提供命中位置的空间查询、移动请求和表现。伤害、次数及期限仍由统一核心结算。</summary>
    public interface IAmmunitionGeometry
    {
        IEnumerable<CombatTarget> TargetsInRadius(double radius);
        void Knockback(CombatTarget target, long buffHandle, double speed, bool radial);
        ILightningChainPresentation BeginLightning(CombatTarget origin);
        void Explosion(double radius);
    }

    /// <summary>一次连锁独有的表现票据。命中前保存起点，各目标伤害前保存位置，结束后一次性显示。</summary>
    public interface ILightningChainPresentation
    {
        void Include(CombatTarget target);
        void Complete();
    }

    /// <summary>
    /// 一枚弹只捕获出膛武器对应的弹药效果及强化属性，不从其他解锁 Buff 合成额外弹种。
    /// 命中、控制与持续效果仍走原 Buff/SkillExecutor，不经过总线。
    /// </summary>
    public sealed class AmmunitionShot
    {
        private sealed class Effect
        {
            internal readonly AmmunitionDefinition Data;
            private readonly Dictionary<string, double> _values = new Dictionary<string, double>();

            internal Effect(Combatant source, long weapon, AmmunitionDefinition data)
            {
                Data = (AmmunitionDefinition)data.Copy();
                var basis = source.World.Catalog.All<WeaponDefinition>().First(x => x.Skill == data.Skill);
                foreach (string stat in AmmoStats.Required(data.Kind))
                {
                    _values.Add(stat, source.Stats.GetWithBase(stat, basis.Stats.Single(x => x.Stat == stat).Value, weapon));
                }
            }

            internal double Value(string stat) => _values[stat];
        }

        private readonly CombatWorld _world;
        private readonly Effect _effect;

        public AmmunitionKind Kind => _effect.Data.Kind;

        public bool UnlimitedPierce => Has(AmmunitionKind.Armor);

        public bool Has(AmmunitionKind kind) => Find(kind) != null;

        private Effect Find(AmmunitionKind kind) => _effect.Data.Kind == kind ? _effect : null;

        private AmmunitionShot(Combatant source, long weapon, AmmunitionDefinition definition)
        {
            _world = source.World;
            _effect = new Effect(source, weapon, definition);
        }

        /// <summary>只读取实际出膛技能；选弹前已发出的基础弹不因后续解锁而改变。</summary>
        public static AmmunitionShot Capture(Combatant source, long weapon, SkillDefinition skill)
        {
            var definition = source.World.Catalog.All<AmmunitionDefinition>().FirstOrDefault(x => x.Skill == skill.Id);
            return definition == null ? null : new AmmunitionShot(source, weapon, definition);
        }

        private BuffResult Apply(Effect effect, CombatTarget target, string buff, AttackSnapshot attack,
            EffectExecution execution, string entry, Dictionary<string, double> parameters = null)
            => target.Entity.Buffs.Apply(new BuffSpec(buff, attack, execution, entry, effect.Data.Skill, parameters: parameters));

        private void Control(Effect effect, CombatTarget target, string buff, double duration, AttackSnapshot attack, EffectExecution execution, string entry)
        {
            if (!target.IsAlive || !_world.CanFight || target.Entity.ControlDurationScale <= 0)
            {
                return;
            }

            Apply(effect, target, buff, attack, execution, entry,
                            new Dictionary<string, double>
                            {
                                ["Duration"] = duration * target.Entity.ControlDurationScale
                            });
        }

        private void Push(Effect effect, CombatTarget target, AttackSnapshot attack, EffectExecution execution, IAmmunitionGeometry geometry, bool radial)
        {
            if (!target.IsAlive || !_world.CanFight || target.Entity.ControlDurationScale <= 0 || geometry == null)
            {
                return;
            }

            var result = Apply(effect, target, effect.Data.KnockbackBuff, attack, execution, "ammo.push",
                            new Dictionary<string, double>
                            {
                                ["Duration"] = effect.Value(AmmoStats.KnockbackDuration) * target.Entity.ControlDurationScale
                            });
            if (result.Applied && target.IsAlive && _world.CanFight && target.Entity.Buffs.Contains(result.Handle))
            {
                geometry.Knockback(target, result.Handle, effect.Value(AmmoStats.KnockbackSpeed), radial);
            }
        }

        public void Hit(CombatTarget source, CombatTarget target, SkillDefinition skill, AttackSnapshot attack,
            EffectExecution execution, long weapon, int hitIndex, IAmmunitionGeometry geometry)
        {
            if (!_world.CanFight || !target.IsAlive)
            {
                return;
            }

            var armor = Find(AmmunitionKind.Armor);
            var explosive = Find(AmmunitionKind.Explosive);
            double fraction = armor == null ? 1 : Math.Max(armor.Data.MinimumDamageFraction, 1 - hitIndex * armor.Value(AmmoStats.PierceLoss));
            var scaled = new AttackSnapshot(attack.Source, attack.Faction, attack.Attack * fraction, attack.CritChance, attack.CritMultiplier);
            if (explosive != null)
            {
                if (geometry == null)
                {
                    throw new InvalidOperationException("Explosive ammunition requires a spatial query.");
                }

                var targets = geometry.TargetsInRadius(explosive.Value(AmmoStats.BlastRadius)).Concat(new[]
                {
                    target
                }).ToArray();
                // 榴弹在首个目标处爆炸并回收；范围查询与接触目标共享票据，防止同一敌人重复受伤。
                AreaDelivery.VisitTargets(_world, scaled, targets, victim =>
                    Resolve(source, victim, skill, scaled, execution, weapon, hitIndex, geometry, explosive, victim.Identity.Equals(target.Identity)));
                if (_world.CanFight)
                {
                    geometry.Explosion(explosive.Value(AmmoStats.BlastRadius));
                }

                return;
            }
            Resolve(source, target, skill, scaled, execution, weapon, hitIndex, geometry, null, true);
        }

        private void Resolve(CombatTarget source, CombatTarget target, SkillDefinition skill, AttackSnapshot attack,
            EffectExecution execution, long weapon, int hitIndex, IAmmunitionGeometry geometry, Effect explosive, bool primary)
        {
            var electric = Find(AmmunitionKind.Electric);
            bool marked = electric != null && target.Entity.Buffs.TryGet(electric.Data.EffectBuff, out _);
            // 致死命中的连锁起点在伤害前取快照；无实际扣血不追加元素或再次触发连锁。
            var lightning = marked ? geometry?.BeginLightning(target) : null;
            bool damaged = explosive != null ? Apply(explosive, target, explosive.Data.DamageBuff, attack, execution, "ammo.blast",
                new Dictionary<string, double>
                {
                    ["Coefficient"] = explosive.Value(AmmoStats.BlastDamage)
                }).HealthLoss > 0 :
                SkillExecutor.Execute(skill, SkillTrigger.Hit, source, target, attack, execution, weapon).Values.Any(x => x.HealthLoss > 0);
            if (!_world.CanFight || !damaged)
            {
                return;
            }

            if (electric != null)
            {
                Control(electric, target, electric.Data.ControlBuff, electric.Value(AmmoStats.ShockDuration), attack, execution, "ammo.directStun");
                if (marked)
                {
                    Chain(electric, attack, lightning);
                }
                else if (target.IsAlive && _world.CanFight)
                {
                    Apply(electric, target, electric.Data.EffectBuff, attack, execution, "ammo.mark",
                        new Dictionary<string, double>
                        {
                            ["Charges"] = electric.Value(AmmoStats.ArcCharges)
                        });
                }
            }
            if (!target.IsAlive || !_world.CanFight)
            {
                return;
            }

            var fire = Find(AmmunitionKind.Fire);
            if (fire != null)
            {
                Apply(fire, target, fire.Data.EffectBuff, attack, execution, "ammo.burn", new Dictionary<string, double>
                {
                    ["Duration"] = fire.Value(AmmoStats.BurnDuration),
                    ["Damage"] = fire.Value(AmmoStats.BurnDamage)
                });
            }

            var frost = Find(AmmunitionKind.Frost);
            if (frost != null && target.IsAlive && _world.CanFight)
            {
                Apply(frost, target, frost.Data.EffectBuff, attack, execution, "ammo.slow", new Dictionary<string, double>
                {
                    ["Duration"] = frost.Value(AmmoStats.FrostDuration),
                    ["Slow"] = -frost.Value(AmmoStats.FrostSlow)
                });
                if (target.IsAlive && _world.CanFight && target.Entity.ControlDurationScale > 0 &&
                    (frost.Value(AmmoStats.FreezeChance) >= 1 || (frost.Value(AmmoStats.FreezeChance) > 0 && _world.StatusRandom.NextUnit() < frost.Value(AmmoStats.FreezeChance))))
                {
                    Control(frost, target, frost.Data.ControlBuff, frost.Value(AmmoStats.FreezeDuration), attack, execution, "ammo.freeze");
                }
            }
            // 按当前弹种选择击退：榴弹专属范围击退，穿甲仅首个目标沿弹道击退。
            var armor = Find(AmmunitionKind.Armor);
            if (explosive != null && explosive.Value(AmmoStats.BlastKnockback) > 0)
            {
                Push(explosive, target, attack, execution, geometry, true);
            }
            else if (armor != null && primary && hitIndex == 0)
            {
                Push(armor, target, attack, execution, geometry, false);
            }
        }

        private void Chain(Effect electric, AttackSnapshot attack, ILightningChainPresentation presentation)
        {
            var marks = new List<(CombatTarget target, long handle)>();
            foreach (var target in _world.LivingTargets())
            {
                if (_world.Catalog.Rules.IsHostile(attack.Faction, target.Entity.Faction) &&
                    target.Entity.Buffs.TryGet(electric.Data.EffectBuff, out var mark))
                {
                    marks.Add((target, mark.Handle));
                }
            }

            var execution = new EffectExecution();
            foreach (var mark in marks)
            {
                if (!_world.CanFight)
                {
                    break;
                }

                if (!mark.target.IsAlive || !mark.target.Entity.Buffs.TryConsumeCharge(mark.handle))
                {
                    continue;
                }

                if (!mark.target.IsAlive || !_world.CanFight)
                {
                    continue;
                }

                presentation?.Include(mark.target);
                var result = Apply(electric, mark.target, electric.Data.DamageBuff, attack, execution, "ammo.lightning",
                    new Dictionary<string, double>
                    {
                        ["Coefficient"] = electric.Value(AmmoStats.LightningDamage)
                    });
                if (result.HealthLoss > 0)
                {
                    Control(electric, mark.target, electric.Data.ControlBuff,
                                        electric.Value(AmmoStats.ShockDuration), attack, execution, "ammo.chainStun");
                }
            }
            if (_world.CanFight)
            {
                presentation?.Complete();
            }
        }
    }
}
