using System;
using System.Linq;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>
    /// 消费经验、逐级生成候选和提交选择。连续升级持有同一个暂停原因，每次选择后重新过滤上限。
    /// 不复制经验/金币/强化等级；唯一来源分别为 RunProgress 和 SurvivalGrowthBridge。
    /// </summary>
    public sealed class UpgradeService : IDisposable
    {
        private readonly ATopDownGameMode _mode;
        private readonly RunProgress _progress;
        private readonly RunLevelDefinition _settings;
        private readonly Random _random;
        private bool _busy;
        private bool _disposed;

        public bool AwaitingChoice
        {
            get;
            private set;
        }

        public long ChoiceId
        {
            get;
            private set;
        }

        public CombatGrowthAsset[] Choices
        {
            get;
            private set;
        } = Array.Empty<CombatGrowthAsset>();

        public int FallbackGold => _settings.FallbackGold;

        // 候选与票据提交后通知适配器，UI 不再扫描 AwaitingChoice / ChoiceId。
        public event Action Changed;

        public UpgradeService(ATopDownGameMode mode, RunLevelDefinition settings)
        {
            _mode = mode;
            _progress = mode.Progress;
            _settings = settings;
            _random = new Random(mode.CombatSession.Runtime.Catalog.Rules.RandomSeed);
            _progress.Changed += PrepareNext;
        }

        private void PrepareNext()
        {
            if (_disposed || _busy || AwaitingChoice || !_progress.IsRunning)
            {
                return;
            }

            _busy = true;
            try
            {
                if (!_progress.TryAdvanceLevel())
                {
                    _mode.SetPaused(this, false);
                    return;
                }
                AwaitingChoice = true;
                ChoiceId = _progress.Level;
                _mode.SetPaused(this, true);
                var available = _mode.Growth.AvailableUpgrades();
                for (int i = available.Length - 1; i > 0; i--)
                {
                    int j = _random.Next(i + 1);
                    var swap = available[i];
                    available[i] = available[j];
                    available[j] = swap;
                }
                Choices = available.Take(_settings.ChoiceCount).ToArray();
                Changed?.Invoke();
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>按钮携带显示时的级别票据；旧面板回调无法替下一次升级选择或重复治疗。</summary>
        public bool Choose(long choiceId, string growthId)
        {
            if (_disposed || _busy || !AwaitingChoice || !_progress.IsRunning || choiceId != ChoiceId)
            {
                return false;
            }

            if (Choices.Length > 0 && !Choices.Any(x => x.Data.Id == growthId))
            {
                return false;
            }

            if (Choices.Length == 0 && growthId != null)
            {
                return false;
            }

            _busy = true;
            try
            {
                bool applied = Choices.Length == 0 ? _mode.Growth.CompleteFallback(choiceId) : _mode.Growth.CompleteChoice(choiceId, growthId);
                if (!applied)
                {
                    return false;
                }

                if (Choices.Length == 0)
                {
                    _progress.AddUpgradeGold(_settings.FallbackGold);
                }

                AwaitingChoice = false;
                Choices = Array.Empty<CombatGrowthAsset>();
            }
            finally
            {
                _busy = false;
            }
            PrepareNext();
            Changed?.Invoke();
            return true;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _progress.Changed -= PrepareNext;
            AwaitingChoice = false;
            Choices = Array.Empty<CombatGrowthAsset>();
            _mode.SetPaused(this, false);
            Changed = null;
        }
    }
}
