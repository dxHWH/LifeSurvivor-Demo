using System;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>
    /// 一次玩家出生的技能状态与唯一手雷数量。输入和场景位置由适配器提供；
    /// 准入、取消、冷却、无敌分别复用 AbilitySystem、TimerScope 和 BuffContainer。
    /// </summary>
    public sealed class PlayerSkillRuntime : IDisposable, ISupplyInventory
    {
        public Combatant Owner
        {
            get;
        }

        public PlayerSkillDefinition Settings
        {
            get;
        }

        public AbilityHandle DodgeAbility
        {
            get;
        }

        public AbilityHandle GrenadeAbility
        {
            get;
        }

        public int Grenades
        {
            get;
            private set;
        }

        public int GrenadeCapacity => Settings.GrenadeCapacity;

        public bool IsDodging => !_disposed && _dodgeRun != null && _dodgeRun.IsActive;

        public double DodgeDuration => Owner.Abilities.Find(DodgeAbility)?.Definition.RecoverySeconds ?? 0;

        public double DodgeCooldownEndsAt => Owner.Abilities.Find(DodgeAbility)?.CooldownEndsAt ?? 0;

        public double GrenadeCooldownEndsAt => Owner.Abilities.Find(GrenadeAbility)?.CooldownEndsAt ?? 0;

        public event Action Changed;

        private AbilityExecution _dodgeRun;
        private long _invulnerability;
        private TimerHandle _dodgeReady = TimerHandle.Invalid;
        private TimerHandle _grenadeReady = TimerHandle.Invalid;
        private bool _disposed;

        public PlayerSkillRuntime(Combatant owner, PlayerSkillDefinition settings)
        {
            Owner = owner ?? throw new ArgumentNullException(nameof(owner));
            Settings = (PlayerSkillDefinition)settings.Copy();
            Grenades = Settings.GrenadeInitial;
            DodgeAbility = owner.Abilities.Grant(Settings.DodgeSkill);
            try
            {
                GrenadeAbility = owner.Abilities.Grant(Settings.GrenadeSkill);
            }
            catch
            {
                owner.Abilities.Revoke(DodgeAbility);
                throw;
            }
            owner.Abilities.Ended += OnAbilityEnded;
        }

        public bool TryDodge()
        {
            if (_disposed)
            {
                return false;
            }

            var result = Owner.Abilities.TryActivate(DodgeAbility, new AbilityRequest(Owner.Target, run =>
            {
                var effect = Owner.Buffs.Apply(Settings.DodgeInvulnerabilityBuff, run.Attack, run.Effects,
        "player.dodge.invulnerability", run.Definition.Id);
                if (!effect.Applied || !Owner.IsAlive)
                {
                    return false;
                }

                _invulnerability = effect.Handle;
                _dodgeRun = run;
                return true;
            }));
            if (!result.Accepted || !result.Execution.Committed || _disposed)
            {
                return false;
            }

            ScheduleReady(DodgeAbility, ref _dodgeReady);
            Changed?.Invoke();
            return true;
        }

        /// <summary>投递整颗成功才提交消耗；先预留数量防止投递重入，失败或异常恢复预留。</summary>
        public bool TryThrow(Func<AbilityExecution, bool> deliver)
        {
            if (deliver == null)
            {
                throw new ArgumentNullException(nameof(deliver));
            }

            if (_disposed || Grenades <= 0)
            {
                return false;
            }

            var result = Owner.Abilities.TryActivate(GrenadeAbility, new AbilityRequest(Owner.Target, run =>
            {
                if (Grenades <= 0)
                {
                    return false;
                }

                --Grenades;
                bool delivered = false;
                try
                {
                    delivered = deliver(run);
                    return delivered;
                }
                finally
                {
                    if (!delivered)
                    {
                        ++Grenades;
                    }
                }
            }));
            if (!result.Accepted || !result.Execution.Committed || _disposed)
            {
                return false;
            }

            ScheduleReady(GrenadeAbility, ref _grenadeReady);
            Changed?.Invoke();
            return true;
        }

        public bool CanReceive(SupplyReward reward, CombatTarget player) => !_disposed && reward == SupplyReward.FragGrenade &&
            Owner.IsAlive && Owner.World.CanFight && player.IsAlive && player.Identity.Equals(Owner.Identity) && Grenades < GrenadeCapacity;

        public bool TryReceive(SupplyReward reward, int amount, CombatTarget player)
        {
            if (amount <= 0 || !CanReceive(reward, player))
            {
                return false;
            }

            Grenades += (int)Math.Min((long)amount, GrenadeCapacity - Grenades);
            Changed?.Invoke();
            return true;
        }

        private void ScheduleReady(AbilityHandle handle, ref TimerHandle timer)
        {
            Owner.World.Timers.StopTimer(timer);
            var spec = Owner.Abilities.Find(handle);
            if (spec == null || spec.CooldownEndsAt <= Owner.World.Time)
            {
                timer = TimerHandle.Invalid;
                return;
            }
            // 只通知就绪，不持有第二份冷却值；原能力冷却回调先登记，同刻先提交能力状态。
            timer = Owner.World.Timers.ScheduleAt(spec.CooldownEndsAt, () =>
{
    if (!_disposed && Owner.IsAlive)
    {
        Changed?.Invoke();
    }
}, usesBudget: false, group: long.MaxValue);
        }

        private void OnAbilityEnded(AbilityExecution run)
        {
            if (!run.Handle.Equals(DodgeAbility))
            {
                return;
            }

            _dodgeRun = null;
            long handle = _invulnerability;
            _invulnerability = 0;
            if (handle != 0)
            {
                Owner.Buffs.Remove(handle);
            }

            if (!_disposed)
            {
                Changed?.Invoke();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Owner.Abilities.Ended -= OnAbilityEnded;
            Owner.Abilities.Revoke(DodgeAbility);
            Owner.Abilities.Revoke(GrenadeAbility);
            Owner.World.Timers.StopTimer(_dodgeReady);
            Owner.World.Timers.StopTimer(_grenadeReady);
            if (_invulnerability != 0)
            {
                Owner.Buffs.Remove(_invulnerability);
            }

            _invulnerability = 0;
            _dodgeRun = null;
            Changed = null;
        }
    }
}
