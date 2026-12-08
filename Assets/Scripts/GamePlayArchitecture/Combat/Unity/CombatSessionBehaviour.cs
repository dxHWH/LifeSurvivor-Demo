using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GamePlayArchitecture.Combat
{
    /// <summary>
    /// World.FixedTick 的战斗入口：推进自研 TimerSystem 的本局计时域，再移动弹体、尝试释放武器。
    /// TimerSystem.Update 不推进手动域；暂停来源使用独立令牌，观察台单步不调用 StepCombat。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CombatSessionBehaviour : AActor
    {
        [SerializeField] private CombatCatalogAsset catalog;
        [SerializeField] private CombatProjectileActor projectilePrefab;
        private readonly List<CombatantBehaviour> _members = new List<CombatantBehaviour>();
        private readonly List<CombatProjectileActor> _projectiles = new List<CombatProjectileActor>();
        private readonly List<CombatantBehaviour> _memberStep = new List<CombatantBehaviour>();
        private readonly List<CombatProjectileActor> _projectileStep = new List<CombatProjectileActor>();
        private readonly HashSet<object> _pauseReasons = new HashSet<object>();
        private ActorPool<CombatProjectileActor> _pool;
        private Transform _poolRoot, _factoryRoot;
        private AGameState _match;
        public CombatWorld Runtime { get; private set; }
        public int ActiveProjectiles => _projectiles.Count;
        public CombatCatalogAsset CatalogAsset => catalog;
        public bool CanFight => Runtime != null && Runtime.CanFight && Time.timeScale > 0 && isActiveAndEnabled && !IsRetiring && IsTickEnabled &&
            (_match == null || _match.MatchState == AGameState.EMatchState.InProgress);

        public void ConfigureAssets(CombatCatalogAsset configuration, CombatProjectileActor prefab)
        { catalog = configuration; projectilePrefab = prefab; }

        /// <summary>GameMode 建立比赛状态后启动；同组件重开要在回调外调用，按新配置重建投递池。</summary>
        public void StartSession(AGameState match = null)
        {
            if (Runtime != null && !Runtime.Ended) return;
            if (catalog == null || projectilePrefab == null) throw new InvalidOperationException("Assign Combat Catalog and Projectile Prefab.");
            var configuration = catalog.CreateRuntimeCatalog();
            // 新局重新读取容量；不要把上一局池的上限当成新配置。正常场景重开会创建新组件。
            if (_pool != null)
            {
                _pool.Dispose(); _pool = null;
                if (_poolRoot != null) Destroy(_poolRoot.gameObject);
            }
            var timerSystem = TimerSystem.Instance;
            if (timerSystem == null) throw new InvalidOperationException("TimerSystem is unavailable while quitting.");
            Runtime = new CombatWorld(configuration, new CombatRandom(configuration.Rules.RandomSeed), timerSystem.CreateScope());
            _pauseReasons.Clear(); _match = match;
            EnabledTickPhases = TickPhases.Fixed;
            if (_pool == null)
            {
                _poolRoot = new GameObject("Combat Projectiles").transform;
                SceneManager.MoveGameObjectToScene(_poolRoot.gameObject, gameObject.scene);
                _factoryRoot = new GameObject("Inactive Factory").transform;
                _factoryRoot.SetParent(_poolRoot, false); _factoryRoot.gameObject.SetActive(false);
                _pool = new ActorPool<CombatProjectileActor>(configuration.Rules.ProjectilePoolInitial, CreateProjectile, configuration.Rules.ProjectilePoolCapacity);
            }
        }
        private CombatProjectileActor CreateProjectile()
        {
            var projectile = Instantiate(projectilePrefab, _factoryRoot, false);
            projectile.gameObject.SetActive(false);
            projectile.transform.SetParent(_poolRoot, false);
            return projectile;
        }
        public void SetPaused(object reason, bool paused)
        {
            if (reason == null) throw new ArgumentNullException(nameof(reason));
            if (paused) _pauseReasons.Add(reason); else _pauseReasons.Remove(reason);
            if (Runtime != null) Runtime.Paused = _pauseReasons.Count > 0;
            if (_pauseReasons.Count > 0) StopSimulation();
        }
        /// <summary>停止派发或暂停时立即清除已有刚体速度，不能只依赖后续 Tick 不再执行。</summary>
        public override void StopSimulation()
        {
            foreach (var member in _members)
                if (member != null) member.GetComponent<AActor>()?.StopSimulation();
            base.StopSimulation();
        }
        internal void Register(CombatantBehaviour member) { if (!_members.Contains(member)) _members.Add(member); }
        internal void Unregister(CombatantBehaviour member) => _members.Remove(member);
        internal void RegisterProjectile(CombatProjectileActor projectile) => _projectiles.Add(projectile);
        internal void UnregisterProjectile(CombatProjectileActor projectile) => _projectiles.Remove(projectile);

        public override void FixedTick(float deltaTime)
        {
            base.FixedTick(deltaTime);
            StepCombat(deltaTime);
        }
        /// <summary>公开的确定性验证入口。生产环境只由 FixedTick 调用，不能同时从 Update 再驱动。</summary>
        public void StepCombat(double deltaTime)
        {
            if (!CanFight || deltaTime <= 0) return;
            double advanced = Runtime.Advance(deltaTime);
            if (!CanFight) return;
            _projectileStep.Clear(); _projectileStep.AddRange(_projectiles);
            foreach (var projectile in _projectileStep)
                if (projectile != null && !projectile.IsRetiring) projectile.Advance(advanced);
            _memberStep.Clear(); _memberStep.AddRange(_members);
            foreach (var member in _memberStep)
            {
                if (!CanFight) break;
                if (member != null && member.Target.IsAlive && member.Weapon != null)
                    member.Weapon.UpdateAbility(() => FindNearest(member), (run, angles) => Release(member, run, angles));
            }
        }
        private CombatTarget FindNearest(CombatantBehaviour source)
        {
            double best = source.Weapon.Range * source.Weapon.Range;
            CombatTarget selected = default;
            foreach (var candidate in _members)
            {
                if (candidate == null || !candidate.Target.IsAlive || !Runtime.Catalog.Rules.IsHostile(source.Runtime.Faction, candidate.Runtime.Faction)) continue;
                double distance = ((Vector2)(candidate.transform.position - source.transform.position)).sqrMagnitude;
                if (distance > best || (distance == best && selected.IsValid && candidate.Runtime.Identity.Birth > selected.Identity.Birth)) continue;
                best = distance; selected = candidate.Target;
            }
            return selected;
        }
        private CombatantBehaviour Find(CombatIdentity identity) => _members.Find(x => x != null && x.Runtime != null && x.Runtime.Identity.Equals(identity));

        /// <summary>输入、AI 或 UI 的主动技能入口；使用与自动武器相同的角色能力管理、校验和投递实现。</summary>
        public AbilityActivationResult TryActivate(CombatantBehaviour source, AbilityHandle ability, CombatTarget target)
        {
            if (!CanFight || source == null || source.Session != this || !source.Target.IsAlive)
                return new AbilityActivationResult(AbilityFailure.InvalidSource);
            var spec = source.Runtime.Abilities.Find(ability);
            if (spec == null) return new AbilityActivationResult(AbilityFailure.InvalidHandle);
            return source.Runtime.Abilities.TryActivate(ability, new AbilityRequest(target, run =>
            {
                int count = ProjectileDelivery.Count(source.Runtime.Stats.Get(StatRole.ProjectileCount, spec.Weapon));
                bool delivered = Release(source, run, AutoWeapon.FanAngles(count, spec.Definition.FanAngleDegrees, spec.NextFanLeft));
                if (delivered && (count & 1) == 0) spec.NextFanLeft = !spec.NextFanLeft;
                return delivered;
            }));
        }

        private bool Release(CombatantBehaviour source, AbilityExecution run, double[] angles)
        {
            var target = run.Target; var skill = run.Definition; long weapon = run.Spec.Weapon;
            var targetObject = Find(target.Identity);
            if (!CanFight || targetObject == null || !target.IsAlive) return false;
            double range = source.Runtime.Stats.Get(StatRole.Range, weapon);
            if (((Vector2)(targetObject.transform.position - source.transform.position)).sqrMagnitude > range * range) return false;
            if (skill.Delivery == DeliveryPolicy.InstantArea)
            {
                var targets = new List<CombatTarget>();
                double radiusSquared = skill.AreaRadius * skill.AreaRadius;
                foreach (var member in _members)
                    if (member != null && ((Vector2)(member.transform.position - targetObject.transform.position)).sqrMagnitude <= radiusSquared) targets.Add(member.Target);
                AreaDelivery.Apply(source.Runtime, weapon, skill, targets, run.Attack, run.Effects);
                return true;
            }
            // 在生成首弹之前验证整组容量；失败不会先发半组，也不会开始冷却。
            if (_pool.CountActive + angles.Length > Runtime.Catalog.Rules.ProjectilePoolCapacity) return false;
            Vector2 direction = targetObject.transform.position - source.transform.position;
            if (direction.sqrMagnitude == 0) direction = source.transform.right;
            direction.Normalize();
            var acquired = new List<CombatProjectileActor>();
            try
            {
                foreach (double angle in angles)
                {
                    Vector2 shotDirection = Quaternion.Euler(0, 0, (float)angle) * direction;
                    // 一组弹共用提交时的攻击快照；每枚仍各持命中票据，保留原有多弹与穿透语义。
                    var projectile = _pool.Acquire(p => p.Initialize(this, source.Runtime, weapon, skill, source.transform.position, shotDirection, run.Attack));
                    if (projectile == null) { foreach (var item in acquired) item.Despawn(); return false; }
                    acquired.Add(projectile);
                }
                return true;
            }
            catch { foreach (var item in acquired) item.Despawn(); throw; }
        }
        public void EndSession()
        {
            if (Runtime == null || Runtime.Ended) return;
            Runtime.End();
            foreach (var member in _members.ToArray()) if (member != null) { member.GetComponent<AActor>()?.StopSimulation(); member.Close(); }
            foreach (var projectile in _projectiles.ToArray()) if (projectile != null) projectile.Despawn();
            _pauseReasons.Clear();
        }
        protected override void OnRetire() { EndSession(); base.OnRetire(); }
        protected override void OnDestroy()
        {
            EndSession(); _pool?.Dispose(); _pool = null;
            if (_poolRoot != null) Destroy(_poolRoot.gameObject);
            base.OnDestroy();
        }
    }
}
