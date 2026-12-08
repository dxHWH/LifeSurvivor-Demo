using System.Collections.Generic;
namespace GamePlayArchitecture.Combat
{
    // 原有生存表仍参与同一次预检和资产事务；不迁入模板默认表组。
    public static partial class CombatCsv
    {
        static partial void AddProjectTables(List<Table> tables)
        {
            tables.Add(new Table("drops.csv", typeof(DropTableDefinition)));
            tables.Add(new Table("waves.csv", typeof(WaveDefinition)));
            tables.Add(new Table("wave_stages.csv", typeof(WaveStageDefinition)));
            tables.Add(new Table("boss_dashes.csv", typeof(BossDashDefinition)));
            tables.Add(new Table("run_levels.csv", typeof(RunLevelDefinition)));
        }
    }
}
