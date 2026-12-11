using System;
using GamePlayArchitecture.Combat;
using UnityEngine;
using UnityEngine.UI;
using EventBus = GamePlayArchitecture.EventSystem;

namespace LifeSurvivor
{
    /// <summary>购买页通过框架总线提交显示凭据、接收存档状态和购买结果，不轮询钱包。</summary>
    public sealed class PermanentUpgradePanel : MonoBehaviour
    {
        [Serializable]
        public sealed class Row
        {
            public CombatPermanentOfferAsset Offer;
            public Button Buy;
            public Text Title;
            public Text Benefit;
            public Text Level;
            public Text Details;
            public Text Action;
            public Image[] LevelMarks;
        }

        [SerializeField]
        private ATopDownGameMode mode;
        [SerializeField]
        private SurvivalUITheme theme;
        [SerializeField]
        private Row[] rows;
        [SerializeField]
        private Text balanceText;
        [SerializeField]
        private Text feedbackText;
        [SerializeField]
        private Button backButton;
        private PermanentPurchaseQuote[] _quotes;
        private PermanentProgress _shownState;
        private bool _shownReady;
        private string _message = "";
        private bool _messageError;
        private EventBus _bus;
        private UIEventSubscriptions _subscriptions;
        private readonly UICommandGate _commands = new UICommandGate();
        private Guid _displaySession;
        private SurvivalPhase _displayPhase;
        private long _activation;

        public Button BackButton => backButton;

        public Button FirstButton => mode.Permanent?.IsReady == true && rows.Length > 0 ? rows[0].Buy : backButton;

        private void Awake()
        {
            _quotes = new PermanentPurchaseQuote[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                int index = i;
                rows[i].Buy.onClick.AddListener(() => RequestPurchase(index));
            }
        }

        private void OnEnable()
        {
            ++_activation;
            _commands.Invalidate();
            _message = "";
            _messageError = false;
            _bus = EventBus.Instance;
            if (_bus == null)
            {
                return;
            }

            _subscriptions = new UIEventSubscriptions(_bus);
            _subscriptions.Listen<PermanentProgressChanged>(OnProgressChanged);
            _subscriptions.Listen<PermanentPurchaseRequested>(OnPurchaseRequested);
            _subscriptions.Listen<PermanentPurchaseFinished>(OnPurchaseFinished);
            Refresh();
        }

        private void OnDisable()
        {
            _commands.Invalidate();
            _subscriptions?.Dispose();
            _subscriptions = null;
        }

        private void RequestPurchase(int index)
        {
            if (!isActiveAndEnabled || _bus == null || index < 0 || index >= _quotes.Length)
            {
                return;
            }
            // 排队时保留当前价格凭据，派发时不能用下一等级的新报价替换。
            _bus.Trigger(new PermanentPurchaseRequested(this, _commands.Issue(_displaySession, _displayPhase), _quotes[index]));
        }

        private void OnPurchaseRequested(PermanentPurchaseRequested request)
        {
            if (request.Target != this || !isActiveAndEnabled || mode.Phase != SurvivalPhase.MainMenu ||
                !_commands.TryAccept(request.Ticket, mode.Progress?.SessionId ?? Guid.Empty, mode.Phase))
            {
                return;
            }

            var result = mode.Permanent.Purchase(request.Quote);
            _bus.Trigger(new PermanentPurchaseFinished(this, _activation, result, mode.Permanent.Error));
        }

        private void OnProgressChanged(PermanentProgressChanged change)
        {
            if (change.Source == mode.Permanent)
            {
                Refresh();
            }
        }

        private void OnPurchaseFinished(PermanentPurchaseFinished result)
        {
            if (result.Target != this || result.Activation != _activation || mode.Phase != SurvivalPhase.MainMenu)
            {
                return;
            }

            _messageError = result.Result == PermanentPurchaseResult.SaveFailed || result.Result == PermanentPurchaseResult.Unavailable;
            switch (result.Result)
            {
                case PermanentPurchaseResult.Purchased:
                    _message = "购买成功";
                    break;
                case PermanentPurchaseResult.InsufficientGold:
                    _message = "金币不足";
                    break;
                case PermanentPurchaseResult.MaxLevel:
                    _message = "已满级";
                    break;
                case PermanentPurchaseResult.StaleQuote:
                    _message = "列表已更新，请重选";
                    break;
                case PermanentPurchaseResult.SaveFailed:
                    _message = "保存失败，尚未扣款";
                    break;
                default:
                    _message = "存档读取失败，请返回重试";
                    break;
            }
            Refresh();
        }

        private void Refresh()
        {
            _commands.Invalidate();
            _displaySession = mode.Progress?.SessionId ?? Guid.Empty;
            _displayPhase = mode.Phase;
            var progress = mode.Permanent;
            _shownState = progress?.State;
            _shownReady = progress?.IsReady == true;
            balanceText.text = "永久金币  " + (_shownReady ? _shownState.Gold.ToString() : "—");
            feedbackText.text = !string.IsNullOrEmpty(_message) ? _message : !_shownReady ? "存档读取失败" :
                !string.IsNullOrEmpty(progress.Notice) ? progress.Notice : "";
            // 没有操作结果或错误时不展示常驻说明；必要反馈使用正常正文大小。
            feedbackText.gameObject.SetActive(!string.IsNullOrEmpty(feedbackText.text));
            feedbackText.color = _messageError || !_shownReady ? theme.Danger : theme.Accent;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                _quotes[i] = _shownReady ? progress.Quote(row.Offer.Data.Id) : null;
                row.Buy.interactable = _quotes[i] != null;
                row.Title.text = row.Offer.Data.Title;
                if (_quotes[i] == null)
                {
                    row.Benefit.text = "—";
                    row.Level.text = "等级 —";
                    row.Details.text = "进度不可用";
                    row.Action.text = "暂不可购买";
                    RefreshMarks(row, 0);
                    continue;
                }
                var offer = progress.Catalog.Get<PermanentOfferDefinition>(row.Offer.Data.Id);
                var growth = progress.Catalog.Get<GrowthDefinition>(offer.Growth);
                var quote = _quotes[i];
                row.Title.text = offer.Title;
                row.Benefit.text = "每级 " + SurvivalUI.DescribeGrowth(progress.Catalog, growth);
                row.Level.text = quote.Level + " 级";
                row.Details.text = quote.AtCap ? "" : quote.Price + " 金币";
                row.Details.color = quote.AtCap ? theme.Health : theme.Accent;
                RefreshMarks(row, quote.Level);
                // 不足或满级仍可聚焦，键鼠/手柄都能查看明确反馈，不会丢失菜单选择。
                row.Action.text = quote.AtCap ? "已满级" : _shownState.Gold < quote.Price ? "金币不足" : "购买";
            }
        }

        private void RefreshMarks(Row row, int level)
        {
            // 标记数量由正式场景保存；当前规则为五级，真实等级仍以服务状态为准。
            for (int i = 0; i < row.LevelMarks.Length; i++)
            {
                row.LevelMarks[i].color = i < level ? theme.Health : theme.Border;
            }
        }
    }
}
