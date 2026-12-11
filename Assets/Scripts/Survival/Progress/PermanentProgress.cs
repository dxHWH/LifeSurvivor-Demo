using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace LifeSurvivor
{
    /// <summary>唯一永久状态的不可变快照；事务生成候选快照，落盘成功后才替换当前引用。</summary>
    public sealed class PermanentProgress
    {
        public Guid ProfileId
        {
            get;
        }

        public long Revision
        {
            get;
        }

        public long Gold
        {
            get;
        }

        public IReadOnlyDictionary<string, int> Levels
        {
            get;
        }

        internal IReadOnlyCollection<Guid> SettledSessions => _settled;

        private readonly HashSet<Guid> _settled;

        internal PermanentProgress(Guid profileId, long revision, long gold,
            IDictionary<string, int> levels, IEnumerable<Guid> settled)
        {
            ProfileId = profileId;
            Revision = revision;
            Gold = gold;
            Levels = new ReadOnlyDictionary<string, int>(new Dictionary<string, int>(levels, StringComparer.Ordinal));
            _settled = new HashSet<Guid>(settled);
        }

        internal static PermanentProgress Empty() => new PermanentProgress(Guid.NewGuid(), 0, 0,
            new Dictionary<string, int>(), Array.Empty<Guid>());

        public int Level(string growth) => Levels.TryGetValue(growth, out int level) ? level : 0;

        public bool HasSettled(Guid session) => _settled.Contains(session);

        internal PermanentProgress WithSettlement(Guid session, long gold)
        {
            var receipts = new HashSet<Guid>(_settled)
            {
                session
            };
            return new PermanentProgress(ProfileId, checked(Revision + 1), checked(Gold + gold), CopyLevels(), receipts);
        }

        internal PermanentProgress WithPurchase(string growth, long cost)
        {
            var levels = CopyLevels();
            levels[growth] = checked(Level(growth) + 1);
            return new PermanentProgress(ProfileId, checked(Revision + 1), checked(Gold - cost), levels, _settled);
        }

        private Dictionary<string, int> CopyLevels()
        {
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var pair in Levels)
            {
                result.Add(pair.Key, pair.Value);
            }

            return result;
        }
    }
}
