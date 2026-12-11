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
    /// 多类型身体池和共享 AI 池的拥有者。WaveDirector 排请求，本类在镜头 LateTick 后按容量投放。
    /// Boss 优先；普通积压共用限速额度；死亡转发与换轮始终绑定本次出生身份。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AEnemySpawner : AActor
    {
        [SerializeField]
        private AEnemyPawn[] enemyPrefabs;
        [SerializeField]
        private CombatWaveAsset waveSettings;
        [SerializeField]
        private Camera spawnCamera;
        [SerializeField, Min(0)]
        private int initialPoolCapacity = 8;
        [SerializeField, Min(0.01f)]
        private float spawnMargin = 2.5f;
        [SerializeField, Min(0)]
        private float stoppingDistance = 0.9f;
        private readonly Dictionary<string, ActorPool<AEnemyPawn>> _pools = new Dictionary<string, ActorPool<AEnemyPawn>>();
        private readonly HashSet<AEnemyPawn> _live = new HashSet<AEnemyPawn>();
        private ActorPool<AEnemyAIController> _controllers;
        private Transform _poolRoot;
        private Transform _factoryRoot;
        private APawn _target;
        private AGameState _gameState;
        private ACombatSessionBehaviour _combatSession;
        private bool _running;
        private bool _spawnQueued;
        private int _generation;
        private CombatIdentity _bossIdentity;

        public WaveDirector Waves
        {
            get;
            private set;
        }

        public AEnemyPawn Boss
        {
            get;
            private set;
        }

        /// <summary>包含等待安全归还的槽位，防止同帧死亡与生成绕过总容量。</summary>
        public int EnemyCount => _pools.Values.Sum(pool => pool.CountActive);

        public bool IsSpawning => _running;

        public event Action<EnemyDeath> EnemyDied;

        /// <summary>Boss 出生、离场或轮次提交后通知 HUD 适配器，不依赖显示端逐帧查询。</summary>
        public event Action EncounterChanged;

        private bool CanSpawn => _running && isActiveAndEnabled && IsTickEnabled && !IsRetiring &&
            _combatSession != null && _combatSession.CanFight && Time.timeScale > 0 &&
            _target != null && _target.CanBePossessed && _gameState != null &&
            _gameState.MatchState == AGameState.EMatchState.InProgress && spawnCamera != null && spawnCamera.isActiveAndEnabled;

        /// <summary>新局清旧池与出生身份，再按当前 Catalog 创建独立调度会话。</summary>
        public void StartSpawning(APawn target, AGameState gameState, ACombatSessionBehaviour combatSession)
        {
            if (_running)
            {
                return;
            }

            StopSpawning();
            DisposePools();
            if (waveSettings == null || enemyPrefabs == null || spawnCamera == null || !spawnCamera.orthographic ||
                Mathf.Abs(spawnCamera.transform.forward.z) < 0.9999f || target == null || gameState == null || combatSession == null)
            {
                throw new InvalidOperationException("Assign wave settings, enemy prefabs and an XY orthographic spawn camera.");
            }

            _target = target;
            _gameState = gameState;
            _combatSession = combatSession;
            Waves = new WaveDirector(combatSession.Runtime.Catalog, waveSettings.Data.Id, combatSession.Runtime.Time);
            CreatePools();
            foreach (string id in new[]
            {
                Waves.Settings.NormalCharacter,
                Waves.Settings.FastCharacter,
                Waves.Settings.EliteCharacter,
                Waves.Settings.BossCharacter
            })
            {
                if (!_pools.ContainsKey(id))
                {
                    throw new InvalidOperationException("Missing enemy prefab for " + id);
                }
            }

            if (!string.IsNullOrEmpty(Waves.Settings.RangedCharacter) && !_pools.ContainsKey(Waves.Settings.RangedCharacter))
            {
                throw new InvalidOperationException("Missing ranged enemy prefab for " + Waves.Settings.RangedCharacter);
            }

            if (!string.IsNullOrEmpty(Waves.Settings.FastEliteCharacter) && !_pools.ContainsKey(Waves.Settings.FastEliteCharacter))
            {
                throw new InvalidOperationException("Missing fast elite enemy prefab for " + Waves.Settings.FastEliteCharacter);
            }

            _running = true;
            // 首批不等待间隔，位置仍在本帧镜头更新后采样。
            QueueSpawn();
        }

        public void StopSpawning()
        {
            _running = _spawnQueued = false;
            ++_generation;
        }

        /// <summary>结束不产生死亡奖励；先禁生成，再走身体与 AI 的成对归还。</summary>
        public void StopRun()
        {
            StopSpawning();
            Waves?.CancelPending();
            foreach (var pawn in _live.ToArray())
            {
                if (pawn != null && !pawn.IsRetiring)
                {
                    pawn.Despawn();
                }
            }

            _live.Clear();
            Boss = null;
            _bossIdentity = default;
            EncounterChanged?.Invoke();
        }

        public override void Tick(float deltaTime)
        {
            base.Tick(deltaTime);
            if (CanSpawn && deltaTime > 0)
            {
                QueueSpawn();
            }
        }

        private void QueueSpawn()
        {
            if (_spawnQueued)
            {
                return;
            }

            _spawnQueued = true;
            int generation = _generation;
            World.Defer(() =>
{
    if (this == null || generation != _generation)
    {
        return;
    }

    _spawnQueued = false;
    if (!CanSpawn)
    {
        return;
    }

    Waves.Advance(_combatSession.Runtime.Time);
    while (Waves.Bosses.Count > 0 && EnemyCount < Waves.Settings.MaxAlive)
    {
        if (!SpawnEnemy(Waves.Bosses.Peek()))
        {
            break;
        }

        Waves.Bosses.Dequeue();
    }
    if (Waves.Normal.Count == 0)
    {
        return;
    }

    var first = Waves.Normal.Peek();
    int budget = first.Fresh ? first.Types.Length - first.Cursor : Waves.RefillDue ?
        (Waves.BossPresent ? Waves.Settings.RefillBoss : Waves.Settings.RefillNormal) : 0;
    first.Fresh = false;
    // 满员也消费本次检查机会，不能积攒补发次数。
    while (budget-- > 0 && Waves.Normal.Count > 0 && Waves.Bosses.Count == 0 && EnemyCount < Waves.Settings.MaxAlive)
    {
        var batch = Waves.Normal.Peek();
        if (!SpawnEnemy(batch.Types[batch.Cursor]))
        {
            break;
        }

        Waves.ConsumeNormal();
    }
});
        }

        private bool SpawnEnemy(string type)
        {
            if (type == Waves.Settings.BossCharacter && Boss != null && Boss.Combat.Target.IsAlive)
            {
                return false;
            }

            if (!OffscreenSpawnArea.TrySample(spawnCamera, _target.transform.position.z, spawnMargin, out Vector3 position))
            {
                return false;
            }

            var settings = Waves.Settings;
            AEnemyPawn enemy = _pools[type].Acquire(pawn =>
{
    pawn.SetSpawnPosition(position);
    pawn.InitializeCombat(_combatSession, NotifyEnemyDeath, Waves.Round, settings.HealthPerRound, settings.DamagePerRound);
});
            if (enemy == null)
            {
                return false;
            }

            var controller = _controllers.Acquire(ai => ai.Configure(_target, _gameState, stoppingDistance));
            if (controller == null)
            {
                enemy.Despawn();
                return false;
            }
            controller.Possess(enemy);
            if (controller.ControlledPawn != enemy)
            {
                enemy.Despawn();
                controller.Despawn();
                return false;
            }
            _live.Add(enemy);
            enemy.Retired += RemoveEnemy;
            if (type == settings.BossCharacter)
            {
                Boss = enemy;
                _bossIdentity = enemy.Combat.Target.Identity;
                Waves.BossEntered(_combatSession.Runtime.Time);
                EncounterChanged?.Invoke();
            }
            return true;
        }

        private void RemoveEnemy(AEnemyPawn pawn)
        {
            pawn.Retired -= RemoveEnemy;
            _live.Remove(pawn);
            if (Boss == pawn)
            {
                Boss = null;
                _bossIdentity = default;
                EncounterChanged?.Invoke();
            }
        }

        private void NotifyEnemyDeath(EnemyDeath death)
        {
            bool nextRound = death.Result.Target.Equals(_bossIdentity);
            if (nextRound)
            {
                _bossIdentity = default;
                Boss = null;
            }
            // 掉落先收到有效会话；订阅者结束本局时不再推进轮次。
            try
            {
                EnemyDied?.Invoke(death);
            }
            finally
            {
                if (nextRound && _running && _combatSession.CanFight)
                {
                    Waves.BossDefeated(_combatSession.Runtime.Time);
                }

                if (nextRound)
                {
                    EncounterChanged?.Invoke();
                }
            }
        }

        private void CreatePools()
        {
            _poolRoot = new GameObject("Enemies").transform;
            SceneManager.MoveGameObjectToScene(_poolRoot.gameObject, gameObject.scene);
            _factoryRoot = new GameObject("Inactive Factory").transform;
            _factoryRoot.SetParent(_poolRoot, false);
            _factoryRoot.gameObject.SetActive(false);
            int capacity = Waves.Settings.MaxAlive;
            foreach (var prefab in enemyPrefabs)
            {
                if (prefab == null || prefab.GetComponent<CombatantBehaviour>()?.CharacterAsset == null)
                {
                    throw new InvalidOperationException("Every enemy prefab requires a character definition.");
                }

                string id = prefab.GetComponent<CombatantBehaviour>().CharacterAsset.Data.Id;
                int initial = prefab.Kind == EnemyKind.Normal ? Mathf.Min(initialPoolCapacity, capacity) : 0;
                _pools.Add(id, new ActorPool<AEnemyPawn>(initial, () => CreateEnemy(prefab), capacity));
            }
            _controllers = new ActorPool<AEnemyAIController>(Mathf.Min(initialPoolCapacity, capacity), CreateController, capacity);
        }

        private AEnemyPawn CreateEnemy(AEnemyPawn prefab)
        {
            var enemy = Instantiate(prefab, _factoryRoot, false);
            enemy.gameObject.SetActive(false);
            enemy.transform.SetParent(_poolRoot, false);
            return enemy;
        }

        private AEnemyAIController CreateController()
        {
            var instance = new GameObject("Enemy AI");
            instance.SetActive(false);
            instance.transform.SetParent(_poolRoot, false);
            return instance.AddComponent<AEnemyAIController>();
        }

        private void DisposePools()
        {
            foreach (var pool in _pools.Values)
            {
                pool.Dispose();
            }

            _pools.Clear();
            _controllers?.Dispose();
            _controllers = null;
            if (_poolRoot != null)
            {
                Destroy(_poolRoot.gameObject);
            }
        }

        protected override void OnDestroy()
        {
            StopRun();
            DisposePools();
            base.OnDestroy();
        }
    }
}
