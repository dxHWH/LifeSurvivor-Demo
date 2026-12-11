using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>显示时产生的购买凭据；构造器不向 UI 开放，同一凭据不能购买下一等级。</summary>
    public sealed class PermanentPurchaseQuote
    {
        internal Guid Generation
        {
            get;
        }

        public string OfferId
        {
            get;
        }

        public long Revision
        {
            get;
        }

        public int Level
        {
            get;
        }

        public int Price
        {
            get;
        }

        public bool AtCap
        {
            get;
        }

        internal PermanentPurchaseQuote(Guid generation, string id, long revision, int level, int price, bool atCap)
        {
            Generation = generation;
            OfferId = id;
            Revision = revision;
            Level = level;
            Price = price;
            AtCap = atCap;
        }
    }

    public enum PermanentPurchaseResult
    {
        Purchased,
        InsufficientGold,
        MaxLevel,
        StaleQuote,
        SaveFailed,
        Unavailable
    }

    /// <summary>
    /// 钱包、永久等级与结算凭据只从这里提交。先生成候选、保存，再发布同一个不可变状态。
    /// 结算使用原 RunProgress；不复制本局计数，不根据退出事件补发金币。
    /// </summary>
    public sealed class PermanentUpgradeService
    {
        private readonly IProgressStore _store;
        private readonly Dictionary<string, PermanentOfferDefinition> _offers;
        private readonly Dictionary<string, GrowthDefinition> _growth;
        private Guid _generation = Guid.NewGuid();
        private bool _busy;

        public PermanentProgress State
        {
            get;
            private set;
        }

        public bool IsReady
        {
            get;
            private set;
        }

        public string Error
        {
            get;
            private set;
        } = "";

        public string Notice
        {
            get;
            private set;
        } = "";

        public PermanentUpgradeService(IProgressStore store, CombatCatalog catalog)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _offers = catalog.All<PermanentOfferDefinition>().ToDictionary(x => x.Id, x => (PermanentOfferDefinition)x.Copy(), StringComparer.Ordinal);
            _growth = _offers.Values.ToDictionary(x => x.Growth, x => (GrowthDefinition)catalog.Get<GrowthDefinition>(x.Growth).Copy(), StringComparer.Ordinal);
            if (_offers.Count == 0)
            {
                throw new InvalidOperationException("缺少永久购买配置。");
            }
        }

        public bool Reload()
        {
            if (_busy)
            {
                return false;
            }

            _busy = true;
            try
            {
                var loaded = _store.Load(out string notice);
                if (State != null && State.Revision > 0 && loaded.Revision == 0)
                {
                    throw new InvalidDataException("已保存的主档与备份都已缺失，保留内存进度并停止写入。请恢复原文件后重试。");
                }

                foreach (var pair in loaded.Levels)
                {
                    if (!_growth.TryGetValue(pair.Key, out var growth) || pair.Value > growth.LevelCap)
                    {
                        throw new InvalidDataException("存档包含当前配置不支持的成长等级，原数据已保留。");
                    }
                }

                State = loaded;
                IsReady = true;
                Error = "";
                if (!string.IsNullOrEmpty(notice))
                {
                    Notice = notice;
                }

                _generation = Guid.NewGuid();
                return true;
            }
            catch (Exception error)
            {
                // 读取失败时仍保留已知快照，但禁止使用它继续开始、购买或覆盖文件。
                IsReady = false;
                Error = error.Message;
                return false;
            }
            finally
            {
                _busy = false;
            }
        }

        public PermanentPurchaseQuote Quote(string offerId)
        {
            if (!IsReady || !_offers.TryGetValue(offerId, out var offer))
            {
                return null;
            }

            int level = State.Level(offer.Growth);
            bool capped = level >= _growth[offer.Growth].LevelCap;
            return new PermanentPurchaseQuote(_generation, offerId, State.Revision, level,
                capped ? 0 : offer.Prices.Single(x => x.Level == level + 1).Gold, capped);
        }

        public PermanentPurchaseResult Purchase(PermanentPurchaseQuote quote)
        {
            if (!IsReady || _busy)
            {
                return PermanentPurchaseResult.Unavailable;
            }

            if (quote == null || quote.Generation != _generation || quote.Revision != State.Revision ||
                            !_offers.TryGetValue(quote.OfferId, out var offer) || quote.Level != State.Level(offer.Growth))
            {
                return PermanentPurchaseResult.StaleQuote;
            }

            if (quote.AtCap)
            {
                return PermanentPurchaseResult.MaxLevel;
            }

            if (State.Gold < quote.Price)
            {
                return PermanentPurchaseResult.InsufficientGold;
            }

            _busy = true;
            try
            {
                var next = State.WithPurchase(offer.Growth, quote.Price);
                _store.Commit(State, next);
                State = next;
                Error = "";
                return PermanentPurchaseResult.Purchased;
            }
            catch (Exception error)
            {
                Error = error.Message;
                return PermanentPurchaseResult.SaveFailed;
            }
            finally
            {
                _busy = false;
            }
        }

        public long Settle(RunProgress result)
        {
            if (!IsReady || _busy)
            {
                throw new InvalidOperationException("永久进度尚不可用，请重新读取后重试。");
            }

            if (result == null || result.IsRunning || result.Gold < 0)
            {
                throw new InvalidOperationException("只能结算已冻结的有效对局。");
            }

            if (State.HasSettled(result.SessionId))
            {
                return State.Gold;
            }

            _busy = true;
            try
            {
                var next = State.WithSettlement(result.SessionId, result.Gold);
                _store.Commit(State, next);
                State = next;
                Error = "";
                return State.Gold;
            }
            catch (Exception error)
            {
                Error = error.Message;
                throw;
            }
            finally
            {
                _busy = false;
            }
        }
    }
}
