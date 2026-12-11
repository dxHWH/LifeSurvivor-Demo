namespace GamePlayArchitecture.Combat.Editor
{
    // 只扩展资产类型选择，复用通用导入器的稳定 ID、来源保护与失败回滚。
    public sealed partial class CombatCsvImporter
    {
        static partial void CreateProjectAsset(Definition definition, ref CombatDefinitionAsset asset)
        {
            if (definition is DropTableDefinition)
            {
                asset = CreateInstance<CombatDropTableAsset>();
            }
            else if (definition is SupplyDefinition)
            {
                asset = CreateInstance<CombatSupplyAsset>();
            }
            else if (definition is PlayerSkillDefinition)
            {
                asset = CreateInstance<CombatPlayerSkillAsset>();
            }
            else if (definition is AmmunitionDefinition)
            {
                asset = CreateInstance<CombatAmmunitionAsset>();
            }
            else if (definition is WaveDefinition)
            {
                asset = CreateInstance<CombatWaveAsset>();
            }
            else if (definition is WaveStageDefinition)
            {
                asset = CreateInstance<CombatWaveStageAsset>();
            }
            else if (definition is BossDashDefinition)
            {
                asset = CreateInstance<CombatBossDashAsset>();
            }
            else if (definition is RunLevelDefinition)
            {
                asset = CreateInstance<CombatRunLevelAsset>();
            }
            else if (definition is PermanentOfferDefinition)
            {
                asset = CreateInstance<CombatPermanentOfferAsset>();
            }
        }
    }
}
