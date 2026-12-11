using System;
using System.Collections.Generic;

namespace GamePlayArchitecture.Combat
{
    /// <summary>会话 + 本次出生序号，不使用 Unity InstanceID，也不把池中的物理对象等同于本次生命。</summary>
    public readonly struct CombatIdentity : IEquatable<CombatIdentity>
    {
        public readonly Guid Session;
        public readonly long Birth;

        public CombatIdentity(Guid session, long birth)
        {
            Session = session;
            Birth = birth;
        }

        public bool Equals(CombatIdentity other) => Session == other.Session && Birth == other.Birth;

        public override bool Equals(object obj) => obj is CombatIdentity other && Equals(other);

        public override int GetHashCode() => Session.GetHashCode() ^ Birth.GetHashCode();

        public override string ToString() => Session.ToString("N") + ":" + Birth;
    }

    /// <summary>目标句柄只认原出生；新租用必须创建新的 Combatant。来源归属另外保存在纯值快照里。</summary>
    public readonly struct CombatTarget
    {
        public readonly Combatant Entity;
        public readonly CombatIdentity Identity;

        public CombatTarget(Combatant entity)
        {
            Entity = entity;
            Identity = entity.Identity;
        }

        public bool IsValid => Entity != null && Entity.IsValid && Entity.Identity.Equals(Identity);

        public bool IsAlive => IsValid && Entity.IsAlive;
    }

