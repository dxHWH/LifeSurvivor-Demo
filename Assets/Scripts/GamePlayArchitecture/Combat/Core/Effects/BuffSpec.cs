using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace GamePlayArchitecture.Combat
{
    /// <summary>
    /// 一次效果施加的数据，类似 GAS 的效果 Spec/Context。定义仍来自只读 Catalog；
    /// 攻击快照、逻辑执行票据、技能来源和武器实例随请求传递，瞬时效果也使用它。
    /// 它不保存到期或下一跳；这些状态只属于目标的持续 BuffInstance。
    /// </summary>
    public sealed class BuffSpec
    {
        public string Buff
        {
            get;
        }

        public AttackSnapshot Attack
        {
            get;
        }

        public EffectExecution Execution
        {
            get;
        }

        public string Entry
        {
            get;
        }

        public string Skill
        {
            get;
        }

        public long Weapon
        {
            get;
        }

        public IReadOnlyDictionary<string, double> Parameters
        {
            get;
        }

        public BuffSpec(string buff, AttackSnapshot attack, EffectExecution execution, string entry, string skill = null, long weapon = 0, IReadOnlyDictionary<string, double> parameters = null)
        {
            Buff = buff;
            Attack = attack;
            Execution = execution ?? throw new ArgumentNullException(nameof(execution));
            Entry = entry;
            Skill = skill;
            Weapon = weapon;
            // 参数字典复制一次，调用方之后改动不能篡改已经准备好的效果请求。
            var copy = new Dictionary<string, double>(StringComparer.Ordinal);
            if (parameters != null)
            {
                foreach (var pair in parameters)
                {
                    Numbers.RequireFinite(pair.Value, pair.Key);
                    copy.Add(pair.Key, pair.Value);
                }
            }

            Parameters = new ReadOnlyDictionary<string, double>(copy);
        }
    }
}
