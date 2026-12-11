using System;
using System.Collections.Generic;
using GamePlayArchitecture;
using EventBus = GamePlayArchitecture.EventSystem;

namespace LifeSurvivor
{
    [Flags]
    public enum SurvivalUIChange
    {
        Flow = 1,
        Health = 2,
        Progress = 4,
        Clock = 8,
        Encounter = 16,
        Effects = 32,
        EffectTime = 64,
        All = Flow | Health | Progress | Clock | Encounter | Effects | EffectTime
    }

    /// <summary>只通知哪些显示需要重读；数据仍来自原 GameMode、RunProgress 和角色属性。</summary>
    public sealed class SurvivalUIChanged : AbstractEventArgs
    {
        public ATopDownGameMode Mode
        {
            get;
        }

        public RunProgress Run
        {
            get;
        }

        public SurvivalUIChange Changes
        {
            get;
        }

        public long EffectHandle
        {
            get;
        }

        public SurvivalUIChanged(ATopDownGameMode mode, SurvivalUIChange changes, long effectHandle = 0)
        {
            Mode = mode;
            Run = mode.Progress;
            Changes = changes;
            EffectHandle = effectHandle;
            Priority = Priority.Appearance;
        }
    }

    /// <summary>读取、购买或结算尝试结束后通知，失败也必须刷新错误与可操作状态。</summary>
    public sealed class PermanentProgressChanged : AbstractEventArgs
    {
        public PermanentProgressBehaviour Source
        {
            get;
        }

        public PermanentProgressChanged(PermanentProgressBehaviour source)
        {
            Source = source;
            Priority = Priority.Appearance;
        }
    }

    public enum SurvivalUIAction
    {
        StartRun,
        ReturnToMenu,
        Resume,
        RequestEnd,
        CancelEnd,
        ConfirmEnd,
        OpenPermanent,
        ClosePermanent,
        ReloadProgress,
        RetrySettlement,
        ChooseUpgrade,
        Quit,
        Back,
        Pause,
        Cancel,
        OpenEffects,
        CloseEffects
    }

    /// <summary>按钮和输入回调只投递命令，逻辑优先级先于显示通知执行。</summary>
    public sealed class SurvivalUICommand : AbstractEventArgs
    {
        public SurvivalUI Target
        {
            get;
        }

        public UICommandTicket Ticket
        {
            get;
        }

        public SurvivalUIAction Action
        {
            get;
        }

        public long ChoiceId
        {
            get;
        }

        public string GrowthId
        {
            get;
        }

        public SurvivalUICommand(SurvivalUI target, UICommandTicket ticket, SurvivalUIAction action,
            long choiceId = -1, string growthId = null)
        {
            Target = target;
            Ticket = ticket;
            Action = action;
            ChoiceId = choiceId;
            GrowthId = growthId;
            Priority = Priority.Logic;
        }
    }

    public sealed class PermanentPurchaseRequested : AbstractEventArgs
    {
        public PermanentUpgradePanel Target
        {
            get;
        }

        public UICommandTicket Ticket
        {
            get;
        }

        public PermanentPurchaseQuote Quote
        {
            get;
        }

        public PermanentPurchaseRequested(PermanentUpgradePanel target, UICommandTicket ticket, PermanentPurchaseQuote quote)
        {
            Target = target;
            Ticket = ticket;
            Quote = quote;
            Priority = Priority.Logic;
        }
    }

    public sealed class PermanentPurchaseFinished : AbstractEventArgs
    {
        public PermanentUpgradePanel Target
        {
            get;
        }

        public long Activation
        {
            get;
        }

        public PermanentPurchaseResult Result
        {
            get;
        }

        public string Error
        {
            get;
        }

        public PermanentPurchaseFinished(PermanentUpgradePanel target, long activation, PermanentPurchaseResult result, string error)
        {
            Target = target;
            Activation = activation;
            Result = result;
            Error = error;
            Priority = Priority.Appearance;
        }
    }

    /// <summary>
    /// 总线会缓存投递时的委托；仅 UnRegister 不能撤回已排队回调。
    /// 每次启用创建独立订阅域，停用先封闭回调，再解除注册，重启也不会复活旧回调。
    /// </summary>
    public sealed class UIEventSubscriptions : IDisposable
    {
        private readonly EventBus _bus;
        private readonly List<Action> _remove = new List<Action>();
        private bool _disposed;

        public UIEventSubscriptions(EventBus bus)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        }

        public void Listen<T>(Action<T> listener) where T : IEventArgs
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(UIEventSubscriptions));
            }

            Action<T> guarded = value =>
            {
                if (_disposed)
                {
                    return;
                }
                // 视图异常仍进入 Console，不能截断总线里其他逻辑或显示通知的派发。
                try
                {
                    listener(value);
                }
                catch (Exception error)
                {
                    UnityEngine.Debug.LogException(error);
                }
            };
            _bus.Register(guarded);
            _remove.Add(() => _bus.UnRegister(guarded));
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var remove in _remove)
            {
                remove();
            }

            _remove.Clear();
        }
    }
}
