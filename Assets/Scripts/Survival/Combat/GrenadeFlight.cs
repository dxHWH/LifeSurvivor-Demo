using System;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>一颗手雷的投出快照与保险计时。固定落点由场景层保存，伤害只在本局计时域到期时提交一次。</summary>
    public sealed class GrenadeFlight : IDisposable
    {
        private readonly CombatTarget _source;
        private readonly TimerScope _timers;
        private TimerHandle _blast = TimerHandle.Invalid;
        private TimerHandle _retire = TimerHandle.Invalid;
        private bool _disposed;

        public AttackSnapshot Attack
        {
            get;
        }

        public EffectExecution Effects
        {
            get;
        } = new EffectExecution();

        public double ThrownAt
        {
            get;
        }

        public double LandsAt
        {
            get;
        }

        public double ExplodesAt
        {
            get;
        }

        public double RetiresAt
        {
            get;
        }

        public bool Exploded
        {
            get;
            private set;
        }

        public GrenadeFlight(Combatant source, AttackSnapshot attack, PlayerSkillDefinition settings,
            Action<GrenadeFlight> explode, Action retire)
        {
            if (source == null || !source.IsAlive || !source.World.CanFight || !source.Identity.Equals(attack.Source))
            {
                throw new ArgumentException("手雷需要当前存活来源和同一次释放快照。");
            }

            _source = source.Target;
            _timers = source.World.Timers;
            Attack = attack;
            ThrownAt = _timers.Time;
            LandsAt = ThrownAt + settings.GrenadeFlightSeconds;
            ExplodesAt = LandsAt + settings.GrenadeFuseSeconds;
            RetiresAt = ExplodesAt + settings.GrenadeBlastVisualSeconds;
            _blast = _timers.ScheduleAt(ExplodesAt, () =>
{
    _blast = TimerHandle.Invalid;
    if (_disposed || Exploded || !_source.IsAlive || !_source.Entity.World.CanFight)
    {
        return;
    }

    Exploded = true; // 先关闭结算入口，伤害/死亡通知重入不能再次引爆。
    explode(this);
}, usesBudget: false, group: source.Identity.Birth);
            _retire = _timers.ScheduleAt(RetiresAt, () =>
{
    _retire = TimerHandle.Invalid;
    if (_disposed)
    {
        return;
    }

    Dispose();
    retire();
}, usesBudget: false, group: source.Identity.Birth);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _timers.StopTimer(_blast);
            _timers.StopTimer(_retire);
            _blast = _retire = TimerHandle.Invalid;
        }
    }
}
