using System;
using System.IO;
using System.Linq;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>正式场景唯一持久化适配器；文件路径随 Unity 的 persistentDataPath，不保存活跃对局。</summary>
    [DisallowMultipleComponent]
    public sealed class PermanentProgressBehaviour : MonoBehaviour, IRunSettlementSink
    {
        [SerializeField]
        private CombatCatalogAsset catalog;
        [SerializeField]
        private SurvivalGrowthSettings growthSettings;
        private PermanentUpgradeService _service;
        private string _initializationError = "";

        public CombatCatalog Catalog
        {
            get;
            private set;
        }

        public bool IsReady => _service?.IsReady == true;

        public PermanentProgress State => _service?.State;

        public string Error => string.IsNullOrEmpty(_initializationError) ? _service?.Error ?? "尚未读取永久进度。" : _initializationError;

        public string Notice => _service?.Notice ?? "";

        public bool Reload()
        {
            try
            {
                if (_service == null)
                {
                    if (catalog == null || growthSettings == null)
                    {
                        throw new InvalidOperationException("请绑定永久进度的正式配置。");
                    }

                    Catalog = catalog.CreateRuntimeCatalog();
                    var configured = growthSettings.Permanent.Select(x => x.Data.Id).OrderBy(x => x).ToArray();
                    var offered = Catalog.All<PermanentOfferDefinition>().Select(x => x.Growth).OrderBy(x => x).ToArray();
                    if (!configured.SequenceEqual(offered))
                    {
                        throw new InvalidOperationException("购买列表与永久成长列表不一致。");
                    }

                    _service = new PermanentUpgradeService(new ProgressStore(Path.Combine(Application.persistentDataPath, "permanent-progress.sav")), Catalog);
                }
                _initializationError = "";
                return _service.Reload();
            }
            catch (Exception error)
            {
                _initializationError = error.Message;
                return false;
            }
            finally
            {
                NotifyChanged();
            }
        }

        public bool PrepareRun(SurvivalGrowthBridge growth)
        {
            if (!Reload())
            {
                return false;
            }

            growth.SetPermanentLevels(State.Levels);
            return true;
        }

        public PermanentPurchaseQuote Quote(string offerId) => _service?.Quote(offerId);

        public PermanentPurchaseResult Purchase(PermanentPurchaseQuote quote)
        {
            try
            {
                return _service?.Purchase(quote) ?? PermanentPurchaseResult.Unavailable;
            }
            finally
            {
                NotifyChanged();
            }
        }

        public long Settle(RunProgress result)
        {
            try
            {
                if (_service == null)
                {
                    throw new InvalidOperationException(Error);
                }

                return _service.Settle(result);
            }
            finally
            {
                NotifyChanged();
            }
        }

        private void NotifyChanged()
        {
            // 成功和失败都通知；视图只能读取唯一已提交状态，不能把“收到通知”当成保存成功。
            if (GamePlayArchitecture.EventSystem.HasInstance)
            {
                GamePlayArchitecture.EventSystem.Instance.Trigger(new PermanentProgressChanged(this));
            }
        }
    }
}
