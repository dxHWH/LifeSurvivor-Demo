using System;

namespace GamePlayArchitecture.Combat
{
    public enum SupplyReward
    {
        Buff,
        FragGrenade
    }

    /// <summary>地面补给的稳定定义；状态效果引用统一 Buff，消耗品数量交给本局唯一库存。</summary>
    [Serializable]
    public sealed class SupplyDefinition : Definition
    {
        public string Title;
        public string Buff;
        public SupplyReward Reward;
        public int Amount;
        // 急救包在满血时保留在地面；资格检查在领取锁定之前完成。
        public bool RequiresMissingHealth;

        public override Definition Copy() => (SupplyDefinition)MemberwiseClone();
    }

    /// <summary>死亡掉落表的额外补给行；不替换原经验/金币，独立判断概率后落地 Count 份。</summary>
    [Serializable]
    public sealed class SupplyDrop
    {
        public string Supply;
        public int Count;
        public double Chance;

        public SupplyDrop Copy() => (SupplyDrop)MemberwiseClone();
    }
}
