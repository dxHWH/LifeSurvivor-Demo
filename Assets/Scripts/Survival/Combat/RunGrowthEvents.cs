using GamePlayArchitecture;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>升级提交后的只读显示通知；武器已在原提交入口更新，来源、出生实例和修订号隔离旧队列。</summary>
    public sealed class RunGrowthCommitted : AbstractEventArgs
    {
        public SurvivalGrowthBridge Source
        {
            get;
        }

        public Combatant Run
        {
            get;
        }

        public long Revision
        {
            get;
        }

        public RunGrowthCommitted(SurvivalGrowthBridge source, Combatant run, long revision)
        {
            Source = source;
            Run = run;
            Revision = revision;
            Priority = Priority.Logic;
        }
    }
}