    public readonly struct AttackSnapshot
    {
        public readonly CombatIdentity Source;
        public readonly string Faction;
        public readonly double Attack;
        public readonly double CritChance;
        public readonly double CritMultiplier;

        public AttackSnapshot(CombatIdentity source, string faction, double attack, double chance, double multiplier)
        {
            Numbers.RequireFinite(attack, nameof(attack));
            Numbers.RequireFinite(chance, nameof(chance));
            Numbers.RequireFinite(multiplier, nameof(multiplier));
            if (attack < 0 || chance < 0 || chance > 1 || multiplier < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(attack));
            }

            Source = source;
            Faction = faction;
            Attack = attack;
            CritChance = chance;
            CritMultiplier = multiplier;
        }
    }

    /// <summary>一次投递/操作的执行票据，随投递结束释放，避免目标永久积累命中 ID。</summary>
    public sealed class EffectExecution
    {
        private readonly Dictionary<CombatIdentity, HashSet<string>> _used = new Dictionary<CombatIdentity, HashSet<string>>();

        internal bool Consume(CombatIdentity target, string entry)
        {
            if (!_used.TryGetValue(target, out var entries))
            {
                _used.Add(target, entries = new HashSet<string>(StringComparer.Ordinal));
            }

            return entries.Add(entry);
        }
    }

    public interface ICombatRandom
    {
        double NextUnit();
    }
    public sealed class CombatRandom : ICombatRandom
    {
        private readonly Random _random;

        public CombatRandom(int seed)
        {
            _random = new Random(seed);
        }

        public double NextUnit() => _random.NextDouble();
    }
    public enum RejectionReason
    {
        None,
        InvalidTarget,
        Dead,
        SessionEnded,
        Paused,
        Friendly,
        Invulnerable,
        Duplicate,
        InvalidWeapon
    }

    public readonly struct DamageResult
    {
        public readonly CombatIdentity Source;
        public readonly CombatIdentity Target;
        public readonly string Skill;
        public readonly string Buff;
        public readonly RejectionReason Rejection;
        public readonly bool Critical;
        public readonly bool Killed;
        public readonly double CalculatedDamage;
        public readonly double HealthLoss;

        public bool Applied => Rejection == RejectionReason.None;

        public DamageResult(AttackSnapshot source, Combatant target, string skill, string buff, RejectionReason rejection, bool critical = false, double calculated = 0, double loss = 0, bool killed = false)
        {
            Source = source.Source;
            Target = target.Identity;
            Skill = skill;
            Buff = buff;
            Rejection = rejection;
            Critical = critical;
            CalculatedDamage = calculated;
            HealthLoss = loss;
            Killed = killed;
        }
    }
    public sealed class BuffResult
    {
        public bool Applied
        {
            get;
            internal set;
        }

        public RejectionReason Rejection
        {
            get;
            internal set;
        }

        public long Handle
        {
            get;
            internal set;
        }

        public double Healing
        {
            get;
            internal set;
        }

        public double HealthLoss
        {
            get;
            internal set;
        }

        public readonly List<DamageResult> Damage = new List<DamageResult>();
    }

    /// <summary>
    /// 战斗会话与实体注册表。计时交给自研 TimerSystem 的 TimerScope；这里不再扫描 Buff 或维护第二份时钟。
    /// Unity 接入必须注入宿主创建的域，纯 C# 验证直接使用同一个框架计时实现。
    /// </summary>
    public sealed class CombatWorld
    {
        private readonly Guid _session = Guid.NewGuid();
        private readonly List<Combatant> _entities = new List<Combatant>();
        private long _birth;

        public CombatCatalog Catalog
        {
            get;
        }

        public ICombatRandom Random
        {
            get;
        }

        // 冻结概率独立于暴击与金币随机序列；仍由同一局配置种子重建。
        public ICombatRandom StatusRandom
        {
            get;
        }

        public TimerScope Timers
        {
            get;
        }

        public double Time => Timers.Time;

        public bool Paused
        {
            get => Timers.Paused;
            set => Timers.Paused = value;
        }

        public bool Ended
        {
            get;
            private set;
        }

        public bool CanFight => !Paused && !Ended && !Timers.IsDisposed;

        public CombatWorld(CombatCatalog catalog, ICombatRandom random, TimerScope timers = null)
        {
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            Random = random ?? throw new ArgumentNullException(nameof(random));
            StatusRandom = new CombatRandom(unchecked(catalog.Rules.RandomSeed ^ 0x41A3B7));
            Timers = timers ?? new TimerScope();
            if (Timers.IsDisposed || Timers.Time != 0 || Timers.Count != 0)
            {
                throw new ArgumentException("A combat session requires a fresh timer scope.", nameof(timers));
            }
        }

        /// <param name="beforeFill">在最终满血初始化前重建永久/出生成长 Buff。配置中的基础生命不会被改写。</param>
        public Combatant Spawn(string character, Func<bool> externalValidity = null, Action<Combatant> beforeFill = null)
        {
            if (Ended || Timers.IsDisposed)
            {
                throw new InvalidOperationException("Session ended.");
            }

            var entity = new Combatant(this, new CombatIdentity(_session, checked(++_birth)), Catalog.Get<CharacterDefinition>(character), externalValidity);
            _entities.Add(entity);
            try
            {
                beforeFill?.Invoke(entity);
                entity.FillInitialHealth();
            }
            catch
            {
                entity.Invalidate();
                throw;
            }
            return entity;
        }

        /// <summary>
        /// 全局按事件时刻与出生顺序执行。预算不足时保留未完成的时间；返回实际推进量供投递同步使用。
        /// 同刻自然到期由 Buff 先执行周期再移除；外部刷新/移除按调用顺序生效。
        /// </summary>
        public double Advance(double deltaTime)
        {
            PruneInvalidEntities();
            double advanced = Timers.Advance(deltaTime, Catalog.Rules.PeriodBudget, () => CanFight);
            PruneInvalidEntities();
            return advanced;
        }

        private void PruneInvalidEntities()
        {
            for (int i = _entities.Count - 1; i >= 0; --i)
            {
                if (!_entities[i].IsValid)
                {
                    _entities[i].Invalidate();
                    _entities.RemoveAt(i);
                }
            }
        }

        /// <summary>连锁先取得原实体表的快照，死亡或回收仍需在每次结算前再次检查。</summary>
        public CombatTarget[] LivingTargets()
        {
            var targets = new List<CombatTarget>();
            foreach (var entity in _entities)
            {
                if (entity.IsAlive)
                {
                    targets.Add(entity.Target);
                }
            }

            return targets.ToArray();
        }

        public void End()
        {
            if (Ended)
            {
                return;
            }

            Ended = true;
            // 先取消域中所有回调，再失效角色；退出期间的事件不能复活上一局计时工作。
            Timers.Dispose();
            foreach (var entity in _entities.ToArray())
            {
                entity.Invalidate();
            }

            _entities.Clear();
        }
    }

    /// <summary>角色本次生命、属性与 Buff 的所有者。资源只能由 Buff 结算或初始化修改。</summary>
    public sealed class Combatant
    {
        private readonly Func<bool> _externalValidity;
        private readonly CharacterDefinition _definition;
        private bool _valid = true;
        private bool _dead;

        public CombatWorld World
        {
            get;
        }

        public CombatIdentity Identity
        {
            get;
        }

        public string Faction => _definition.Faction;

        public double ControlDurationScale => _definition.ControlDurationScale;

        public StatSet Stats
        {
            get;
        }

        public BuffContainer Buffs
        {
            get;
        }

        public GameplayTagContainer Tags
        {
            get;
        }

        public AbilitySystem Abilities
        {
            get;
        }

        public double Health
        {
            get;
            private set;
        }

        public double MaximumHealth => Stats.Get(StatRole.MaxHealth);

        public bool IsValid => _valid && !World.Ended && !World.Timers.IsDisposed && (_externalValidity == null || _externalValidity());

        public bool IsAlive => IsValid && !_dead;

        public CombatTarget Target => new CombatTarget(this);

        public event Action<DamageResult> DamageResolved;

        public event Action<DamageResult> Died;

        public event Action HealthChanged;

        internal Combatant(CombatWorld world, CombatIdentity identity, CharacterDefinition definition, Func<bool> validity)
        {
            World = world;
            Identity = identity;
            _definition = definition;
            _externalValidity = validity;
            Stats = new StatSet(world.Catalog, definition.Stats);
            Tags = new GameplayTagContainer(world.Catalog.Tags);
            Buffs = new BuffContainer(this);
            Health = MaximumHealth;
            Tags.Replace(this, definition.Tags);
            Abilities = new AbilitySystem(this);
            foreach (var skill in definition.InitialSkills)
            {
                Abilities.Grant(skill.Skill);
            }

            Stats.Changed += OnStatsChanged;
        }

        internal void FillInitialHealth()
        {
            if (_dead)
            {
                return;
            }

            Health = MaximumHealth * (_definition.InitialHealth == InitialHealthPolicy.FullFinalMaximum ? 1 : _definition.InitialHealthFraction);
        }

        private void OnStatsChanged()
        {
            double clamped = Math.Min(Health, MaximumHealth);
            if (clamped == Health)
            {
                return;
            }

            Health = clamped;
            HealthChanged?.Invoke();
        }

        public AttackSnapshot Capture(long weapon = 0) => new AttackSnapshot(Identity, Faction, Stats.Get(StatRole.Attack, weapon), Stats.Get(StatRole.CritChance, weapon), Stats.Get(StatRole.CritMultiplier, weapon));

        public void Invalidate()
        {
            if (!_valid)
            {
                return;
            }

            _valid = false;
            Abilities.Dispose();
            Buffs.Clear();
            Tags.Clear();
            Stats.Changed -= OnStatsChanged;
            DamageResolved = null;
            Died = null;
            HealthChanged = null;
        }

        internal DamageResult Damage(BuffOperation operation, AttackSnapshot attack, string skill, string buff)
        {
            RejectionReason reason = !IsValid ? RejectionReason.InvalidTarget : _dead ? RejectionReason.Dead : !World.CanFight ? (World.Ended ? RejectionReason.SessionEnded : RejectionReason.Paused) :
                !World.Catalog.Rules.IsHostile(attack.Faction, Faction) ? RejectionReason.Friendly : Buffs.IsInvulnerable ? RejectionReason.Invulnerable : RejectionReason.None;
            if (reason != RejectionReason.None)
            {
                return new DamageResult(attack, this, skill, buff, reason);
            }

            bool critical = false;
            if (operation.CanCrit)
            {
                // 0/100% 不依赖随机边界；中间概率严格使用 <。被拒绝请求从不消耗随机数。
                if (attack.CritChance >= 1)
                {
                    critical = true;
                }
                else if (attack.CritChance > 0)
                {
                    double roll = World.Random.NextUnit();
                    if (roll < 0 || roll >= 1 || double.IsNaN(roll))
                    {
                        throw new InvalidOperationException("Random must return [0,1).");
                    }

                    critical = roll < attack.CritChance;
                }
            }
            var rules = World.Catalog.Rules;
            double calculated = (operation.Fixed + attack.Attack * operation.AttackCoefficient) * (critical ? attack.CritMultiplier : 1)
                * (rules.DefenseK / (rules.DefenseK + Stats.Get(StatRole.Defense))) * Stats.RemainingDamage(_definition.BaseReduction, rules.ReductionCap);
            Numbers.RequireFinite(calculated, nameof(calculated));
            double loss = Math.Min(Health, calculated);
            Health -= loss;
            bool killed = Health <= 0;
            if (killed)
            {
                _dead = true; // 在任何外部回调前锁定死亡，重入命中也不能重复击杀。
            }

            var result = new DamageResult(attack, this, skill, buff, RejectionReason.None, critical, calculated, loss, killed);
            // 生命/伤害监听者可以退休对象；保留本次已经确定的死亡通知，避免先清订阅而漏掉击杀。
            var deathCallback = killed ? Died : null;
            if (killed)
            {
                Abilities.Dispose();
                Buffs.Clear();
            }
            else if (loss > 0 && !string.IsNullOrEmpty(_definition.HurtInvulnerabilityBuff))
            {
                Buffs.Apply(_definition.HurtInvulnerabilityBuff, Capture(), new EffectExecution(), "hurt", skill);
            }

            if (loss > 0)
            {
                HealthChanged?.Invoke();
            }

            if (loss > 0 || rules.PublishZeroDamage)
            {
                DamageResolved?.Invoke(result);
            }

            deathCallback?.Invoke(result);
            return result;
        }

        internal double Heal(BuffOperation operation, AttackSnapshot attack)
        {
            if (!IsAlive)
            {
                return 0;
            }

            double requested = operation.Fixed + attack.Attack * operation.AttackCoefficient + MaximumHealth * operation.MaximumHealthFraction;
            Numbers.RequireFinite(requested, nameof(requested));
            double value = Math.Min(MaximumHealth - Health, requested);
            Health += value;
            if (value > 0)
            {
                HealthChanged?.Invoke();
            }

            return value;
        }
    }
}
