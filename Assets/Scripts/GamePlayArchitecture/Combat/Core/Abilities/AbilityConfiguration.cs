using System;
using System.Collections.Generic;
using System.Linq;

namespace GamePlayArchitecture.Combat
{
    public enum AbilityTargetPolicy
    {
        Hostile,
        Self,
        AnyLiving
    }
    [Serializable]
    public sealed class SkillGrantDefinition
    {
        public string Skill;

        public SkillGrantDefinition Copy() => (SkillGrantDefinition)MemberwiseClone();
    }

    public sealed partial class CombatCatalog
    {
        /// <summary>SO 和表共享同一份能力校验；标签不存在、阶段数值错误时整批拒绝，不留半个技能。</summary>
        private static void ValidateAbilitiesAndTags(Definition[] items, Dictionary<string, Definition> byId, List<string> errors)
        {
            bool IsTag(string tag) => tag != null && byId.TryGetValue(tag, out var value) && value is TagDefinition;
            void Check(string path, bool valid, string reason)
            {
                if (!valid)
                {
                    errors.Add(path + ": " + reason);
                }
            }
            void References(string path, TagReference[] tags)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < tags.Length; ++i)
                {
                    Check(path + "[" + i + "].Tag", IsTag(tags[i].Tag) && seen.Add(tags[i].Tag), "unknown or duplicate tag " + tags[i].Tag);
                }
            }
            foreach (var tag in items.OfType<TagDefinition>())
            {
                Check(tag.Id + ".Id", tag.Id.Split('.').All(x => x.Length > 0), "tag contains an empty segment");
                int separator = tag.Id.LastIndexOf('.');
                if (separator >= 0)
                {
                    Check(tag.Id + ".Id", IsTag(tag.Id.Substring(0, separator)), "parent tag must be registered");
                }
            }
            foreach (var character in items.OfType<CharacterDefinition>())
            {
                References(character.Id + ".Tags", character.Tags);
                var seen = new HashSet<string>();
                for (int i = 0; i < character.InitialSkills.Length; ++i)
                {
                    string id = character.InitialSkills[i].Skill;
                    Check(character.Id + ".InitialSkills[" + i + "].Skill", id != null && byId.TryGetValue(id, out var skill) && skill is SkillDefinition && seen.Add(id), "unknown or duplicate skill " + id);
                }
            }
            foreach (var buff in items.OfType<BuffDefinition>())
            {
                References(buff.Id + ".GrantedTags", buff.GrantedTags);
            }

            foreach (var skill in items.OfType<SkillDefinition>())
            {
                Check(skill.Id + ".WindupSeconds", skill.WindupSeconds >= 0, "must be nonnegative");
                Check(skill.Id + ".RecoverySeconds", skill.RecoverySeconds >= 0, "must be nonnegative");
                Check(skill.Id + ".CooldownSeconds", skill.CooldownSeconds >= 0, "must be nonnegative");
                Check(skill.Id + ".EventTimeoutSeconds", skill.EventTimeoutSeconds >= 0 && (!string.IsNullOrEmpty(skill.ReleaseEvent) || skill.EventTimeoutSeconds == 0), "timeout requires an event; zero means no timeout");
                if (!string.IsNullOrEmpty(skill.ReleaseEvent))
                {
                    Check(skill.Id + ".ReleaseEvent", IsTag(skill.ReleaseEvent), "unregistered event tag");
                }

                var seen = new HashSet<string>();
                for (int i = 0; i < skill.TagRules.Length; ++i)
                {
                    var rule = skill.TagRules[i];
                    Check(skill.Id + ".TagRules[" + i + "].Tag", IsTag(rule.Tag) && seen.Add(rule.Use + ":" + rule.Tag + ":" + rule.Match), "unknown or duplicate tag rule");
                    Check(skill.Id + ".TagRules[" + i + "].Match", rule.Use != SkillTagUse.Identity || rule.Match == TagMatchPolicy.Exact, "identity tags are exact labels");
                }
            }
            foreach (var weapon in items.OfType<WeaponDefinition>())
            {
                if (weapon.Skill != null && byId.TryGetValue(weapon.Skill, out var item) && item is SkillDefinition skill)
                {
                    Check(weapon.Id + ".Skill", skill.CooldownSeconds == 0, "weapon frequency owns cooldown; fixed skill cooldown must be zero");
                }
            }
        }
    }
}
