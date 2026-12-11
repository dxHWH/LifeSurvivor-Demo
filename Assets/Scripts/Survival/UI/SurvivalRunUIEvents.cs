using System;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>
    /// 每局只创建一次的总线适配器。纯战斗层保留原通知，本类把有效变化送入框架事件系统。
    /// 结束时先解绑，再清理角色和池；只持有本次 Runtime，不将池对象当作永久身份。
    /// </summary>
    public sealed class SurvivalRunUIEvents : IDisposable
    {
        private readonly ATopDownGameMode _mode;
        private readonly RunProgress _progress;
        private readonly UpgradeService _upgrades;
        private readonly Combatant _player;
        private readonly AEnemySpawner _enemies;
        private readonly SurvivalUIClock _clock;
        private readonly SurvivalEffectClock _effectsClock;
        private readonly UIEventSubscriptions _growthSubscriptions;
        private long _growthRevision;
        private Combatant _boss;
        private bool _disposed;

        public SurvivalRunUIEvents(ATopDownGameMode mode)
        {
            _mode = mode;
            _progress = mode.Progress;
            _upgrades = mode.Upgrades;
            _player = mode.PlayerCombat.Runtime;
            _enemies = mode.Enemies;
            _progress.Changed += OnProgress;
            _upgrades.Changed += OnChoices;
            _player.HealthChanged += OnHealth;
            _player.Stats.Changed += OnHealth;
            _player.Buffs.Changed += OnEffects;
            _enemies.EncounterChanged += OnEncounter;
            _clock = new SurvivalUIClock(mode.CombatSession.Runtime.Timers, OnClock);
            _effectsClock = new SurvivalEffectClock(_player.Buffs, mode.CombatSession.Runtime.Timers,
                () => Notify(SurvivalUIChange.EffectTime));
            _growthSubscriptions = new UIEventSubscriptions(GamePlayArchitecture.EventSystem.Instance);
            _growthSubscriptions.Listen<RunGrowthCommitted>(OnGrowth);
            OnEncounter();
        }

        private void Notify(SurvivalUIChange change)
        {
            if (!_disposed && ReferenceEquals(_mode.Progress, _progress))
            {
                _mode.NotifyUI(change);
            }
        }

        private void OnHealth() => Notify(SurvivalUIChange.Health);

        private void OnProgress() => Notify(SurvivalUIChange.Progress);

        private void OnChoices() => Notify(SurvivalUIChange.Flow | SurvivalUIChange.Progress | SurvivalUIChange.Effects);

        private void OnGrowth(RunGrowthCommitted change)
        {
            if (_disposed || !ReferenceEquals(change.Source, _mode.Growth) ||
                !ReferenceEquals(change.Run, _player) || change.Revision <= _growthRevision)
            {
                return;
            }

            _growthRevision = change.Revision;
            // 弹种和等级已在提交入口更新；原总线只刷新当前弹药角标与专属详情。
            Notify(SurvivalUIChange.Effects);
        }

        private void OnEffects(BuffChange change)
        {
            if (!_disposed && ReferenceEquals(_mode.Progress, _progress))
            {
                _mode.NotifyUI(SurvivalUIChange.Effects, change.Handle);
            }
        }

        private void OnClock() => Notify(SurvivalUIChange.Clock);

        private void OnBossHealth() => Notify(SurvivalUIChange.Encounter);

        private void OnEncounter()
        {
            if (_boss != null)
            {
                _boss.HealthChanged -= OnBossHealth;
                _boss.Stats.Changed -= OnBossHealth;
            }
            _boss = _enemies.Boss?.Combat?.Runtime;
            if (_boss != null)
            {
                _boss.HealthChanged += OnBossHealth;
                _boss.Stats.Changed += OnBossHealth;
            }
            Notify(SurvivalUIChange.Encounter);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _growthSubscriptions.Dispose();
            _clock.Dispose();
            _effectsClock.Dispose();
            _progress.Changed -= OnProgress;
            _upgrades.Changed -= OnChoices;
            _player.HealthChanged -= OnHealth;
            _player.Stats.Changed -= OnHealth;
            _player.Buffs.Changed -= OnEffects;
            _enemies.EncounterChanged -= OnEncounter;
            if (_boss != null)
            {
                _boss.HealthChanged -= OnBossHealth;
                _boss.Stats.Changed -= OnBossHealth;
                _boss = null;
            }
        }
    }
}
