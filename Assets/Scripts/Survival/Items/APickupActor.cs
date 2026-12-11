using System;
using GamePlayArchitecture;
using UnityEngine;

namespace LifeSurvivor
{
    public enum PickupKind
    {
        Experience,
        Gold,
        Supply
    }

    /// <summary>
    /// 一次可领取的池化掉落；只有图形，没有刚体、碰撞伤害或独立 Update。
    /// ADropSpawner 按最终拾取半径统一检查距离，领取先锁定再入账，归还使用 ActorPool 的安全边界。
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(SpriteRenderer))]
    public sealed class APickupActor : AActor
    {
        private ADropSpawner _owner;
        private SpriteRenderer _renderer;
        private bool _claimed;

        public Guid SessionId
        {
            get;
            private set;
        }

        public PickupKind Kind
        {
            get;
            private set;
        }

        public int Amount
        {
            get;
            private set;
        }

        public SupplyPickup Supply
        {
            get;
            private set;
        }

        /// <summary>池的激活前配置委托调用；每次出生覆盖位置、归属和数量。</summary>
        internal void Initialize(ADropSpawner owner, Guid sessionId, PickupKind kind, int amount, Vector3 position)
        {
            if (owner == null || amount <= 0)
            {
                throw new ArgumentException("Pickup needs an owner and positive amount.");
            }

            _owner = owner;
            SessionId = sessionId;
            Kind = kind;
            Amount = amount;
            transform.position = position;
            owner.Register(this);
        }

        /// <summary>额外补给每份持独立票据；图标和 Prefab 固定绑定，效果从当前局 Catalog 读取。</summary>
        internal void InitializeSupply(ADropSpawner owner, SupplyPickup supply, Vector3 position)
        {
            Supply = supply ?? throw new ArgumentNullException(nameof(supply));
            Initialize(owner, supply.SessionId, PickupKind.Supply, 1, position);
        }

        /// <summary>只能由所属管理器领取；先设置标记，之后的计数通知即使重入也不能再次领取。</summary>
        internal bool TryClaim(ADropSpawner owner)
        {
            if (_owner != owner || _claimed || IsRetiring || !isActiveAndEnabled || Amount <= 0)
            {
                return false;
            }

            _claimed = true;
            return true;
        }

        protected override void OnPoolAcquire()
        {
            base.OnPoolAcquire();
            EnabledTickPhases = TickPhases.None;
            _owner = null;
            _claimed = false;
            SessionId = Guid.Empty;
            Amount = 0;
            Kind = default;
            Supply = null;
            if (_renderer == null)
            {
                _renderer = GetComponent<SpriteRenderer>();
            }

            _renderer.enabled = true;
        }

        protected override void OnRetire()
        {
            _claimed = true;
            Supply?.Retire();
            // 回收等待期间立即隐藏并退出活跃集合，不再参与本帧后续拾取。
            if (_renderer != null)
            {
                _renderer.enabled = false;
            }

            if (_owner != null)
            {
                _owner.Unregister(this);
            }

            _owner = null;
            base.OnRetire();
        }

        protected override void OnPoolRelease()
        {
            _owner = null;
            SessionId = Guid.Empty;
            Amount = 0;
            Kind = default;
            Supply = null;
            base.OnPoolRelease();
        }
    }
}
