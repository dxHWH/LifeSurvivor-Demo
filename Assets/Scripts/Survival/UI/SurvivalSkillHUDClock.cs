using System;
using GamePlayArchitecture;

namespace LifeSurvivor
{
    /// <summary>
    /// 两个图标共用一份显示预约；只保存原时域的任务句柄，不保存冷却或剩余秒数。
    /// 成功操作后重排显示边界，就绪、暂停和结束仍归原 Ability/TimerScope 生命周期。
    /// </summary>
    public sealed class SurvivalSkillHUDClock : IDisposable
    {
        private readonly PlayerSkillRuntime _run;
        private readonly TimerScope _timers;
        private Action _changed;
        private TimerHandle _handle = TimerHandle.Invalid;
        private bool _disposed;

        public SurvivalSkillHUDClock(PlayerSkillRuntime run, Action changed)
        {
            _run = run ?? throw new ArgumentNullException(nameof(run));
            _timers = run.Owner.World.Timers;
            _changed = changed;
            _run.Changed += ScheduleNext;
            ScheduleNext();
        }

        private void ScheduleNext()
        {
            if (_disposed || _timers.IsDisposed)
            {
                return;
            }

            _timers.StopTimer(_handle);
            _handle = TimerHandle.Invalid;
            if (!_run.Owner.IsAlive)
            {
                return;
            }

            double next = Math.Min(
                            SurvivalSkillHUDReading.NextBoundary(_run.DodgeCooldownEndsAt, _timers.Time),
                            SurvivalSkillHUDReading.NextBoundary(_run.GrenadeCooldownEndsAt, _timers.Time));
            if (!double.IsPositiveInfinity(next))
            {
                _handle = _timers.ScheduleAt(next, OnBoundary, usesBudget: false, group: long.MaxValue);
            }
        }

        private void OnBoundary()
        {
            _handle = TimerHandle.Invalid;
            if (_disposed)
            {
                return;
            }

            _changed?.Invoke();
            ScheduleNext();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _run.Changed -= ScheduleNext;
            _timers.StopTimer(_handle);
            _handle = TimerHandle.Invalid;
            _changed = null;
        }
    }
}
