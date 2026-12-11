using System;

namespace GamePlayArchitecture
{
    /// <summary>
    /// 自研 TimerSystem 的手动计时域。普通帧计时和本域使用同一个 TimerScheduler 核心，
    /// 但本域按绝对时刻执行回调并保留预算之外的时间，适合有严格顺序的战斗模拟。
    /// Unity 中从 TimerSystem.CreateScope 创建；纯 C# 验证可直接构造同一实现。
    /// </summary>
    public sealed class TimerScope : IDisposable
    {
        private readonly TimerScheduler _scheduler = new TimerScheduler();
        private Action<TimerScope> _onDispose;

        public bool Paused
        {
            get;
            set;
        }

        public bool IsDisposed
        {
            get;
            private set;
        }

        public double Time => _scheduler.Time;

        public double PendingTime => _scheduler.PendingTime;

        public int Count => _scheduler.Count;

        public TimerScope()
        {
        }

        internal TimerScope(Action<TimerScope> onDispose)
        {
            _onDispose = onDispose;
        }

        /// <summary>
        /// 登记一个绝对时刻的单次回调。相同时刻按 group、item、登记顺序执行；
        /// usesBudget 为 true 的周期消耗调用者传入的预算，普通到期可不消耗。
        /// 回调开始前句柄就已失效，回调内取消、刷新、销毁或重新登记不会误删新任务。
        /// </summary>
        public TimerHandle ScheduleAt(double due, Action callback, bool usesBudget = true, long group = 0, long item = 0)
        {
            if (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(TimerScope));
            }

            return _scheduler.ScheduleAt(due, callback, usesBudget, group, item);
        }

        public void StopTimer(TimerHandle handle) => _scheduler.StopTimer(handle);

        public bool IsHandleValid(TimerHandle handle) => !IsDisposed && _scheduler.IsHandleValid(handle);

        /// <summary>
        /// 返回真正完成的推进量。预算耗尽时不跳过中间事件；下一次 Advance（包括传 0）接着补跳。
        /// 暂停期间传入的增量不累计，已有欠下的时间保持；回调中暂停/结束也会立即停止本次派发。
        /// </summary>
        public double Advance(double deltaTime, int callbackBudget, Func<bool> canContinue = null)
        {
            return _scheduler.Advance(deltaTime, callbackBudget,
                () => !Paused && !IsDisposed && (canContinue == null || canContinue()));
        }

        public void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            IsDisposed = true;
            _scheduler.Clear();
            var callback = _onDispose;
            _onDispose = null;
            callback?.Invoke(this);
        }
    }

    public sealed partial class TimerScheduler
    {
        private long _sequence;
        private double _horizon;
        private bool _advancing;

        public double Time
        {
            get;
            private set;
        }

        public double PendingTime => Math.Max(0, _horizon - Time);

        public int Count => _timerCount;

        internal TimerHandle ScheduleAt(double due, Action callback, bool usesBudget, long group, long item)
        {
            RequireFinite(due, nameof(due));
            if (due < Time)
            {
                throw new ArgumentOutOfRangeException(nameof(due), "Cannot schedule in the past.");
            }

            if (callback == null)
            {
                throw new ArgumentNullException(nameof(callback));
            }
            // 与旧 API 完全相同的槽位分配和 TimerHandle，不另造战斗专用的定时器列表。
            TimerHandle handle = CreateTimer(0, callback);
            ref TimerData data = ref _timers[_handleToIndex[handle.Index]];
            data.isScheduled = true;
            data.due = due;
            data.usesBudget = usesBudget;
            data.orderGroup = group;
            data.orderItem = item;
            data.sequence = checked(++_sequence);
            return handle;
        }

        internal double Advance(double deltaTime, int callbackBudget, Func<bool> canContinue)
        {
            RequireFinite(deltaTime, nameof(deltaTime));
            if (deltaTime < 0 || callbackBudget < 0)
            {
                throw new ArgumentOutOfRangeException();
            }

            if (_advancing)
            {
                throw new InvalidOperationException("A timer scope cannot recursively advance itself.");
            }

            if (!canContinue())
            {
                return 0;
            }

            double horizon = _horizon + deltaTime;
            RequireFinite(horizon, nameof(deltaTime));
            _horizon = horizon;
            double start = Time;
            _advancing = true;
            try
            {
                while (canContinue())
                {
                    int next = -1;
                    // 回调之后重新选择下一项，不缓存可能已被回调取消或刷新的过期事件。
                    for (int i = 0; i < _timerCount; ++i)
                    {
                        if (_timers[i].isScheduled && (next < 0 || ComesBefore(_timers[i], _timers[next])))
                        {
                            next = i;
                        }
                    }

                    if (next < 0 || _timers[next].due > _horizon)
                    {
                        Time = _horizon;
                        break;
                    }
                    TimerData data = _timers[next];
                    if (data.usesBudget && callbackBudget == 0)
                    {
                        break;
                    }

                    Time = Math.Max(Time, data.due);
                    if (data.usesBudget)
                    {
                        --callbackBudget;
                    }

                    int index = _indexToHandle[next];
                    StopTimer(new TimerHandle(index, _generations[index], _owner));
                    data.onComplete();
                }
            }
            finally
            {
                _advancing = false;
            }
            return Time - start;
        }

        private static bool ComesBefore(TimerData a, TimerData b)
        {
            if (a.due != b.due)
            {
                return a.due < b.due;
            }

            if (a.orderGroup != b.orderGroup)
            {
                return a.orderGroup < b.orderGroup;
            }

            if (a.orderItem != b.orderItem)
            {
                return a.orderItem < b.orderItem;
            }

            return a.sequence < b.sequence;
        }

        private static void RequireFinite(double value, string name)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(name);
            }
        }

        /// <summary>取消全部任务并释放委托；代数仍按正常停止递增，旧句柄以后也不会重新有效。</summary>
        public void Clear()
        {
            while (_timerCount > 0)
            {
                int index = _indexToHandle[_timerCount - 1];
                StopTimer(new TimerHandle(index, _generations[index], _owner));
            }
        }
    }
}
