using System;
using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>
    /// 创建角色战斗状态，连接属性、武器与伤害通知。
    /// Actor 在表现和技能之前启动它，结束时最后释放战斗状态。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CombatantBehaviour : ActorComponent
    {
        protected override int InitializationOrder => -100;

        protected override bool StopsActorContextWhenDisabled => true;

        [SerializeField]
        private CombatCharacterAsset character;
        [SerializeField]
        private CombatWeaponAsset weapon;
        [Tooltip("可选：实现 IProjectilePresentation 的表现组件，只读取发射结果。")]
        [SerializeField]
        private MonoBehaviour projectilePresentation;
        [Tooltip("可选：读取真实扣血与死亡，异常不能中断原结算或角色回收。")]
        [SerializeField]
        private MonoBehaviour damagePresentation;
        private APawn _pawn;
        private ACombatSessionBehaviour _session;

        public Combatant Runtime
        {
            get;
            private set;
        }

        public AutoWeapon Weapon
        {
            get;
            private set;
        }

        public AbilitySystem Abilities => Runtime?.Abilities;

        public CombatCharacterAsset CharacterAsset => character;

        public ACombatSessionBehaviour Session => _session;

        public CombatTarget Target => Runtime == null ? default : Runtime.Target;

        public event Action<DamageResult> Died;

        /// <summary>升级暂停中也能换武器；旧弹体已捕获快照，继续自己的飞行与命中。</summary>
        public bool EquipWeapon(string id)
        {
            var owner = Runtime;
            if (owner == null || !owner.IsAlive)
            {
                return false;
            }

            owner.World.Catalog.Get<WeaponDefinition>(id);
            double progress = Weapon?.Progress ?? 1;
            Weapon?.Dispose();
            Weapon = null;
            if (Runtime != owner || !owner.IsAlive)
            {
                return false;
            }

            Weapon = new AutoWeapon(owner, id);
            Weapon.RestoreProgress(progress);
            return true;
        }

        internal Vector3 VisualMuzzle(Vector2 direction, double time)
        {
            if (projectilePresentation != null && projectilePresentation.isActiveAndEnabled && projectilePresentation is IProjectilePresentation view)
            {
                try
                {
                    return view.GetVisualMuzzle(direction, time);
                }
                catch (Exception error)
                {
                    Debug.LogException(error, projectilePresentation);
                }
            }
            return transform.position;
        }

        /// <summary>表现异常只记录错误，不回滚已经成功生成的弹体，也不阻断冷却提交。</summary>
        internal void NotifyProjectileReleased(ProjectileShot shot)
        {
            if (projectilePresentation == null || !projectilePresentation.isActiveAndEnabled || !(projectilePresentation is IProjectilePresentation view))
            {
                return;
            }

            try
            {
                view.OnProjectileReleased(shot);
            }
            catch (Exception error)
            {
                Debug.LogException(error, projectilePresentation);
            }
        }

        /// <summary>明确配置引用；用于运行时角色类型选择，常规场景直接在 Inspector 赋值。</summary>
        public void ConfigureAssets(CombatCharacterAsset characterAsset, CombatWeaponAsset weaponAsset = null)
        {
            character = characterAsset;
            weapon = weaponAsset;
        }

        protected override void OnActorStart(ActorComponentContext context)
        {
            var run = CombatActorContext.Begin(context, this);
            var session = run.Session;
            _pawn = Owner as APawn;
            if (Owner == null || character == null)
            {
                throw new InvalidOperationException("Combatant requires Actor, Character asset and a started CombatSession.");
            }

            _session = session;
            // 非激活工厂允许整个 Actor 组件批次授予能力；批次返回后立即恢复严格的激活检查。
            Runtime = session.Runtime.Spawn(character.Data.Id, () => this != null && Owner != null && !Owner.IsRetiring && enabled &&
                IsRunning && (Owner.IsStartingActorComponents || Owner.isActiveAndEnabled), run.BeforeFill);
            run.RecordBirth(Runtime);
            if (weapon != null)
            {
                Weapon = new AutoWeapon(Runtime, weapon.Data.Id);
            }

            Runtime.Stats.Changed += UpdateMovement;
            Runtime.DamageResolved += OnDamageResolved;
            Runtime.Died += OnDeath;
            UpdateMovement();
            session.Register(this);
            // 只建立本局流程数据；表现和技能由 Actor 后续启动，不在这里递归开始组件。
            run.AfterCreate?.Invoke(this);
        }

        private void UpdateMovement()
        {
            if (Runtime != null && _pawn != null && _pawn.Movement != null)
            {
                _pawn.Movement.MoveSpeed = (float)Runtime.Stats.Get(StatRole.MoveSpeed);
            }
        }

        private void OnDeath(DamageResult result)
        {
            Owner.StopSimulation();
            // 死亡已被核心锁定，此时 IsAlive 为 false。先捕获显示，再让原 Died 触发掉落/结束/回收。
            if (damagePresentation != null && damagePresentation.isActiveAndEnabled && damagePresentation is ICombatDamagePresentation feedback)
            {
                try
                {
                    feedback.OnDeath(result);
                }
                catch (Exception error)
                {
                    Debug.LogException(error, damagePresentation);
                }
            }

            Died?.Invoke(result);
        }

        private void OnDamageResolved(DamageResult result)
        {
            if (!result.Applied || result.HealthLoss <= 0 || result.Killed)
            {
                return;
            }

            if (damagePresentation != null && damagePresentation.isActiveAndEnabled && damagePresentation is ICombatDamagePresentation feedback)
            {
                try
                {
                    feedback.OnDamage(result);
                }
                catch (Exception error)
                {
                    Debug.LogException(error, damagePresentation);
                }
            }
        }

        /// <summary>Actor 已先停止技能与表现，再撤销本次出生；不反向调用 Actor 停止入口。</summary>
        protected override void OnActorStop(ActorComponentStopReason reason)
        {
            var session = _session;
            var runtime = Runtime;
            var weaponRuntime = Weapon;
            // 先清公开引用，撤销能力中的同步通知不能再使用这一出生。
            Weapon = null;
            Runtime = null;
            _session = null;
            _pawn = null;
            if (session != null)
            {
                session.Unregister(this);
            }

            if (runtime != null)
            {
                runtime.Stats.Changed -= UpdateMovement;
                runtime.DamageResolved -= OnDamageResolved;
                runtime.Died -= OnDeath;
                try
                {
                    weaponRuntime?.Dispose();
                }
                finally
                {
                    runtime.Invalidate();
                }
            }
        }
    }
}
