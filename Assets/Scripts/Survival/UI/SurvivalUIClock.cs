using System;
using GamePlayArchitecture;

namespace LifeSurvivor
{
    /// <summary>HUD 只显示整秒，使用原本局 TimerScope 到点通知；不创建第二份时钟或每帧轮询。</summary>
    public sealed class SurvivalUIClock : IDisposable
    {
        private readonly TimerScope _timers;
        private Action _changed;
        private TimerHandle _handle;
        private bool _disposed;

        public SurvivalUIClock(TimerScope timers, Action changed)
        {
            _timers = timers;
            _changed = changed;
            ScheduleNext();
        }

        private void ScheduleNext()
        {
            if (_disposed || _timers.IsDisposed)
            {
                return;
            }
            // 显示通知不占战斗周期回调预算，暂停、结束仍由同一个时域控制。
            _handle = _timers.ScheduleAt(Math.Floor(_timers.Time) + 1, OnSecond, usesBudget: false);
        }

        private void OnSecond()
        {
            if (_disposed)
            {
                return;
            }

            _changed();
            ScheduleNext();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _timers.StopTimer(_handle);
            _changed = null;
        }
    }
}
