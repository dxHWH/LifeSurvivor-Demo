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
    /// GameMode 拥有的死亡掉落与拾取入口：订阅刷怪器的死亡快照，读取本局 Catalog，并维护两个 ActorPool。
    /// World.Tick 统一按玩家最终 PickupRadius 检查 XY 距离；暂停、玩家死亡或结束后不生成、不拾取。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DropSpawner : AActor
    {
        [SerializeField] private PickupActor experiencePrefab;
        [SerializeField] private PickupActor goldPrefab;
        // 只影响预热，不限制地面奖励数量；不能因池达到敌人上限而丢弃必掉经验。
        [SerializeField, Min(0)] private int initialPoolCapacity = 8;
        private ActorPool<PickupActor> _experiencePool, _goldPool;
        private Transform _poolRoot, _factoryRoot;
        private readonly HashSet<PickupActor> _active = new HashSet<PickupActor>();
        private readonly List<PickupActor> _step = new List<PickupActor>();
        private EnemySpawner _enemies;
        private CombatSessionBehaviour _session;
        private CombatantBehaviour _player;
        private RunProgress _progress;
        // 独立随机流采用现有规则种子，不消耗伤害/暴击的随机数。
        private ICombatRandom _random;
        private bool _running;

        public int ActivePickups => _active.Count;
        private bool CanCollect => _running && isActiveAndEnabled && IsTickEnabled && !IsRetiring &&
            _session != null && _session.CanFight && _player != null && _player.Target.IsAlive &&
            _progress != null && _progress.IsRunning && _player.Target.Identity.Session == _progress.SessionId;

        /// <summary>玩家生命与本局计数建立后、刷怪开始前调用；开局失败交由 GameMode 统一停止。</summary>
        public void StartRun(EnemySpawner enemies, CombatSessionBehaviour session, CombatantBehaviour player, RunProgress progress)
        {
            StopRun();
            if (experiencePrefab == null || goldPrefab == null || enemies == null || session == null ||
                session.Runtime == null || player == null || !player.Target.IsAlive || progress == null ||
                !progress.IsRunning || player.Target.Identity.Session != progress.SessionId)
                throw new InvalidOperationException("DropSpawner needs pickup prefabs, enemies, a living player and the current run.");
            _enemies = enemies; _session = session; _player = player; _progress = progress;
            _random = new CombatRandom(session.Runtime.Catalog.Rules.RandomSeed);
            if (_experiencePool == null) CreatePools();
            EnabledTickPhases = TickPhases.Update;
            _running = true;
            _enemies.EnemyDied += OnEnemyDied;
        }

        private void OnEnemyDied(EnemyDeath death)
        {
            if (!CanCollect || !_progress.TryRecordKill(death.Result, death.Kind)) return;
            // 计数通知可同步结束对局；结束后的旧通知不能继续产生地面物品。
            if (!CanCollect || string.IsNullOrEmpty(death.DropTableId)) return;
            var table = _session.Runtime.Catalog.Get<DropTableDefinition>(death.DropTableId);
            Spawn(_experiencePool, PickupKind.Experience, table.Experience, death.Position);
            if (CanCollect && table.Gold > 0 && _random.NextUnit() < table.GoldChance)
                Spawn(_goldPool, PickupKind.Gold, table.Gold, death.Position);
        }

        private void Spawn(ActorPool<PickupActor> pool, PickupKind kind, int amount, Vector3 position)
        {
            if (amount <= 0 || !CanCollect) return;
            pool.Acquire(item => item.Initialize(this, _progress.SessionId, kind, amount, position));
        }

        /// <summary>固定位置掉落没有触发器；单个集合遍历避免每个物品挂 Update 或碰撞回调。</summary>
        public override void Tick(float deltaTime)
        {
            base.Tick(deltaTime);
            if (!CanCollect || deltaTime <= 0) return;
            _step.Clear(); _step.AddRange(_active);
            foreach (var item in _step)
            {
                if (!CanCollect) break;
                TryCollect(item);
            }
        }

        private void TryCollect(PickupActor item)
        {
            if (!CanCollect || item == null || !_active.Contains(item) || item.SessionId != _progress.SessionId) return;
            // 每次读取最终值，使已有永久拾取成长或之后的 Buff 修改无需再改 Collider 半径。
            double radius = _player.Runtime.Stats.Get(StatRole.PickupRadius);
            Vector2 offset = item.transform.position - _player.transform.position;
            if (offset.sqrMagnitude > radius * radius || !item.TryClaim(this)) return;
            try { _progress.TryAddPickup(item.SessionId, item.Kind, item.Amount); }
            finally { if (item != null && !item.IsRetiring) item.Despawn(); }
        }

        internal void Register(PickupActor item) => _active.Add(item);
        internal void Unregister(PickupActor item) => _active.Remove(item);

        /// <summary>先关闭入口并解绑死亡通知，再清地面；未拾取物不入账，已获得结果由 GameMode 保留。</summary>
        public void StopRun()
        {
            _running = false;
            if (_enemies != null) _enemies.EnemyDied -= OnEnemyDied;
            foreach (var item in _active.ToArray()) if (item != null && !item.IsRetiring) item.Despawn();
            _active.Clear();
            _step.Clear();
            _enemies = null; _session = null; _player = null; _progress = null; _random = null;
        }

        private void CreatePools()
        {
            _poolRoot = new GameObject("Run Pickups").transform;
            SceneManager.MoveGameObjectToScene(_poolRoot.gameObject, gameObject.scene);
            _factoryRoot = new GameObject("Inactive Factory").transform;
            _factoryRoot.SetParent(_poolRoot, false); _factoryRoot.gameObject.SetActive(false);
            int initial = Mathf.Max(0, initialPoolCapacity);
            _experiencePool = new ActorPool<PickupActor>(initial, () => CreatePickup(experiencePrefab));
            _goldPool = new ActorPool<PickupActor>(initial, () => CreatePickup(goldPrefab));
        }

        private PickupActor CreatePickup(PickupActor prefab)
        {
            var item = Instantiate(prefab, _factoryRoot, false);
            item.gameObject.SetActive(false);
            item.transform.SetParent(_poolRoot, false);
            return item;
        }

        protected override void OnRetire() { StopRun(); base.OnRetire(); }
        protected override void OnDisable() { StopRun(); base.OnDisable(); }
        protected override void OnDestroy()
        {
            StopRun();
            _experiencePool?.Dispose(); _goldPool?.Dispose();
            if (_poolRoot != null) Destroy(_poolRoot.gameObject);
            base.OnDestroy();
        }
    }
}
