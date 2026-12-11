using System;

namespace GamePlayArchitecture.Combat
{
    /// <summary>一局重复使用的怪潮时间表；只含配置，轮次、队列与实际入场时刻保存在玩法实例中。</summary>
    [Serializable]
    public sealed class WaveDefinition : Definition
    {
        public string FirstStage;
        public string LaterStage;
        public string BossStage;
        public string NormalCharacter;
        public string FastCharacter;
        public string EliteCharacter;
        public string BossCharacter;
        // 可选远程类型；阶段从原普通怪名额中替换，不增加批量或高速怪数量。
        public string RangedCharacter;
        // 可选快速精英：每轮独立时间点请求一次，与普通精英共用优先队列。
        public string FastEliteCharacter;
        public double FastEliteAt;
        public double EliteAt;
        public double BossAt;
        public double RefillInterval;
        public double HealthPerRound;
        public double DamagePerRound;
        public int MaxAlive;
        public int RefillNormal;
        public int RefillBoss;
        public int BatchPerRound;
        public int MaxBatch;

        public override Definition Copy() => (WaveDefinition)MemberwiseClone();
    }

    /// <summary>先计算批量与高速数量，再从普通名额中取 RangedCount 个远程请求；入队后类型不变。</summary>
    [Serializable]
    public sealed class WaveStageDefinition : Definition
    {
        public double Interval;
        public double CountMultiplier;
        public int BaseCount;
        public int NormalWeight;
        public int FastWeight;
        public int RangedCount;

        public override Definition Copy() => (WaveStageDefinition)MemberwiseClone();
    }

    /// <summary>冲刺的秒数、世界距离及首轮伤害；伤害仍经过接触技能的统一 Buff 管线。</summary>
    [Serializable]
    public sealed class BossDashDefinition : Definition
    {
        public string SpeedBuff;
        public double TriggerRange;
        public double WarningSeconds;
        public double Speed;
        public double Duration;
        public double RecoverySeconds;
        public double CooldownSeconds;
        public double Damage;

        public override Definition Copy() => (BossDashDefinition)MemberwiseClone();
    }

    /// <summary>升级经验曲线与候选耗尽奖励，不保存当前等级或经验。</summary>
    [Serializable]
    public sealed class RunLevelDefinition : Definition
    {
        public int FirstExperience;
        public int ExperiencePerLevel;
        public int ChoiceCount;
        public int FallbackGold;

        public override Definition Copy() => (RunLevelDefinition)MemberwiseClone();
    }
}
