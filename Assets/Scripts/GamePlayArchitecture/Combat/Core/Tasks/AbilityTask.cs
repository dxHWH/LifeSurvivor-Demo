using System;

namespace GamePlayArchitecture.Combat
{
    public enum AbilityTaskState
    {
        Running,
        Completed,
        Cancelled,
        TimedOut
    }

    /// <summary>
    /// 一次技能执行拥有的工作。先锁定完成状态、停止计时并移出运行实例，再调用后续阶段；
    /// 回调重入、取消和过期信号都不能让同一任务完成两次。Dispose 只清理，不执行成功回调。
    /// </summary>
    public abstract class AbilityTask : IDisposable
    {
        protected readonly AbilityExecution Execution;
        protected TimerHandle Timer = TimerHandle.Invalid;

        public AbilityTaskState State
        {
            get;
            private set;
        } = AbilityTaskState.Running;

        protected AbilityTask(AbilityExecution execution)
        {
            Execution = execution;
            execution.Track(this);
        }

        protected void Finish(AbilityTaskState state, Action continuation)
        {
            if (State != AbilityTaskState.Running)
            {
                return;
            }

            if (!Execution.IsActive || !Execution.Owner.IsAlive)
            {
                Dispose();
                return;
            }
            State = state;
            Execution.Owner.World.Timers.StopTimer(Timer);
            Timer = TimerHandle.Invalid;
            Execution.Untrack(this);
            try
            {
                continuation?.Invoke();
            }
            catch
            {
                Execution.Fail(AbilityFailure.Faulted);
                throw;
            }
        }

        public void Dispose()
        {
            if (State != AbilityTaskState.Running)
            {
                return;
            }

            State = AbilityTaskState.Cancelled;
            Execution.Owner.World.Timers.StopTimer(Timer);
            Timer = TimerHandle.Invalid;
            Execution.Untrack(this);
        }
    }

    public sealed class WaitDelayTask : AbilityTask
    {
        internal WaitDelayTask(AbilityExecution execution, double seconds, Action completed) : base(execution)
        {
            try
            {
                // 时长在创建前验证为正；有限阶段不消耗周期伤害预算，也不另起 Unity 协程或 Update。
                Timer = execution.Owner.World.Timers.ScheduleAt(execution.Owner.World.Time + seconds,
                    () => Finish(AbilityTaskState.Completed, completed), usesBudget: false, group: long.MaxValue);
            }
            catch
            {
                Dispose();
                throw;
            }
        }
    }

    /// <summary>信号必须投递到精确的授予句柄和执行 ID；上一轮动画回调无法完成下一轮等待。</summary>
    public sealed class WaitGameplayEventTask : AbilityTask
    {
        private readonly string _tag;
        private readonly Action<AbilitySignal> _completed;

        internal WaitGameplayEventTask(AbilityExecution execution, string tag, double timeout, Action<AbilitySignal> completed) : base(execution)
        {
            _tag = tag;
            _completed = completed;
            try
            {
                if (timeout > 0)
                {
                    Timer = execution.Owner.World.Timers.ScheduleAt(execution.Owner.World.Time + timeout,
                        () => Finish(AbilityTaskState.TimedOut, () => execution.Fail(AbilityFailure.Timeout)), usesBudget: false, group: long.MaxValue);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal bool Signal(AbilitySignal signal)
        {
            if (State != AbilityTaskState.Running || signal.Tag != _tag)
            {
                return false;
            }

            Finish(AbilityTaskState.Completed, () => _completed?.Invoke(signal));
            return true;
        }
    }
}
