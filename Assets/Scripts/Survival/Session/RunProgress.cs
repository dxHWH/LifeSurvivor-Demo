using System;
using System.Collections.Generic;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>
    /// 本局已获得的经验、金币和击杀。GameMode 每局创建新实例，结束后保留只读结果供后续 HUD/结算读取。
    /// 总经验只增加，已消费经验用于计算当前经验条；HUD、升级服务和结算共用此实例，不保存永久钱包。
    /// </summary>
    public sealed class RunProgress
    {
        private readonly HashSet<CombatIdentity> _countedDeaths = new HashSet<CombatIdentity>();

        public Guid SessionId
        {
            get;
        }

        public bool IsRunning
        {
            get;
            private set;
        } = true;

        public long Experience
        {
            get;
            private set;
        }

        public long Gold
        {
            get;
            private set;
        }

        public long Kills
        {
            get;
            private set;
        }

        public long EliteKills
        {
            get;
            private set;
        }

        public long BossKills
        {
            get;
            private set;
        }

        public int Level
        {
            get;
            private set;
        } = 1;

        public long SpentExperience
        {
            get;
            private set;
        }

        public long CurrentExperience => Experience - SpentExperience;

        public long NextLevelExperience => _levels.FirstExperience + (long)(Level - 1) * _levels.ExperiencePerLevel;

        public double SurvivalSeconds
        {
            get;
            private set;
        }

        public RunEndReason EndReason
        {
            get;
            private set;
        }

        private readonly RunLevelDefinition _levels;

        // 数值提交后才通知，UI 的同步回调不能令同一奖励再次入账。
        public event Action Changed;

        public RunProgress(Guid sessionId, RunLevelDefinition levels)
        {
            if (sessionId == Guid.Empty)
            {
                throw new ArgumentException("A run needs a combat session.", nameof(sessionId));
            }

            SessionId = sessionId;
            _levels = (RunLevelDefinition)(levels ?? throw new ArgumentNullException(nameof(levels))).Copy();
        }

        /// <summary>以会话和出生序号去重；返回 true 才能继续生成该次死亡的掉落。</summary>
        internal bool TryRecordKill(DamageResult result, EnemyKind kind)
        {
            if (!IsRunning || !result.Applied || !result.Killed || result.Target.Session != SessionId ||
                !_countedDeaths.Add(result.Target))
            {
                return false;
            }

            Kills = checked(Kills + 1);
            if (kind == EnemyKind.Elite)
            {
                EliteKills = checked(EliteKills + 1);
            }

            if (kind == EnemyKind.Boss)
            {
                BossKills = checked(BossKills + 1);
            }

            Changed?.Invoke();
            return true;
        }

        /// <summary>仅由掉落管理器在锁定本次拾取后调用；物品本身负责每次租用只可领取一次。</summary>
        internal bool TryAddPickup(Guid sessionId, PickupKind kind, int amount)
        {
            if (!IsRunning || sessionId != SessionId || amount <= 0)
            {
                return false;
            }

            switch (kind)
            {
                case PickupKind.Experience:
                    Experience = checked(Experience + amount);
                    break;
                case PickupKind.Gold:
                    Gold = checked(Gold + amount);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
            Changed?.Invoke();
            return true;
        }

        /// <summary>结束幂等；不把未拾取的地面金币加入结果，不触发永久存档。</summary>
        internal void Stop(double seconds, RunEndReason reason)
        {
            if (!IsRunning)
            {
                return;
            }

            IsRunning = false;
            SurvivalSeconds = seconds;
            EndReason = reason;
            Changed?.Invoke();
        }

        /// <summary>升级服务一次只消费一级；新等级的候选完成之前不能再次调用。</summary>
        internal bool TryAdvanceLevel()
        {
            if (!IsRunning || CurrentExperience < NextLevelExperience || Level == int.MaxValue)
            {
                return false;
            }

            SpentExperience = checked(SpentExperience + NextLevelExperience);
            Level++;
            Changed?.Invoke();
            return true;
        }

        internal void AddUpgradeGold(int amount)
        {
            if (!IsRunning || amount < 0)
            {
                throw new InvalidOperationException("Invalid upgrade reward.");
            }

            Gold = checked(Gold + amount);
            Changed?.Invoke();
        }
    }

    public enum RunEndReason
    {
        Defeated,
        Voluntary
    }
}
