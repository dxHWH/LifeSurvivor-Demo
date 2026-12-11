using System;
using System.Globalization;

namespace LifeSurvivor
{
    /// <summary>一次刷新时的显示读数；不保存到视图，不负责库存提交或冷却推进。</summary>
    public readonly struct SurvivalSkillHUDReading
    {
        public double DodgeRemaining
        {
            get;
        }

        public double GrenadeRemaining
        {
            get;
        }

        public int Grenades
        {
            get;
        }

        public int GrenadeCapacity
        {
            get;
        }

        private SurvivalSkillHUDReading(PlayerSkillRuntime run)
        {
            double now = run.Owner.World.Time;
            DodgeRemaining = Math.Max(0, run.DodgeCooldownEndsAt - now);
            GrenadeRemaining = Math.Max(0, run.GrenadeCooldownEndsAt - now);
            Grenades = run.Grenades;
            GrenadeCapacity = run.GrenadeCapacity;
        }

        public static SurvivalSkillHUDReading Read(PlayerSkillRuntime run)
        {
            if (run == null)
            {
                throw new ArgumentNullException(nameof(run));
            }

            return new SurvivalSkillHUDReading(run);
        }

        public static string Seconds(double remaining)
        {
            if (remaining <= 0)
            {
                return "";
            }

            if (remaining >= 10)
            {
                return Math.Ceiling(remaining).ToString("0", CultureInfo.InvariantCulture) + "秒";
            }
            // 向上取整，短于一秒的投掷间隔也能辨认；浮点尾差不能令边界重复显示上一位。
            double tenths = Math.Max(1, Math.Ceiling(remaining * 10 - 1e-8));
            return (tenths / 10).ToString("0.0", CultureInfo.InvariantCulture) + "秒";
        }

        internal static double NextBoundary(double endsAt, double now)
        {
            double remaining = endsAt - now;
            if (remaining <= 0)
            {
                return double.PositiveInfinity;
            }

            double step = remaining > 10 ? 1 : .1;
            double steps = Math.Max(1, Math.Ceiling(remaining / step - 1e-8));
            double next = endsAt - (steps - 1) * step;
            if (next <= now + 1e-9)
            {
                next = Math.Min(endsAt, now + step);
            }
            // 最终就绪由 PlayerSkillRuntime 原有通知负责，不再预约一份就绪任务。
            return next >= endsAt - 1e-9 ? double.PositiveInfinity : next;
        }
    }
}
