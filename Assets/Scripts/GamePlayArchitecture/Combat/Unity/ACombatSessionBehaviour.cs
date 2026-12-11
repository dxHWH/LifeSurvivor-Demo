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
    public sealed class ACombatSessionBehaviour : AActor
    {
        [Serializable]
        private sealed class ProjectileBinding
        {
            public CombatSkillAsset Skill;
            public ACombatProjectileActor Prefab;
        }

        [SerializeField]
        private CombatCatalogAsset catalog;
        [SerializeField]
        private ACombatProjectileActor projectilePrefab;
        [Tooltip("按技能选择外观/弹体池；没有覆盖的技能继续使用默认弹体。所有类型共用总容量。")]
        [SerializeField]
        private ProjectileBinding[] projectileOverrides = Array.Empty<ProjectileBinding>();
        private readonly List<CombatantBehaviour> _members = new List<CombatantBehaviour>();
        private readonly List<ACombatProjectileActor> _projectiles = new List<ACombatProjectileActor>();
        private readonly List<CombatantBehaviour> _memberStep = new List<CombatantBehaviour>();
        private readonly List<ACombatProjectileActor> _projectileStep = new List<ACombatProjectileActor>();
        private readonly HashSet<object> _pauseReasons = new HashSet<object>();
        private ActorPool<ACombatProjectileActor> _pool;
        private readonly Dictionary<ACombatProjectileActor, ActorPool<ACombatProjectileActor>> _pools = new Dictionary<ACombatProjectileActor, ActorPool<ACombatProjectileActor>>();
        private readonly Dictionary<string, ActorPool<ACombatProjectileActor>> _skillPools = new Dictionary<string, ActorPool<ACombatProjectileActor>>(StringComparer.Ordinal);
        private Transform _poolRoot;
        private Transform _factoryRoot;
        private AGameState _match;
        private IAmmunitionPresentation _ammunitionPresentation;
        private bool _endingSession;

        public CombatWorld Runtime
        {
            get;
            private set;
        }

        public int ActiveProjectiles => _projectiles.Count;

        public CombatCatalogAsset CatalogAsset => catalog;

        public bool CanFight => !_endingSession && Runtime != null && Runtime.CanFight && Time.timeScale > 0 && isActiveAndEnabled && !IsRetiring && IsTickEnabled &&
            (_match == null || _match.MatchState == AGameState.EMatchState.InProgress);

        public void ConfigureAssets(CombatCatalogAsset configuration, ACombatProjectileActor prefab)
        {
            catalog = configuration;
            projectilePrefab = prefab;
        }

        /// <summary>GameMode 建立比赛状态后启动；同组件重开要在回调外调用，按新配置重建投递池。</summary>
        public void StartSession(AGameState match = null)
        {
            if (_endingSession)
            {
                throw new InvalidOperationException("不能在战斗会话清理回调中开始新会话。");
            }

            if (Runtime != null && !Runtime.Ended)
            {
                return;
            }

            if (catalog == null || projectilePrefab == null)
            {
                throw new InvalidOperationException("Assign Combat Catalog and Projectile Prefab.");
            }

            var configuration = catalog.CreateRuntimeCatalog();
            // 先验证覆盖表，再建本局池；遗漏、重复或非弹体技能不能静默回退成玩家标准弹。
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var binding in projectileOverrides ?? Array.Empty<ProjectileBinding>())
            {
                if (binding == null || binding.Skill == null || binding.Prefab == null || !ids.Add(binding.Skill.Data.Id))
                {
                    throw new InvalidOperationException("Projectile overrides need a unique skill and a prefab.");
                }

                if (configuration.Get<SkillDefinition>(binding.Skill.Data.Id).Delivery != DeliveryPolicy.StraightProjectile)
                {
                    throw new InvalidOperationException("Projectile override must refer to a straight projectile skill.");
                }
            }
            // 游戏内重开沿用组件，但每种池、计时域和技能映射都必须属于新会话。
            DisposeProjectilePools();
            var timerSystem = TimerSystem.Instance;
            if (timerSystem == null)
            {
                throw new InvalidOperationException("TimerSystem is unavailable while quitting.");
            }

            Runtime = new CombatWorld(configuration, new CombatRandom(configuration.Rules.RandomSeed), timerSystem.CreateScope());
            _pauseReasons.Clear();
            _match = match;
            _ammunitionPresentation = null;
            foreach (var component in GetComponents<MonoBehaviour>())
            {
                if (component is IAmmunitionPresentation presentation)
                {
                    _ammunitionPresentation = presentation;
                    break;
                }
            }

            EnabledTickPhases = TickPhases.Fixed;
            try
            {
                _poolRoot = new GameObject("Combat Projectiles").transform;
                SceneManager.MoveGameObjectToScene(_poolRoot.gameObject, gameObject.scene);
                _factoryRoot = new GameObject("Inactive Factory").transform;
                _factoryRoot.SetParent(_poolRoot, false);
                _factoryRoot.gameObject.SetActive(false);
                _pool = GetOrCreatePool(projectilePrefab, configuration.Rules.ProjectilePoolInitial);
                foreach (var binding in projectileOverrides ?? Array.Empty<ProjectileBinding>())
                {
                    _skillPools.Add(binding.Skill.Data.Id, GetOrCreatePool(binding.Prefab, 0));
                }
            }
            catch
            {
                Runtime.End();
                DisposeProjectilePools();
                throw;
            }
        }

        private ActorPool<ACombatProjectileActor> GetOrCreatePool(ACombatProjectileActor prefab, int initial)
        {
            if (_pools.TryGetValue(prefab, out var pool))
            {
                return pool;
            }

            pool = new ActorPool<ACombatProjectileActor>(initial, () => CreateProjectile(prefab), Runtime.Catalog.Rules.ProjectilePoolCapacity);
            _pools.Add(prefab, pool);
            return pool;
        }

        private ACombatProjectileActor CreateProjectile(ACombatProjectileActor prefab)
        {
            var projectile = Instantiate(prefab, _factoryRoot, false);
            projectile.gameObject.SetActive(false);
            projectile.transform.SetParent(_poolRoot, false);
            return projectile;
        }

        private int OccupiedProjectileSlots()
        {
            // CountActive 包括等待安全归还的对象；仅数 _projectiles 会让同帧回收绕过容量。
            int count = 0;
            foreach (var pool in _pools.Values)
            {
                count += pool.CountActive;
            }

            return count;
        }

        private void DisposeProjectilePools()
        {
            foreach (var pool in _pools.Values)
            {
                pool.Dispose();
            }

            _pools.Clear();
            _skillPools.Clear();
            _pool = null;
            _projectiles.Clear();
            _projectileStep.Clear();
            if (_poolRoot != null)
            {
                Destroy(_poolRoot.gameObject);
            }

            _poolRoot = _factoryRoot = null;
        }

        public void SetPaused(object reason, bool paused)
        {
            if (reason == null)
            {
                throw new ArgumentNullException(nameof(reason));
            }

            if (paused)
            {
                _pauseReasons.Add(reason);
            }
            else
            {
                _pauseReasons.Remove(reason);
            }

            if (Runtime != null)
            {
                Runtime.Paused = _endingSession || _pauseReasons.Count > 0;
            }

            if (_pauseReasons.Count > 0)
            {
                StopSimulation();
            }
        }

        /// <summary>停止派发或暂停时立即清除已有刚体速度，不能只依赖后续 Tick 不再执行。</summary>
        public override void StopSimulation()
        {
            foreach (var member in _members)
            {
                if (member != null)
                {
                    member.GetComponent<AActor>()?.StopSimulation();
                }
            }

            base.StopSimulation();
        }

        internal void Register(CombatantBehaviour member)
        {
            if (!_members.Contains(member))
            {
                _members.Add(member);
            }
        }

        internal void Unregister(CombatantBehaviour member) => _members.Remove(member);

        internal void RegisterProjectile(ACombatProjectileActor projectile) => _projectiles.Add(projectile);

        internal void UnregisterProjectile(ACombatProjectileActor projectile) => _projectiles.Remove(projectile);

        public override void FixedTick(float deltaTime)
        {
            base.FixedTick(deltaTime);
            StepCombat(deltaTime);
        }

        /// <summary>公开的确定性验证入口。生产环境只由 FixedTick 调用，不能同时从 Update 再驱动。</summary>
        public void StepCombat(double deltaTime)
        {
            if (!CanFight || deltaTime <= 0)
            {
                return;
            }

            double advanced = Runtime.Advance(deltaTime);
            if (!CanFight)
            {
                return;
            }

            _projectileStep.Clear();
            _projectileStep.AddRange(_projectiles);
            foreach (var projectile in _projectileStep)
            {
                if (projectile != null && !projectile.IsRetiring)
                {
                    projectile.Advance(advanced);
                }
            }

            _memberStep.Clear();
            _memberStep.AddRange(_members);
            foreach (var member in _memberStep)
            {
                if (!CanFight)
                {
                    break;
                }

                if (member != null && member.Target.IsAlive && member.Weapon != null)
                {
                    member.Weapon.UpdateAbility(() => FindNearest(member), (run, angles) => Release(member, run, angles));
                }
            }
        }

        private CombatTarget FindNearest(CombatantBehaviour source)
        {
            double best = source.Weapon.Range * source.Weapon.Range;
            CombatTarget selected = default;
            foreach (var candidate in _members)
            {
                if (candidate == null || !candidate.Target.IsAlive || !Runtime.Catalog.Rules.IsHostile(source.Runtime.Faction, candidate.Runtime.Faction))
                {
                    continue;
                }

                double distance = ((Vector2)(candidate.transform.position - source.transform.position)).sqrMagnitude;
                if (distance > best || (distance == best && selected.IsValid && candidate.Runtime.Identity.Birth > selected.Identity.Birth))
                {
                    continue;
                }

                best = distance;
                selected = candidate.Target;
            }
            return selected;
        }

        private CombatantBehaviour Find(CombatIdentity identity) => _members.Find(x => x != null && x.Runtime != null && x.Runtime.Identity.Equals(identity));

        /// <summary>只读目标位置查询；表现按出生身份取当前目标，不保存可能已被池复用的 Transform。</summary>
        public bool TryGetTargetPosition(CombatTarget target, out Vector3 position)
        {
            var member = target.IsAlive ? Find(target.Identity) : null;
            position = member != null ? member.transform.position : Vector3.zero;
            return member != null;
        }

        /// <summary>同一成员表提供范围快照，具体阵营和单次去重仍由核心投递判断。</summary>
        public CombatTarget[] TargetsInRadius(Vector2 center, double radius)
        {
            var targets = new List<CombatTarget>();
            if (!CanFight)
            {
                return targets.ToArray();
            }

            foreach (var member in _members)
            {
                if (member != null && member.Target.IsAlive && ((Vector2)member.transform.position - center).sqrMagnitude <= radius * radius)
                {
                    targets.Add(member.Target);
                }
            }

            return targets.ToArray();
        }

        public void ApplyKnockback(CombatTarget target, long handle, Vector2 origin, Vector2 fallback, float speed)
        {
            if (!CanFight || !target.IsAlive || target.Entity.World != Runtime || !target.Entity.Buffs.Contains(handle))
            {
                return;
            }

            var member = Find(target.Identity);
            if (member == null)
            {
                return;
            }

            Vector2 direction = (Vector2)member.transform.position - origin;
            if (direction.sqrMagnitude < 0.0001f)
            {
                direction = fallback;
            }

            if (member.GetComponent<AActor>() is ICombatDisplacementReceiver receiver)
            {
                receiver.BeginKnockback(handle, direction.normalized, speed);
            }
        }

        public void ShowAmmunitionImpact(CombatIdentity source, Vector3 origin, Vector3 end, float radius, bool lightning)
        {
            if (!CanFight)
            {
                return;
            }

            try
            {
                _ammunitionPresentation?.ShowAmmunitionImpact(source, origin, end, radius, lightning);
            }
            catch (Exception error)
            {
                Debug.LogException(error, this);
            }
        }

        public ILightningChainPresentation BeginLightning(CombatIdentity source, CombatTarget origin)
        {
            try
            {
                if (!CanFight || source.Session != origin.Identity.Session || !TryCaptureLightning(origin, out var point))
                {
                    return null;
                }

                return new LightningCapture(this, source, point);
            }
            catch (Exception error)
            {
                Debug.LogException(error, this);
                return null;
            }
        }

        private bool TryCaptureLightning(CombatTarget target, out LightningNode point)
        {
            point = default;
            if (!CanFight || !target.IsAlive || target.Entity.World != Runtime)
            {
                return false;
            }

            var member = Find(target.Identity);
            if (member == null)
            {
                return false;
            }

            var anchor = member.GetComponent<ICombatEffectAnchor>();
            point = new LightningNode(target.Identity, anchor != null ? anchor.EffectAnchor : member.transform.position);
            return true;
        }

        /// <summary>每次命中各持一张票据；重入、结束或重开不能覆盖另一条链，也不能延迟补发旧局特效。</summary>
        private sealed class LightningCapture : ILightningChainPresentation
        {
            private readonly ACombatSessionBehaviour _session;
            private readonly CombatWorld _world;
            private readonly CombatIdentity _source;
            private readonly LightningNode _origin;
            private readonly List<LightningNode> _points = new List<LightningNode>();
            private bool _completed;

            public LightningCapture(ACombatSessionBehaviour session, CombatIdentity source, LightningNode origin)
            {
                _session = session;
                _world = session.Runtime;
                _source = source;
                _origin = origin;
            }

            private bool Current => !_completed && _session != null && _session.CanFight && ReferenceEquals(_session.Runtime, _world);

            public void Include(CombatTarget target)
            {
                if (!Current)
                {
                    return;
                }

                try
                {
                    if (_session.TryCaptureLightning(target, out var point))
                    {
                        _points.Add(point);
                    }
                }
                catch (Exception error)
                {
                    Debug.LogException(error, _session);
                }
            }

            public void Complete()
            {
                if (!Current)
                {
                    _completed = true;
                    _points.Clear();
                    return;
                }
                _completed = true; // 先关闭票据，再调用表现；重复完成与表现回调重入都不能生成第二条链。
                try
                {
                    var path = LightningChainPath.Order(_origin, _points);
                    if (path.Length != 0)
                    {
                        _session._ammunitionPresentation?.ShowLightningChain(_source, path);
                    }
                }
                catch (Exception error)
                {
                    Debug.LogException(error, _session);
                }
                finally
                {
                    _points.Clear();
                }
            }
        }

        /// <summary>在指定世界落点取样瞬时范围；手雷等地面投递复用同一阵营、伤害与命中去重逻辑。</summary>
        public int ApplyAreaAt(Combatant source, SkillDefinition skill, Vector2 center, AttackSnapshot attack, EffectExecution effects)
        {
            if (!CanFight || source == null || !source.IsAlive || source.World != Runtime ||
                !source.Identity.Equals(attack.Source) || skill.Delivery != DeliveryPolicy.InstantArea)
            {
                return 0;
            }

            var targets = new List<CombatTarget>();
            double radiusSquared = skill.AreaRadius * skill.AreaRadius;
            foreach (var member in _members)
            {
                if (member != null && ((Vector2)member.transform.position - center).sqrMagnitude <= radiusSquared)
                {
                    targets.Add(member.Target);
                }
            }

            return AreaDelivery.Apply(source, 0, skill, targets, attack, effects);
        }

        /// <summary>输入、AI 或 UI 的主动技能入口；使用与自动武器相同的角色能力管理、校验和投递实现。</summary>
        public AbilityActivationResult TryActivate(CombatantBehaviour source, AbilityHandle ability, CombatTarget target)
        {
            if (!CanFight || source == null || source.Session != this || !source.Target.IsAlive)
            {
                return new AbilityActivationResult(AbilityFailure.InvalidSource);
            }

            var spec = source.Runtime.Abilities.Find(ability);
            if (spec == null)
            {
                return new AbilityActivationResult(AbilityFailure.InvalidHandle);
            }

            return source.Runtime.Abilities.TryActivate(ability, new AbilityRequest(target, run =>
            {
                int count = ProjectileDelivery.Count(source.Runtime.Stats.Get(StatRole.ProjectileCount, spec.Weapon));
                bool delivered = Release(source, run, AutoWeapon.FanAngles(count, spec.Definition.FanAngleDegrees, spec.NextFanLeft));
                if (delivered && (count & 1) == 0)
                {
                    spec.NextFanLeft = !spec.NextFanLeft;
                }

                return delivered;
            }));
        }

        private bool Release(CombatantBehaviour source, AbilityExecution run, double[] angles)
        {
            var target = run.Target;
            var skill = run.Definition;
            long weapon = run.Spec.Weapon;
            var targetObject = Find(target.Identity);
            if (!CanFight || targetObject == null || !target.IsAlive)
            {
                return false;
            }

            double range = source.Runtime.Stats.Get(StatRole.Range, weapon);
            if (((Vector2)(targetObject.transform.position - source.transform.position)).sqrMagnitude > range * range)
            {
                return false;
            }

            if (skill.Delivery == DeliveryPolicy.InstantArea)
            {
                var targets = new List<CombatTarget>();
                double radiusSquared = skill.AreaRadius * skill.AreaRadius;
                foreach (var member in _members)
                {
                    if (member != null && ((Vector2)(member.transform.position - targetObject.transform.position)).sqrMagnitude <= radiusSquared)
                    {
                        targets.Add(member.Target);
                    }
                }

                AreaDelivery.Apply(source.Runtime, weapon, skill, targets, run.Attack, run.Effects);
                return true;
            }
            // 在生成首弹之前验证整组容量；失败不会先发半组，也不会开始冷却。
            if (OccupiedProjectileSlots() + angles.Length > Runtime.Catalog.Rules.ProjectilePoolCapacity)
            {
                return false;
            }

            if (angles.Length == 0)
            {
                return false;
            }

            var pool = _skillPools.TryGetValue(skill.Id, out var configuredPool) ? configuredPool : _pool;
            Vector2 direction = targetObject.transform.position - source.transform.position;
            if (direction.sqrMagnitude == 0)
            {
                direction = source.transform.right;
            }

            direction.Normalize();
            // 枪口仅影响显示起点；逻辑轨迹继续从角色根点出发，保留贴身命中、射程和扇形规则。
            Vector3 visualMuzzle = source.VisualMuzzle(direction, Runtime.Time);
            var acquired = new List<ACombatProjectileActor>();
            try
            {
                foreach (double angle in angles)
                {
                    Vector2 shotDirection = Quaternion.Euler(0, 0, (float)angle) * direction;
                    // 一组弹共用提交时的攻击快照；每枚仍各持命中票据，保留原有多弹与穿透语义。
                    var projectile = pool.Acquire(p => p.Initialize(this, source.Runtime, weapon, skill, source.transform.position, shotDirection, run.Attack, visualMuzzle));
                    if (projectile == null)
                    {
                        foreach (var item in acquired)
                        {
                            item.Despawn();
                        }

                        return false;
                    }
                    acquired.Add(projectile);
                }
            }
            catch
            {
                foreach (var item in acquired)
                {
                    item.Despawn();
                }

                throw;
            }
            // 失败或半组回滚都不会通知；表现回调位于回滚边界外，同组多弹只播放一次。
            double frequency = source.Runtime.Stats.Get(StatRole.AttackFrequency, weapon);
            source.NotifyProjectileReleased(new ProjectileShot(source.Target.Identity, weapon, run.Id, direction,
                Runtime.Time, frequency > 0 ? 1 / frequency : double.PositiveInfinity));
            return true;
        }

        public void EndSession()
        {
            if (Runtime == null || Runtime.Ended || _endingSession)
            {
                return;
            }

            _endingSession = true;
            // 清理顺序改变后仍先封闭伤害/技能入口；保留时域供各组件正常撤销预约。
            Runtime.Paused = true;
            try
            {
                // 先让各 Actor 逆序撤销技能、表现与出生，再结束共同的时域；成员移除使用快照。
                foreach (var member in _members.ToArray())
                {
                    if (member != null)
                    {
                        member.Owner?.StopSimulation();
                        member.Owner?.StopActorComponents();
                    }
                }

                Runtime.End();
                foreach (var projectile in _projectiles.ToArray())
                {
                    if (projectile != null)
                    {
                        projectile.Despawn();
                    }
                }

                _pauseReasons.Clear();
            }
            finally
            {
                _endingSession = false;
            }
        }

        protected override void OnRetire()
        {
            EndSession();
            base.OnRetire();
        }

        protected override void OnDestroy()
        {
            EndSession();
            DisposeProjectilePools();
            base.OnDestroy();
        }
    }
}
