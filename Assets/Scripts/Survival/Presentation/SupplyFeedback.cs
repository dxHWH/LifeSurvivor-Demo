using System;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 场景中玩家脚下的补给/迟缓反馈。ADropSpawner 在每局开始绑定、停止时解绑；
    /// 迟缓只响应权威 Buff 变化，治疗闪光用同一本局 TimerScope 关闭，不轮询效果，不写伤害。
    /// </summary>
    public sealed class SupplyFeedback : MonoBehaviour
    {
        [SerializeField]
        private SpriteRenderer healingFlash;
        [SerializeField]
        private SpriteRenderer slowSlime;
        [SerializeField]
        private CombatBuffAsset slowBuff;
        [SerializeField, Min(0.01f)]
        private float healingFlashSeconds = 0.25f;
        private Combatant _player;
        private TimerHandle _healingTimer = TimerHandle.Invalid;

        public void Bind(Combatant player)
        {
            Unbind();
            _player = player ?? throw new ArgumentNullException(nameof(player));
            _player.Buffs.Changed += OnBuffChanged;
            RefreshSlow();
        }

        private void OnBuffChanged(BuffChange change) => RefreshSlow();

        private void RefreshSlow()
        {
            if (slowSlime != null)
            {
                slowSlime.enabled = isActiveAndEnabled && _player != null &&
                                _player.IsAlive && slowBuff != null &&
                                Array.Exists(_player.Buffs.GetActiveEffects(), x => x.Definition.Id == slowBuff.Data.Id);
            }
        }

        public void ShowHealing()
        {
            if (!isActiveAndEnabled || _player == null || !_player.IsAlive || !_player.World.CanFight || healingFlash == null)
            {
                return;
            }

            var birth = _player;
            birth.World.Timers.StopTimer(_healingTimer);
            healingFlash.enabled = true;
            _healingTimer = birth.World.Timers.ScheduleAt(birth.World.Time + healingFlashSeconds, () =>
{
    // 回调只接受绑定时的 Combatant；新局即使复用 Player 物体，也不是同一次出生。
    if (!ReferenceEquals(_player, birth))
    {
        return;
    }

    _healingTimer = TimerHandle.Invalid;
    if (healingFlash != null)
    {
        healingFlash.enabled = false;
    }
}, false);
        }

        public void Unbind()
        {
            if (_player != null)
            {
                _player.Buffs.Changed -= OnBuffChanged;
                _player.World.Timers.StopTimer(_healingTimer);
            }
            _healingTimer = TimerHandle.Invalid;
            _player = null;
            if (healingFlash != null)
            {
                healingFlash.enabled = false;
            }

            if (slowSlime != null)
            {
                slowSlime.enabled = false;
            }
        }

        private void OnDisable() => Unbind();

        private void OnDestroy() => Unbind();
    }
}
