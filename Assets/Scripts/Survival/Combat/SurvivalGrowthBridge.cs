using System;
using System.Collections.Generic;
using System.Linq;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 为后续存档/升级界面提供实用接入：永久等级出生前重建、局内选定武器升级、每级治疗一次。
    /// 本类不生成候选 UI、不保存金币或经验；所有收益通过统一 Buff 入口提交。
    /// </summary>
    public sealed class SurvivalGrowthBridge : MonoBehaviour
    {
        [SerializeField] private SurvivalGrowthSettings settings;
        private readonly Dictionary<string, int> _permanent = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _levels = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<long> _completedChoices = new HashSet<long>();
        private CombatantBehaviour _player;
        public IReadOnlyDictionary<string, int> RunLevels => _levels;

        /// <summary>加载存档后、开局前调用；只接收配置列出的永久项目，非法等级立即报错。</summary>
        public void SetPermanentLevels(IReadOnlyDictionary<string, int> levels)
        {
            ValidateSettings();
            var next = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var pair in levels)
            {
                var asset = settings.Permanent.SingleOrDefault(x => x.Data.Id == pair.Key);
                if (asset == null || pair.Value < 0 || (asset.Data.HasLevelCap && pair.Value > asset.Data.LevelCap)) throw new ArgumentException("Invalid permanent growth: " + pair.Key);
                next.Add(pair.Key, pair.Value);
            }
            _permanent.Clear(); foreach (var pair in next) _permanent.Add(pair.Key, pair.Value);
        }
        public void StartRun(CombatantBehaviour player, CombatSessionBehaviour session)
        {
            ValidateSettings();
            _levels.Clear(); _completedChoices.Clear(); _player = player;
            player.Initialize(session, entity =>
            {
                foreach (var asset in settings.Permanent)
                    if (_permanent.TryGetValue(asset.Data.Id, out int level)) entity.Buffs.ApplyGrowth(asset.Data.Id, level, entity.Capture());
            });
        }
        /// <summary>已满级项目退出后续候选；调用者可在连续升级的每次选择后重新读取。</summary>
        public CombatGrowthAsset[] AvailableUpgrades()
        {
            ValidateSettings();
            return settings.RunUpgrades.Where(x => !x.Data.HasLevelCap || GetLevel(x.Data.Id) < x.Data.LevelCap).ToArray();
        }
        public int GetLevel(string id) => _levels.TryGetValue(id, out int level) ? level : 0;

        /// <summary>
        /// choiceId 是本局每次升级的唯一标识。重复按钮/回调不重复强化和治疗；保持调用方已有暂停。
        /// 连续升级由外层保留同一暂停令牌，最后一次选择完成之后才释放该令牌。
        /// </summary>
        public bool CompleteChoice(long choiceId, string growthId)
        {
            if (_player == null || !_player.Target.IsAlive || _player.Weapon == null || _completedChoices.Contains(choiceId)) return false;
            var asset = settings.RunUpgrades.SingleOrDefault(x => x.Data.Id == growthId);
            if (asset == null) throw new ArgumentException("Unknown run upgrade: " + growthId);
            int next = checked(GetLevel(growthId) + 1);
            if (asset.Data.HasLevelCap && next > asset.Data.LevelCap) return false;
            // 先登记票据，治疗通知中的重入不能再次完成同一级。
            _completedChoices.Add(choiceId);
            _player.Runtime.Buffs.ApplyGrowth(growthId, next, _player.Runtime.Capture(_player.Weapon.Instance), _player.Weapon.Instance);
            _levels[growthId] = next;
            _player.Runtime.Buffs.Apply(settings.LevelHeal.Data.Id, _player.Runtime.Capture(), new EffectExecution(), "level:" + choiceId);
            // 外部通知异常不撤回票据：已经执行的强化/治疗不能靠再次点击重复提交。
            return true;
        }

        /// <summary>候选确已耗尽时仍按级治疗；沿用同一票据集合，金币由唯一 RunProgress 入账。</summary>
        public bool CompleteFallback(long choiceId)
        {
            if (_player == null || !_player.Target.IsAlive || _completedChoices.Contains(choiceId) || AvailableUpgrades().Length != 0) return false;
            _completedChoices.Add(choiceId);
            _player.Runtime.Buffs.Apply(settings.LevelHeal.Data.Id, _player.Runtime.Capture(), new EffectExecution(), "level:" + choiceId);
            return true;
        }

        /// <summary>结束后释放玩家和旧选择票据；永久等级保留给下一局重建。</summary>
        public void StopRun() { _player = null; _completedChoices.Clear(); _levels.Clear(); }
        private void ValidateSettings()
        {
            if (settings == null || settings.LevelHeal == null || settings.Permanent == null || settings.RunUpgrades == null ||
                settings.Permanent.Any(x => x == null) || settings.RunUpgrades.Any(x => x == null) ||
                settings.Permanent.Select(x => x.Data.Id).Distinct().Count() != settings.Permanent.Length ||
                settings.RunUpgrades.Select(x => x.Data.Id).Distinct().Count() != settings.RunUpgrades.Length)
                throw new InvalidOperationException("Assign valid Survival Growth Settings without duplicate IDs.");
        }
    }
}
