using System;
using GamePlayArchitecture.Combat;

namespace LifeSurvivor
{
    /// <summary>拾取只提交补充请求；库存仍由本局技能状态持有，不在物品或掉落器中复制数量。</summary>
    public interface ISupplyInventory
    {
        bool CanReceive(SupplyReward reward, CombatTarget player);
        bool TryReceive(SupplyReward reward, int amount, CombatTarget player);
    }

    /// <summary>
    /// 一次地面补给租用的领取票据。只保存配置快照和单次执行锁，不复制玩家生命/属性或 Buff 时钟。
    /// APickupActor 每次出生创建新实例；重入、重复回调、旧会话和已退休票据不能再次提交效果。
    /// </summary>
    public sealed class SupplyPickup
    {
        private readonly SupplyDefinition _definition;
        private readonly EffectExecution _execution = new EffectExecution();
        private bool _closed;

        public Guid SessionId
        {
            get;
        }

        public string SupplyId => _definition.Id;

        public bool IsConsumable => _definition.Reward != SupplyReward.Buff;

        public SupplyPickup(SupplyDefinition definition, Guid sessionId)
        {
            if (sessionId == Guid.Empty)
            {
                throw new ArgumentException("Supply requires a run.", nameof(sessionId));
            }

            _definition = (SupplyDefinition)(definition ?? throw new ArgumentNullException(nameof(definition))).Copy();
            SessionId = sessionId;
        }

        public bool CanCollect(CombatTarget player, ISupplyInventory inventory = null) => !_closed && player.IsAlive &&
            player.Identity.Session == SessionId && player.Entity.World.CanFight &&
            (!_definition.RequiresMissingHealth || player.Entity.Health < player.Entity.MaximumHealth) &&
            (!IsConsumable || inventory?.CanReceive(_definition.Reward, player) == true);

        /// <summary>资格检查不消费物品；一旦进入提交先锁定，生命通知中的重入不能再治疗或延长效果。</summary>
        public BuffResult TryCollect(CombatTarget player)
        {
            if (IsConsumable || !CanCollect(player))
            {
                return null;
            }

            _closed = true;
            return player.Entity.Buffs.Apply(_definition.Buff, player.Entity.Capture(), _execution, "supply:" + SupplyId);
        }

        public bool TryCollectConsumable(CombatTarget player, ISupplyInventory inventory)
        {
            if (!IsConsumable || !CanCollect(player, inventory))
            {
                return false;
            }

            _closed = true;
            return inventory.TryReceive(_definition.Reward, _definition.Amount, player);
        }

        /// <summary>退休立即关闭旧票据；下一次池借出会建立另一份票据。</summary>
        public void Retire() => _closed = true;
    }
}
