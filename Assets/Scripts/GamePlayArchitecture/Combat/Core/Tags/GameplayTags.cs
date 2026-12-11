using System;
using System.Collections.Generic;
using System.Linq;

namespace GamePlayArchitecture.Combat
{
    public enum TagMatchPolicy
    {
        Exact,
        IncludeDescendants
    }
    public enum SkillTagUse
    {
        Identity,
        SourceRequired,
        SourceBlocked,
        TargetRequired,
        TargetBlocked,
        CancelOnSource,
        BlockAbilities,
        CancelAbilities
    }

    /// <summary>注册的层级标签。Id 即稳定标签名；父级也显式建表，拼写错误在导入阶段被发现。</summary>
    [Serializable]
    public sealed class TagDefinition : Definition
    {
        public string Description;

        public override Definition Copy() => (TagDefinition)MemberwiseClone();
    }
    [Serializable]
    public sealed class TagReference
    {
        public string Tag;

        public TagReference Copy() => (TagReference)MemberwiseClone();
    }
    /// <summary>标签用途、名称及精确/包含子标签策略都进入 SO 与 CSV，不在技能代码中写状态字符串。</summary>
    [Serializable]
    public sealed class SkillTagRule
    {
        public SkillTagUse Use;
        public string Tag;
        public TagMatchPolicy Match;

        public SkillTagRule Copy() => (SkillTagRule)MemberwiseClone();
    }

    public sealed class GameplayTagRegistry
    {
        private readonly HashSet<string> _tags;

        public GameplayTagRegistry(IEnumerable<TagDefinition> definitions) => _tags = new HashSet<string>(definitions.Select(x => x.Id), StringComparer.Ordinal);

        public bool Contains(string tag) => tag != null && _tags.Contains(tag);

        public void Require(string tag)
        {
            if (!Contains(tag))
            {
                throw new ArgumentException("Unregistered gameplay tag: " + tag);
            }
        }

        public static bool Matches(string owned, string query, TagMatchPolicy policy)
            => owned == query || (policy == TagMatchPolicy.IncludeDescendants && owned.StartsWith(query + ".", StringComparison.Ordinal));
    }

    /// <summary>
    /// 角色的标签聚合。每份 Buff 使用自己的实例作为来源，原子替换该来源的整组标签；
    /// 两份眩晕各自计数，驱散其中一份不会清掉另一份。外部只能查询，游戏状态仍通过 Buff 写入。
    /// </summary>
    public sealed class GameplayTagContainer
    {
        private readonly GameplayTagRegistry _registry;
        private readonly Dictionary<object, string[]> _sources = new Dictionary<object, string[]>();
        private readonly Dictionary<string, int> _counts = new Dictionary<string, int>(StringComparer.Ordinal);

        public event Action Changed;

        public GameplayTagContainer(GameplayTagRegistry registry)
        {
            _registry = registry;
        }

        public IReadOnlyList<string> Owned => Array.AsReadOnly(_counts.Keys.OrderBy(x => x, StringComparer.Ordinal).ToArray());

        public int GetCount(string tag, TagMatchPolicy match = TagMatchPolicy.Exact)
        {
            _registry.Require(tag);
            return _counts.Where(x => GameplayTagRegistry.Matches(x.Key, tag, match)).Sum(x => x.Value);
        }

        public bool Has(string tag, TagMatchPolicy match = TagMatchPolicy.IncludeDescendants) => GetCount(tag, match) > 0;

        internal void Replace(object source, IEnumerable<TagReference> tags)
        {
            string[] values = tags.Select(x => x.Tag).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            foreach (string tag in values)
            {
                _registry.Require(tag);
            }

            if (_sources.TryGetValue(source, out var old) && old.SequenceEqual(values))
            {
                return;
            }

            if (values.Length == 0)
            {
                Remove(source);
                return;
            }
            _sources[source] = values;
            Rebuild();
        }

        internal void Remove(object source)
        {
            if (_sources.Remove(source))
            {
                Rebuild();
            }
        }

        internal void RemoveSources(IEnumerable<object> sources)
        {
            bool changed = false;
            foreach (var source in sources)
            {
                changed |= _sources.Remove(source);
            }

            if (changed)
            {
                Rebuild();
            }
        }

        internal void Clear()
        {
            if (_sources.Count == 0)
            {
                return;
            }

            _sources.Clear();
            Rebuild();
        }

        private void Rebuild()
        {
            _counts.Clear();
            foreach (var tags in _sources.Values)
            {
                foreach (string tag in tags)
                {
                    _counts[tag] = _counts.TryGetValue(tag, out int count) ? count + 1 : 1;
                }
            }
            // 先提交完整计数再通知。监听者可以取消技能或移除其他 Buff，不会看见替换的中间状态。
            Changed?.Invoke();
        }
    }
}
