using System;
using System.Linq;

namespace GamePlayArchitecture.Combat
{
    /// <summary>购买内容引用已有成长；价格独立分表，收益及上限仍由 Growth/Buff 定义。</summary>
    [Serializable]
    public sealed class PermanentOfferDefinition : Definition
    {
        public string Growth;
        public string Title;
        public PermanentPrice[] Prices = Array.Empty<PermanentPrice>();

        public override Definition Copy()
        {
            var copy = (PermanentOfferDefinition)MemberwiseClone();
            copy.Prices = Prices.Select(x => new PermanentPrice
            {
                Level = x.Level,
                Gold = x.Gold
            }).ToArray();
            return copy;
        }
    }

    [Serializable]
    public sealed class PermanentPrice
    {
        public int Level;
        public int Gold;
    }
}
