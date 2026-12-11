using System;
using System.Collections.Generic;
using UnityEngine;

namespace GamePlayArchitecture
{
    /// <summary>
    /// 自研计时器的 Unity 入口。原有 CreateTimer/StopTimer 等接口继续走帧计时器；
    /// 战斗用 CreateScope 建立独立计时域，两者复用 TimerScheduler 的槽位、代数与取消机制。
    /// Update 只推进普通帧计时器，手动域只能由其所有者推进，避免一帧重复计时。
    /// </summary>
    public class TimerSystem : MonoSingleton<TimerSystem>
    {
        private readonly TimerScheduler _frames = new TimerScheduler(Debug.LogException);
        private readonly HashSet<TimerScope> _scopes = new HashSet<TimerScope>();

        public int ActiveScopeCount => _scopes.Count;

        protected override void Awake()
        {
            base.Awake();
        }

        private void Update() => Tick(Time.deltaTime, Time.unscaledDeltaTime);

        // 保留原有 Tick 入口，已有对象池/生命周期回归仍可确定性推进普通定时器。
        private void Tick(float scaledDeltaTime, float unscaledDeltaTime) => _frames.Tick(scaledDeltaTime, unscaledDeltaTime);

        /// <summary>
        /// 创建由调用方显式推进的计时域。每场战斗持有一个，暂停只影响这一域；
        /// Dispose 自动从 TimerSystem 注销并取消所有句柄。它不会被本组件 Update 推进。
        /// </summary>
        public TimerScope CreateScope()
        {
            var scope = new TimerScope(value => _scopes.Remove(value));
            _scopes.Add(scope);
            return scope;
        }

        public bool OwnsScope(TimerScope scope) => scope != null && _scopes.Contains(scope);

        /// <summary>兼容原帧计时 API；ActorPool 的延迟归还和已有演示无需修改调用方。</summary>
        public TimerHandle CreateTimer(float duration, Action onComplete,
            float interval = -1f, Action onTrigger = null, string timerName = null,
            bool isLoop = false, bool isUnScaled = false, bool isChase = true)
            => _frames.CreateTimer(duration, onComplete, interval, onTrigger, timerName, isLoop, isUnScaled, isChase);

        public void StopTimer(TimerHandle handle) => _frames.StopTimer(handle);

        public void StopTimer(string timerName) => _frames.StopTimer(timerName);

        public void SetPaused(TimerHandle handle, bool isPaused) => _frames.SetPaused(handle, isPaused);

        public void SetPaused(string timerName, bool isPaused) => _frames.SetPaused(timerName, isPaused);

        public float GetTimeRemaining(TimerHandle handle) => _frames.GetTimeRemaining(handle);

        public float GetTimeRemaining(string timerName) => _frames.GetTimeRemaining(timerName);

        public bool IsHandleValid(TimerHandle handle) => _frames.IsHandleValid(handle);

        public TimerHandle GetHandleByName(string timerName) => _frames.GetHandleByName(timerName);

        protected override void OnDestroy()
        {
            // 使用副本，因为 Dispose 会向宿主注销自己。退出后不遗留回调或旧场景引用。
            foreach (var scope in new List<TimerScope>(_scopes))
            {
                scope.Dispose();
            }

            _frames.Clear();
            base.OnDestroy();
        }
    }
}
