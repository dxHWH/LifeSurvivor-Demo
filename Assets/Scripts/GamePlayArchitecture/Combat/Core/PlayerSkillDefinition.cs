using System;
using System.Collections.Generic;

namespace GamePlayArchitecture.Combat
{
    /// <summary>玩家操作技能的正式配置。能力阶段、冷却、效果仍分别引用原 Skill/Buff 定义。</summary>
    [Serializable]
    public sealed class PlayerSkillDefinition : Definition
    {
        public string DodgeSkill;
        public string DodgeInvulnerabilityBuff;
        public string GrenadeSkill;
        // 距离为世界单位；闪避时长唯一取自 DodgeSkill.RecoverySeconds。
        public double DodgeDistance;
        public int GrenadeInitial;
        public int GrenadeCapacity;
        public int GrenadePoolCapacity;
        public double GrenadeRange;
        public double GrenadeFlightSeconds;
        public double GrenadeFuseSeconds;
        public double GrenadeBlastVisualSeconds;

        public override Definition Copy() => (PlayerSkillDefinition)MemberwiseClone();

        internal void Validate(Dictionary<string, Definition> definitions, List<string> errors)
        {
            void Need(bool ok, string field)
            {
                if (!ok)
                {
                    errors.Add(Id + "." + field + ": invalid player skill configuration");
                }
            }
            SkillDefinition Skill(string id) => id != null && definitions.TryGetValue(id, out var value) ? value as SkillDefinition : null;
            var dodge = Skill(DodgeSkill);
            var grenade = Skill(GrenadeSkill);
            Need(dodge != null && dodge.TargetPolicy == AbilityTargetPolicy.Self && dodge.WindupSeconds == 0 &&
                dodge.RecoverySeconds > 0 && dodge.CooldownSeconds >= dodge.RecoverySeconds &&
                string.IsNullOrEmpty(dodge.ReleaseEvent) && dodge.Entries.Length == 0, "DodgeSkill");
            Need(grenade != null && grenade.TargetPolicy == AbilityTargetPolicy.Self &&
                grenade.Delivery == DeliveryPolicy.InstantArea && grenade.WindupSeconds == 0 &&
                grenade.RecoverySeconds == 0 && string.IsNullOrEmpty(grenade.ReleaseEvent), "GrenadeSkill");
            var buff = DodgeInvulnerabilityBuff != null && definitions.TryGetValue(DodgeInvulnerabilityBuff, out var effect) ? effect as BuffDefinition : null;
            // 同时校验两个定义，防止改表后位移与无敌期限不同。取消时还会按句柄提前撤销。
            Need(buff != null && buff.Invulnerable && buff.Lifetime == BuffLifetime.Timed && !buff.Periodic &&
                buff.Modifiers.Length == 0 && buff.Operations.Length == 0 && dodge != null &&
                Math.Abs(buff.Duration - dodge.RecoverySeconds) < 1e-9, "DodgeInvulnerabilityBuff");
            Need(DodgeDistance > 0, "DodgeDistance");
            Need(GrenadeInitial >= 0 && GrenadeInitial <= GrenadeCapacity && GrenadeCapacity > 0 && GrenadePoolCapacity > 0, "GrenadeCapacity");
            Need(GrenadeRange > 0 && GrenadeFlightSeconds > 0 && GrenadeFuseSeconds >= 0 && GrenadeBlastVisualSeconds > 0, "GrenadeDelivery");
        }
    }
}
