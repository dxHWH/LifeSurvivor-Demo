using System;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>只预约下次秒数改变的显示通知；时间与到期都读取原效果和本局 TimerScope。</summary>
    public sealed class SurvivalEffectClock : IDisposable
    {
        private readonly BuffContainer _buffs;
        private readonly TimerScope _timers;
        private Action _changed;
        private TimerHandle _handle = TimerHandle.Invalid;
        private bool _disposed;

        public SurvivalEffectClock(BuffContainer buffs, TimerScope timers, Action changed)
        {
            _buffs = buffs;
            _timers = timers;
            _changed = changed;
            _buffs.Changed += OnEffects;
            ScheduleNext();
        }

        private void OnEffects(BuffChange change) => ScheduleNext();

        private void ScheduleNext()
        {
            if (_disposed || _timers.IsDisposed)
            {
                return;
            }

            _timers.StopTimer(_handle);
            _handle = TimerHandle.Invalid;
            double now = _timers.Time;

            double next = double.PositiveInfinity;
            foreach (var effect in _buffs.GetActiveEffects())
            {
                if (effect.Definition.Lifetime != BuffLifetime.Timed || effect.ExpiresAt <= now)
                {
                    continue;
                }

                double remaining = effect.ExpiresAt - now;
                double boundary = effect.ExpiresAt - Math.Max(0, Math.Ceiling(remaining) - 1);
                // 浮点边界不能反复预约当前时刻；这里不修改真实效果的到期时间。
                if (boundary <= now + 1e-9)
                {
                    boundary = Math.Min(effect.ExpiresAt, now + 1);
                }

                next = Math.Min(next, boundary);
            }
            if (!double.IsPositiveInfinity(next))
            {
                _handle = _timers.ScheduleAt(next, OnBoundary, usesBudget: false);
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
            _buffs.Changed -= OnEffects;
            _timers.StopTimer(_handle);
            _changed = null;
        }
    }
}
