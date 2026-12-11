using System;
using System.Collections.Generic;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>
    /// 怪潮请求调度。时间来自本局 CombatWorld；本类不生成对象、不占池槽位、不修改共享配置。
    /// 普通请求入队时确定种类，实际出生时才读取当前轮次的增长。
    /// </summary>
    public sealed class WaveDirector
    {
        public sealed class Batch
        {
            public readonly string[] Types;
            public int Cursor;
            // 入队前没有欠量才允许首次集中投放；尝试后的剩余部分转为限速积压。
            public bool Fresh;

            internal Batch(string[] types, bool fresh)
            {
                Types = types;
                Fresh = fresh;
            }
        }

        private readonly CombatCatalog _catalog;
        private readonly Random _random;
        private double _roundStart;
        private double _nextBatch;
        private double _nextRefill;
        private bool _eliteRequested;
        private bool _fastEliteRequested;
        private bool _bossRequested;
        private bool _later;

        public WaveDefinition Settings
        {
            get;
        }

        public Queue<Batch> Normal
        {
            get;
        } = new Queue<Batch>();

        public Queue<string> Bosses
        {
            get;
        } = new Queue<string>();

        public int Round
        {
            get;
            private set;
        } = 1;

        public bool BossPresent
        {
            get;
            private set;
        }

        public double RoundTime
        {
            get;
            private set;
        }

        public bool RefillDue
        {
            get;
            private set;
        }

        public int PendingNormal
        {
            get;
            private set;
        }

        public string StageId => BossPresent ? Settings.BossStage : _later ? Settings.LaterStage : Settings.FirstStage;

        public WaveDirector(CombatCatalog catalog, string settingsId, double now)
        {
            _catalog = catalog;
            Settings = catalog.Get<WaveDefinition>(settingsId);
            _random = new Random(catalog.Rules.RandomSeed);
            BeginRound(now);
        }

        /// <summary>按原定时刻排请求；卡顿跨时间点不丢批次，补发机会最多保留一份。</summary>
        public void Advance(double now)
        {
            RoundTime = Math.Max(0, now - _roundStart);
            if (!_eliteRequested && RoundTime >= Settings.EliteAt)
            {
                _eliteRequested = true;
                Bosses.Enqueue(Settings.EliteCharacter);
            }
            if (!_fastEliteRequested && !string.IsNullOrEmpty(Settings.FastEliteCharacter) && RoundTime >= Settings.FastEliteAt)
            {
                _fastEliteRequested = true;
                Bosses.Enqueue(Settings.FastEliteCharacter);
            }
            if (!_bossRequested && RoundTime >= Settings.BossAt)
            {
                _bossRequested = true;
                Bosses.Enqueue(Settings.BossCharacter);
            }
            while (_nextBatch <= now)
            {
                if (!_later && _nextBatch >= _roundStart + Settings.EliteAt)
                {
                    _later = true;
                    _nextBatch = _roundStart + Settings.EliteAt;
                }
                EnqueueBatch();
                double next = _nextBatch + _catalog.Get<WaveStageDefinition>(StageId).Interval;
                _nextBatch = !_later ? Math.Min(next, _roundStart + Settings.EliteAt) : next;
            }
            RefillDue = now >= _nextRefill;
            if (RefillDue)
            {
                _nextRefill = now + Settings.RefillInterval;
            }
        }

        private void EnqueueBatch()
        {
            var stage = _catalog.Get<WaveStageDefinition>(StageId);
            int count = (int)Math.Floor(Math.Min(Settings.MaxBatch,
                (long)stage.BaseCount + (long)(Round - 1) * Settings.BatchPerRound) * stage.CountMultiplier);
            int fast = (int)((long)count * stage.FastWeight / (stage.NormalWeight + stage.FastWeight));
            int ranged = string.IsNullOrEmpty(Settings.RangedCharacter) ? 0 : Math.Min(stage.RangedCount, count - fast);
            var types = new string[count];
            // 替换普通名额后仍按同一随机序列洗牌；跨阶段/跨轮积压保存这个已确定的种类数组。
            for (int i = 0; i < count; i++)
            {
                types[i] = i < fast ? Settings.FastCharacter :
                                i < fast + ranged ? Settings.RangedCharacter : Settings.NormalCharacter;
            }

            for (int i = count - 1; i > 0; i--)
            {
                int j = _random.Next(i + 1);
                string swap = types[i];
                types[i] = types[j];
                types[j] = swap;
            }
            if (count == 0)
            {
                return;
            }

            Normal.Enqueue(new Batch(types, Normal.Count == 0));
            PendingNormal = checked(PendingNormal + count);
        }

        public void ConsumeNormal()
        {
            var batch = Normal.Peek();
            batch.Cursor++;
            PendingNormal--;
            if (batch.Cursor == batch.Types.Length)
            {
                Normal.Dequeue();
            }
        }

        /// <summary>实际入场才减半未来批次，旧欠量不变；下一批等待完整间隔。</summary>
        public void BossEntered(double now)
        {
            BossPresent = true;
            _nextBatch = now + _catalog.Get<WaveStageDefinition>(Settings.BossStage).Interval;
        }

        /// <summary>刷怪器按 Boss 出生身份确认一次；跨轮不清普通积压。</summary>
        public void BossDefeated(double now)
        {
            Round = checked(Round + 1);
            BeginRound(now);
        }

        /// <summary>结束会话时释放未投放请求；只有换轮才保留积压。</summary>
        public void CancelPending()
        {
            Normal.Clear();
            Bosses.Clear();
            PendingNormal = 0;
            RefillDue = false;
            BossPresent = false;
        }

        private void BeginRound(double now)
        {
            _roundStart = now;
            RoundTime = 0;
            _nextBatch = now;
            _nextRefill = now + Settings.RefillInterval;
            _eliteRequested = _fastEliteRequested = _bossRequested = _later = BossPresent = RefillDue = false;
        }
    }
}
