using System;
using System.Collections.Generic;
using System.Linq;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace LifeSurvivor
{
    /// <summary>
    /// GameMode 拥有的死亡掉落与拾取入口：订阅死亡快照、读取本局 Catalog，维护经验、金币及补给的 ActorPool。
    /// World.Tick 统一按玩家最终 PickupRadius 检查 XY 距离；暂停、玩家死亡或结束后不生成、不拾取。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ADropSpawner : AActor
    {
        [Serializable]
        public sealed class SupplyBinding
        {
            public CombatSupplyAsset Supply;
            public APickupActor Prefab;
        }

        [SerializeField]
        private APickupActor experiencePrefab;
        [SerializeField]
        private APickupActor goldPrefab;
        [SerializeField]
        private SupplyBinding[] supplyPickups = Array.Empty<SupplyBinding>();
        [SerializeField]
        private SupplyFeedback supplyFeedback;
        // 只影响预热，不限制地面奖励数量；不能因池达到敌人上限而丢弃必掉经验。
        [SerializeField, Min(0)]
        private int initialPoolCapacity = 8;
        private ActorPool<APickupActor> _experiencePool;
        private ActorPool<APickupActor> _goldPool;
        private readonly Dictionary<string, ActorPool<APickupActor>> _supplyPools = new Dictionary<string, ActorPool<APickupActor>>(StringComparer.Ordinal);
        private Transform _poolRoot;
        private Transform _factoryRoot;
        private readonly HashSet<APickupActor> _active = new HashSet<APickupActor>();
        private readonly List<APickupActor> _step = new List<APickupActor>();
        private AEnemySpawner _enemies;
        private ACombatSessionBehaviour _session;
        private CombatantBehaviour _player;
        private RunProgress _progress;
        private ISupplyInventory _inventory;
        // 独立随机流采用现有规则种子，不消耗伤害/暴击的随机数。
        private ICombatRandom _random;
        // 补给使用单独随机流，增加补给条目不会改变已有金币/暴击随机序列。
        private ICombatRandom _supplyRandom;
        // 新增消耗品不消费急救包/兴奋剂的随机流，保留已有补给序列。
        private ICombatRandom _consumableRandom;
        private bool _running;

        public int ActivePickups => _active.Count;

        private bool CanCollect => _running && isActiveAndEnabled && IsTickEnabled && !IsRetiring &&
            _session != null && _session.CanFight && _player != null && _player.Target.IsAlive &&
            _progress != null && _progress.IsRunning && _player.Target.Identity.Session == _progress.SessionId;

        /// <summary>玩家生命与本局计数建立后、刷怪开始前调用；开局失败交由 GameMode 统一停止。</summary>
        public void StartRun(AEnemySpawner enemies, ACombatSessionBehaviour session, CombatantBehaviour player, RunProgress progress,
            ISupplyInventory inventory = null)
        {
            StopRun();
            if (experiencePrefab == null || goldPrefab == null || enemies == null || session == null ||
                session.Runtime == null || player == null || !player.Target.IsAlive || progress == null ||
                !progress.IsRunning || player.Target.Identity.Session != progress.SessionId)
            {
                throw new InvalidOperationException("ADropSpawner needs pickup prefabs, enemies, a living player and the current run.");
            }

            _enemies = enemies;
            _session = session;
            _player = player;
            _progress = progress;
            _inventory = inventory;
            _random = new CombatRandom(session.Runtime.Catalog.Rules.RandomSeed);
            _supplyRandom = new CombatRandom(unchecked(session.Runtime.Catalog.Rules.RandomSeed ^ 0x51A7C32));
            _consumableRandom = new CombatRandom(unchecked(session.Runtime.Catalog.Rules.RandomSeed ^ 0x62B8D43));
            ValidateSupplies(session.Runtime.Catalog);
            if (_experiencePool == null)
            {
                CreatePools();
            }

            if (supplyFeedback != null)
            {
                supplyFeedback.Bind(player.Runtime);
            }

            EnabledTickPhases = TickPhases.Update;
            _running = true;
            _enemies.EnemyDied += OnEnemyDied;
        }

        private void OnEnemyDied(EnemyDeath death)
        {
            if (!CanCollect || !_progress.TryRecordKill(death.Result, death.Kind))
            {
                return;
            }
            // 计数通知可同步结束对局；结束后的旧通知不能继续产生地面物品。
            if (!CanCollect || string.IsNullOrEmpty(death.DropTableId))
            {
                return;
            }

            var table = _session.Runtime.Catalog.Get<DropTableDefinition>(death.DropTableId);
            Spawn(_experiencePool, PickupKind.Experience, table.Experience, death.Position);
            if (CanCollect && table.Gold > 0 && _random.NextUnit() < table.GoldChance)
            {
                Spawn(_goldPool, PickupKind.Gold, table.Gold, death.Position);
            }

            foreach (var reward in table.Supplies)
            {
                if (!CanCollect)
                {
                    break;
                }

                var definition = _session.Runtime.Catalog.Get<SupplyDefinition>(reward.Supply);
                var random = definition.Reward == SupplyReward.Buff ? _supplyRandom : _consumableRandom;
                if (reward.Chance <= 0 || (reward.Chance < 1 && random.NextUnit() >= reward.Chance))
                {
                    continue;
                }

                for (int i = 0; i < reward.Count && CanCollect; i++)
                {
                    var claim = new SupplyPickup(definition, _progress.SessionId);
                    // 与中心的金币/经验稍微错开，图标大小与偏移只属于表现。
                    Vector3 position = death.Position + new Vector3(0.32f, 0.12f, 0);
                    _supplyPools[reward.Supply].Acquire(item => item.InitializeSupply(this, claim, position));
                }
            }
        }

        private void Spawn(ActorPool<APickupActor> pool, PickupKind kind, int amount, Vector3 position)
        {
            if (amount <= 0 || !CanCollect)
            {
                return;
            }

            pool.Acquire(item => item.Initialize(this, _progress.SessionId, kind, amount, position));
        }

        /// <summary>固定位置掉落没有触发器；单个集合遍历避免每个物品挂 Update 或碰撞回调。</summary>
        public override void Tick(float deltaTime)
        {
            base.Tick(deltaTime);
            if (!CanCollect || deltaTime <= 0)
            {
                return;
            }

            _step.Clear();
            _step.AddRange(_active);
            var progress = _progress;
            // 效果/入账通知可以同步结束本局，StopRun 会清空 _step。
            // 使用索引和本次进度身份，避免枚举器失效，也不能继续替同步启动的新局领取。
            for (int i = 0; i < _step.Count; i++)
            {
                if (!CanCollect || !ReferenceEquals(_progress, progress))
                {
                    break;
                }

                TryCollect(_step[i]);
            }
        }

        private void TryCollect(APickupActor item)
        {
            if (!CanCollect || item == null || !_active.Contains(item) || item.SessionId != _progress.SessionId)
            {
                return;
            }
            // 每次读取最终值，使已有永久拾取成长或之后的 Buff 修改无需再改 Collider 半径。
            double radius = _player.Runtime.Stats.Get(StatRole.PickupRadius);
            Vector2 offset = item.transform.position - _player.transform.position;
            if (offset.sqrMagnitude > radius * radius)
            {
                return;
            }
            // 满血急救包、暂停和旧会话均在锁定领取之前拒绝，物品留在地面。
            if (item.Kind == PickupKind.Supply && (item.Supply == null || !item.Supply.CanCollect(_player.Target, _inventory)))
            {
                return;
            }

            if (!item.TryClaim(this))
            {
                return;
            }

            try
            {
                if (item.Kind == PickupKind.Supply)
                {
                    if (item.Supply.IsConsumable)
                    {
                        item.Supply.TryCollectConsumable(_player.Target, _inventory);
                        return;
                    }
                    var result = item.Supply.TryCollect(_player.Target);
                    if (result != null && result.Healing > 0 && CanCollect && supplyFeedback != null)
                    {
                        // 表现异常不能回滚已经提交的治疗，也不能阻断归还。
                        try
                        {
                            supplyFeedback.ShowHealing();
                        }
                        catch (Exception error)
                        {
                            Debug.LogException(error, supplyFeedback);
                        }
                    }
                }
                else
                {
                    _progress.TryAddPickup(item.SessionId, item.Kind, item.Amount);
                }
            }
            finally
            {
                if (item != null && !item.IsRetiring)
                {
                    item.Despawn();
                }
            }
        }

        internal void Register(APickupActor item) => _active.Add(item);

        internal void Unregister(APickupActor item) => _active.Remove(item);

        /// <summary>先关闭入口并解绑死亡通知，再清地面；未拾取物不入账，已获得结果由 GameMode 保留。</summary>
        public void StopRun()
        {
            _running = false;
            if (supplyFeedback != null)
            {
                supplyFeedback.Unbind();
            }

            if (_enemies != null)
            {
                _enemies.EnemyDied -= OnEnemyDied;
            }

            foreach (var item in _active.ToArray())
            {
                if (item != null && !item.IsRetiring)
                {
                    item.Despawn();
                }
            }

            _active.Clear();
            _step.Clear();
            _enemies = null;
            _session = null;
            _player = null;
            _progress = null;
            _random = _supplyRandom = null;
            _inventory = null;
            _consumableRandom = null;
        }

        private void ValidateSupplies(CombatCatalog catalog)
        {
            if (supplyPickups == null || supplyPickups.Any(x => x == null || x.Supply == null || x.Prefab == null) ||
                supplyPickups.Select(x => x.Supply.Data.Id).Distinct().Count() != supplyPickups.Length)
            {
                throw new InvalidOperationException("Assign unique supply definitions and pickup prefabs.");
            }

            foreach (var reward in catalog.All<DropTableDefinition>().SelectMany(x => x.Supplies))
            {
                if (!supplyPickups.Any(x => x.Supply.Data.Id == reward.Supply))
                {
                    throw new InvalidOperationException("Missing supply pickup prefab: " + reward.Supply);
                }
            }
        }

        private void CreatePools()
        {
            _poolRoot = new GameObject("Run Pickups").transform;
            SceneManager.MoveGameObjectToScene(_poolRoot.gameObject, gameObject.scene);
            _factoryRoot = new GameObject("Inactive Factory").transform;
            _factoryRoot.SetParent(_poolRoot, false);
            _factoryRoot.gameObject.SetActive(false);
            int initial = Mathf.Max(0, initialPoolCapacity);
            _experiencePool = new ActorPool<APickupActor>(initial, () => CreatePickup(experiencePrefab));
            _goldPool = new ActorPool<APickupActor>(initial, () => CreatePickup(goldPrefab));
            foreach (var binding in supplyPickups)
            {
                _supplyPools.Add(binding.Supply.Data.Id, new ActorPool<APickupActor>(initial, () => CreatePickup(binding.Prefab)));
            }
        }

        private APickupActor CreatePickup(APickupActor prefab)
        {
            var item = Instantiate(prefab, _factoryRoot, false);
            item.gameObject.SetActive(false);
            item.transform.SetParent(_poolRoot, false);
            return item;
        }

        protected override void OnRetire()
        {
            StopRun();
            base.OnRetire();
        }

        protected override void OnDisable()
        {
            StopRun();
            base.OnDisable();
        }

        protected override void OnDestroy()
        {
            StopRun();
            _experiencePool?.Dispose();
            _goldPool?.Dispose();
            foreach (var pool in _supplyPools.Values)
            {
                pool.Dispose();
            }

            _supplyPools.Clear();
            if (_poolRoot != null)
            {
                Destroy(_poolRoot.gameObject);
            }

            base.OnDestroy();
        }
    }
}
