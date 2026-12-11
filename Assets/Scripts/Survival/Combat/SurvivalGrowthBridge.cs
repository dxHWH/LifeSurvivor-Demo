using System;
using System.Collections.Generic;
using System.Linq;
using GamePlayArchitecture.Combat;
using UnityEngine;
using EventBus = GamePlayArchitecture.EventSystem;

namespace LifeSurvivor
{
    /// <summary>
    /// 管理永久与局内强化等级，在出生和升级时应用成长 Buff。
    /// </summary>
    public sealed class SurvivalGrowthBridge : MonoBehaviour
    {
        [SerializeField]
        private SurvivalGrowthSettings settings;
        private readonly Dictionary<string, int> _permanent = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _levels = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<long> _completedChoices = new HashSet<long>();
        private CombatantBehaviour _player;
        private EventBus _bus;
        private long _revision;

        public string SelectedWeapon
        {
            get;
            private set;
        }

        public IReadOnlyDictionary<string, int> RunLevels => _levels;

        public IReadOnlyDictionary<string, int> PermanentLevels => _permanent;

        private void OnEnable()
        {
            _bus = EventBus.Instance;
            if (_player != null && _player.Target.IsAlive)
            {
                NotifyGrowth();
            }
        }

        private void OnDisable()
        {
            _bus = null;
        }

        /// <summary>加载存档后、开局前调用；只接收配置列出的永久项目，非法等级立即报错。</summary>
        public void SetPermanentLevels(IReadOnlyDictionary<string, int> levels)
        {
            ValidateSettings();
            var next = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var pair in levels)
            {
                var asset = settings.Permanent.SingleOrDefault(x => x.Data.Id == pair.Key);
                if (asset == null || pair.Value < 0 || (asset.Data.HasLevelCap && pair.Value > asset.Data.LevelCap))
                {
                    throw new ArgumentException("Invalid permanent growth: " + pair.Key);
                }

                next.Add(pair.Key, pair.Value);
            }
            _permanent.Clear();
            foreach (var pair in next)
            {
                _permanent.Add(pair.Key, pair.Value);
            }
        }

        /// <summary>重置本局成长并提供出生前永久 Buff 回调；战斗出生由所属 Actor 统一创建。</summary>
        public Action<Combatant> PrepareRun(CombatantBehaviour player)
        {
            ValidateSettings();
            _levels.Clear();
            _completedChoices.Clear();
            SelectedWeapon = null;
            _player = player;
            ++_revision;
            return entity =>
{
    foreach (var asset in settings.Permanent)
    {
        if (_permanent.TryGetValue(asset.Data.Id, out int level))
        {
            entity.Buffs.ApplyGrowth(asset.Data.Id, level, entity.Capture());
        }
    }
};
        }

        /// <summary>已满级项目退出后续候选；调用者可在连续升级的每次选择后重新读取。</summary>
        public CombatGrowthAsset[] AvailableUpgrades()
        {
            ValidateSettings();
            return settings.RunUpgrades.Where(x => RunGrowthRules.CanChoose(x.Data, GetLevel(x.Data.Id), SelectedWeapon)).ToArray();
        }

        public int GetLevel(string id) => _levels.TryGetValue(id, out int level) ? level : 0;

        /// <summary>
        /// choiceId 是本局每次升级的唯一标识。重复按钮/回调不重复强化和治疗；保持调用方已有暂停。
        /// 连续升级由外层保留同一暂停令牌，最后一次选择完成之后才释放该令牌。
        /// </summary>
        public bool CompleteChoice(long choiceId, string growthId)
        {
            if (_player == null || !_player.Target.IsAlive || _player.Weapon == null || _completedChoices.Contains(choiceId))
            {
                return false;
            }

            var asset = settings.RunUpgrades.SingleOrDefault(x => x.Data.Id == growthId);
            if (asset == null)
            {
                throw new ArgumentException("Unknown run upgrade: " + growthId);
            }

            int next = checked(GetLevel(growthId) + 1);
            if (!RunGrowthRules.CanChoose(asset.Data, next - 1, SelectedWeapon))
            {
                return false;
            }
            // 先登记票据，治疗通知中的重入不能再次完成同一级。
            _completedChoices.Add(choiceId);
            var owner = _player.Runtime;
            if (!string.IsNullOrEmpty(asset.Data.UnlockWeapon))
            {
                // 先锁定再进入换武器和 Buff 通知；旧候选及通知重入都不能选出第二种弹药。
                SelectedWeapon = asset.Data.UnlockWeapon;
                if (!_player.EquipWeapon(SelectedWeapon) || !IsCurrentRun(owner))
                {
                    return false;
                }
                // 原换武器入口保留冷却进度；重建已获通用成长，永久贡献仍由原容器持有。
                foreach (var acquired in _levels.ToArray())
                {
                    if (!IsCurrentRun(owner) || _player.Weapon == null)
                    {
                        return false;
                    }

                    owner.Buffs.ApplyGrowth(acquired.Key, acquired.Value, owner.Capture(_player.Weapon.Instance), _player.Weapon.Instance);
                }
            }
            if (!IsCurrentRun(owner) || _player.Weapon == null)
            {
                return false;
            }

            if (!owner.Buffs.ApplyGrowth(growthId, next, owner.Capture(_player.Weapon.Instance), _player.Weapon.Instance).Applied)
            {
                return false;
            }

            if (!IsCurrentRun(owner))
            {
                return false;
            }

            _levels[growthId] = next;
            NotifyGrowth();
            owner.Buffs.Apply(settings.LevelHeal.Data.Id, owner.Capture(), new EffectExecution(), "level:" + choiceId);
            // 外部通知异常不撤回票据：已经执行的强化/治疗不能靠再次点击重复提交。
            return true;
        }

        /// <summary>候选确已耗尽时仍按级治疗；沿用同一票据集合，金币由唯一 RunProgress 入账。</summary>
        public bool CompleteFallback(long choiceId)
        {
            if (_player == null || !_player.Target.IsAlive || _completedChoices.Contains(choiceId) || AvailableUpgrades().Length != 0)
            {
                return false;
            }

            _completedChoices.Add(choiceId);
            NotifyGrowth();
            _player.Runtime.Buffs.Apply(settings.LevelHeal.Data.Id, _player.Runtime.Capture(), new EffectExecution(), "level:" + choiceId);
            return true;
        }

        /// <summary>结束后释放玩家和旧选择票据；永久等级保留给下一局重建。</summary>
        public void StopRun()
        {
            _player = null;
            _completedChoices.Clear();
            _levels.Clear();
            SelectedWeapon = null;
            ++_revision;
        }

        private bool IsCurrentRun(Combatant owner) => _player != null && ReferenceEquals(_player.Runtime, owner) && owner.IsAlive;

        private void NotifyGrowth()
        {
            if (_player == null || !_player.Target.IsAlive)
            {
                return;
            }

            _bus?.Trigger(new RunGrowthCommitted(this, _player.Runtime, ++_revision));
        }

        private void ValidateSettings()
        {
            if (settings == null || settings.LevelHeal == null || settings.Permanent == null || settings.RunUpgrades == null ||
                settings.Permanent.Any(x => x == null) || settings.RunUpgrades.Any(x => x == null) ||
                settings.Permanent.Select(x => x.Data.Id).Distinct().Count() != settings.Permanent.Length ||
                settings.RunUpgrades.Select(x => x.Data.Id).Distinct().Count() != settings.RunUpgrades.Length)
            {
                throw new InvalidOperationException("Assign valid Survival Growth Settings without duplicate IDs.");
            }
        }
    }
}
