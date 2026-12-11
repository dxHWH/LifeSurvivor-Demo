using System;
using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>
    /// 角色上的薄适配组件。GameMode/池配置委托每次出生调用 Initialize；Actor.OnRetire 调用 Close。
    /// 不自行 Update，不修改 SO。每次 Initialize 创建全新的出生身份，旧目标句柄永久失效。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CombatantBehaviour : MonoBehaviour
    {
        [SerializeField] private CombatCharacterAsset character;
        [SerializeField] private CombatWeaponAsset weapon;
        [Tooltip("可选：实现 IProjectilePresentation 的表现组件，只读取发射结果。")]
        [SerializeField] private MonoBehaviour projectilePresentation;
        [Tooltip("可选：读取真实扣血与死亡，异常不能中断原结算或角色回收。")]
        [SerializeField] private MonoBehaviour damagePresentation;
        private AActor _actor;
        private APawn _pawn;
        private CombatSessionBehaviour _session;
        private bool _initializing;
        public Combatant Runtime { get; private set; }
        public AutoWeapon Weapon { get; private set; }
        public AbilitySystem Abilities => Runtime?.Abilities;
        public CombatCharacterAsset CharacterAsset => character;
        public CombatSessionBehaviour Session => _session;
        public CombatTarget Target => Runtime == null ? default : Runtime.Target;
        public event Action<DamageResult> Died;
        /// <summary>升级暂停中也能换武器；旧弹体已捕获快照，继续自己的飞行与命中。</summary>
        public bool EquipWeapon(string id)
        {
            var owner = Runtime;
            if (owner == null || !owner.IsAlive) return false;
            owner.World.Catalog.Get<WeaponDefinition>(id);
            double progress = Weapon?.Progress ?? 1;
            Weapon?.Dispose(); Weapon = null;
            if (Runtime != owner || !owner.IsAlive) return false;
            Weapon = new AutoWeapon(owner, id);
            Weapon.RestoreProgress(progress);
            return true;
        }

        internal Vector3 VisualMuzzle(Vector2 direction, double time)
        {
            if (projectilePresentation != null && projectilePresentation.isActiveAndEnabled && projectilePresentation is IProjectilePresentation view)
            {
                try { return view.GetVisualMuzzle(direction, time); }
                catch (Exception error) { Debug.LogException(error, projectilePresentation); }
            }
            return transform.position;
        }
        /// <summary>表现异常只记录错误，不回滚已经成功生成的弹体，也不阻断冷却提交。</summary>
        internal void NotifyProjectileReleased(ProjectileShot shot)
        {
            if (projectilePresentation == null || !projectilePresentation.isActiveAndEnabled || !(projectilePresentation is IProjectilePresentation view)) return;
            try { view.OnProjectileReleased(shot); }
            catch (Exception error) { Debug.LogException(error, projectilePresentation); }
        }

        /// <summary>明确配置引用；用于运行时角色类型选择，常规场景直接在 Inspector 赋值。</summary>
        public void ConfigureAssets(CombatCharacterAsset characterAsset, CombatWeaponAsset weaponAsset = null)
        { character = characterAsset; weapon = weaponAsset; }

        /// <param name="beforeFill">创建角色后、填满生命前施加出生属性 Buff。</param>
        /// <param name="afterCreate">Runtime、武器和组件接线完成后配置附属能力；仍处于出生初始化范围，可用于非激活池对象。</param>
        public void Initialize(CombatSessionBehaviour session, Action<Combatant> beforeFill = null, Action<CombatantBehaviour> afterCreate = null)
        {
            Close();
            _actor = GetComponent<AActor>(); _pawn = _actor as APawn;
            if (_actor == null || character == null || session == null || session.Runtime == null)
                throw new InvalidOperationException("Combatant requires Actor, Character asset and a started CombatSession.");
            _session = session;
            _initializing = true;
            try
            {
                // 非激活池工厂可能尚未 Awake；初始化委托内部允许重建成长，激活之后恢复严格有效性检查。
                Runtime = session.Runtime.Spawn(character.Data.Id, () => this != null && _actor != null && !_actor.IsRetiring && enabled &&
                    (_initializing || _actor.isActiveAndEnabled), beforeFill);
                if (weapon != null) Weapon = new AutoWeapon(Runtime, weapon.Data.Id);
                Runtime.Stats.Changed += UpdateMovement;
                Runtime.DamageResolved += OnDamageResolved;
                Runtime.Died += OnDeath;
                UpdateMovement();
                session.Register(this);
                if (damagePresentation is ICombatDamagePresentation feedback)
                    try { feedback.BeginFeedback(this); } catch (Exception error) { Debug.LogException(error, damagePresentation); }
                // 敌人接触等组件要在同一个初始化范围内授予能力；返回后恢复严格的场景存活检查。
                afterCreate?.Invoke(this);
            }
            catch { Close(); throw; }
            finally { _initializing = false; }
        }
        private void UpdateMovement()
        {
            if (Runtime != null && _pawn != null && _pawn.Movement != null)
                _pawn.Movement.MoveSpeed = (float)Runtime.Stats.Get(StatRole.MoveSpeed);
        }
        private void OnDeath(DamageResult result)
        {
            _actor.StopSimulation();
            // 死亡已被核心锁定，此时 IsAlive 为 false。先捕获显示，再让原 Died 触发掉落/结束/回收。
            if (damagePresentation != null && damagePresentation.isActiveAndEnabled && damagePresentation is ICombatDamagePresentation feedback)
                try { feedback.OnDeath(result); } catch (Exception error) { Debug.LogException(error, damagePresentation); }
            Died?.Invoke(result);
        }
        private void OnDamageResolved(DamageResult result)
        {
            if (!result.Applied || result.HealthLoss <= 0 || result.Killed) return;
            if (damagePresentation != null && damagePresentation.isActiveAndEnabled && damagePresentation is ICombatDamagePresentation feedback)
                try { feedback.OnDamage(result); } catch (Exception error) { Debug.LogException(error, damagePresentation); }
        }
        /// <summary>立即退休清理和 OnDisable 兜底均可调用，重复调用无副作用；不替 Actor 手工归还池。</summary>
        public void Close()
        {
            if (_session != null) _session.Unregister(this);
            if (Runtime != null)
            {
                Runtime.Stats.Changed -= UpdateMovement;
                Runtime.DamageResolved -= OnDamageResolved;
                Runtime.Died -= OnDeath;
                Weapon?.Dispose();
                Runtime.Invalidate();
            }
            Weapon = null; Runtime = null; _session = null;
            if (damagePresentation is ICombatDamagePresentation feedback)
                try { feedback.EndFeedback(); } catch (Exception error) { Debug.LogException(error, damagePresentation); }
            if (projectilePresentation != null && projectilePresentation is IProjectilePresentation view)
            {
                try { view.ResetCombatPresentation(); }
                catch (Exception error) { Debug.LogException(error, projectilePresentation); }
            }
        }
        private void OnDisable() => Close();
        private void OnDestroy() => Close();
    }
}
