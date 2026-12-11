using System;
using System.Collections.Generic;
using System.Linq;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using EventBus = GamePlayArchitecture.EventSystem;

namespace LifeSurvivor
{
    /// <summary>
    /// 玩家 Actor 管理的技能适配器。InputAction 回调只排原事件总线的 Logic 命令；
    /// 闪避由玩家 Pawn 在原物理阶段执行，手雷借用 ActorPool，所有期限来自本局 TimerScope。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerSkills : ActorComponent
    {
        [SerializeField]
        private CombatPlayerSkillAsset settings;
        [SerializeField]
        private AFragmentationGrenadeActor grenadePrefab;
        [SerializeField]
        private Camera aimCamera;
        [SerializeField]
        private PlayerDodgeAfterimage dodgeAfterimage;
        private ATopDownGameMode _mode;
        private ASurvivalPlayerPawn _pawn;
        private ActorPool<AFragmentationGrenadeActor> _pool;
        private Transform _poolRoot;
        private Transform _factory;
        private readonly HashSet<AFragmentationGrenadeActor> _active = new HashSet<AFragmentationGrenadeActor>();
        private readonly UICommandGate _dodgeGate = new UICommandGate();
        private readonly UICommandGate _grenadeGate = new UICommandGate();
        private UIEventSubscriptions _subscriptions;
        private InputAction _dodgeInput;
        private InputAction _grenadeInput;
        private InputAction _movementInput;
        private Vector2 _lastDirection = Vector2.down;
        private Vector2 _dodgeDirection;
        private float _dodgeDistanceLeft;
        private bool _wasDodging;

        public PlayerSkillRuntime Runtime
        {
            get;
            private set;
        }

        public int ActiveGrenades => _active.Count;

        private bool CanUse => isActiveAndEnabled && Runtime != null && Runtime.Owner.IsAlive &&
            _mode != null && _mode.Phase == SurvivalPhase.Playing && !_mode.IsPaused &&
            _mode.CombatSession.CanFight && _pawn != null && _pawn.CanMove;

        private void BindInput()
        {
            _subscriptions = new UIEventSubscriptions(EventBus.Instance);
            _subscriptions.Listen<PlayerSkillCommand>(OnCommand);
            _dodgeInput = new InputAction("Player Dodge", InputActionType.Button);
            _dodgeInput.AddBinding("<Keyboard>/leftShift");
            _dodgeInput.AddBinding("<Keyboard>/rightShift");
            _grenadeInput = new InputAction("Player Grenade", InputActionType.Button, "<Mouse>/rightButton");
            _dodgeInput.performed += OnDodgeInput;
            _grenadeInput.performed += OnGrenadeInput;
            _dodgeInput.Enable();
            _grenadeInput.Enable();
        }

        protected override void OnActorStart(ActorComponentContext context)
        {
            var run = SurvivalActorContext.Require(context, Owner);
            var mode = run.GameMode;
            DisposePool();
            if (settings == null || grenadePrefab == null || aimCamera == null || dodgeAfterimage == null)
            {
                throw new InvalidOperationException("玩家技能需要正式配置、手雷 Prefab、瞄准摄像机和闪避残影。");
            }

            _mode = mode;
            _pawn = Owner as ASurvivalPlayerPawn;
            if (_pawn == null || mode == null || mode.PlayerPawn != Owner || mode.PlayerCombat != run.Combat)
            {
                throw new InvalidOperationException("玩家技能必须属于当前对局的 ASurvivalPlayerPawn。");
            }

            var data = mode.CombatSession.Runtime.Catalog.Get<PlayerSkillDefinition>(settings.Data.Id);
            Runtime = new PlayerSkillRuntime(mode.PlayerCombat.Runtime, data);
            Runtime.Changed += OnRuntimeChanged;
            _pawn.BindSkills(this);
            dodgeAfterimage.BeginRun(Runtime, _pawn.transform);
            _poolRoot = new GameObject("Player Grenades").transform;
            SceneManager.MoveGameObjectToScene(_poolRoot.gameObject, gameObject.scene);
            _factory = new GameObject("Inactive Factory").transform;
            _factory.SetParent(_poolRoot, false);
            _factory.gameObject.SetActive(false);
            _pool = new ActorPool<AFragmentationGrenadeActor>(0, () =>
{
    var actor = Instantiate(grenadePrefab, _factory, false);
    actor.gameObject.SetActive(false);
    actor.transform.SetParent(_poolRoot, false);
    return actor;
}, data.GrenadePoolCapacity);
            _lastDirection = Vector2.down;
            _movementInput = (mode.PlayerController.MovementInputSource as UnityMovementInputSource)?.MovementAction;
            if (_movementInput != null)
            {
                _movementInput.performed += OnMovement;
            }

            BindInput();
            Notify();
        }

        private void OnMovement(InputAction.CallbackContext context)
        {
            if (!CanUse)
            {
                return;
            }

            Vector2 input = context.ReadValue<Vector2>();
            if (input.sqrMagnitude > 0.001f)
            {
                _lastDirection = input.normalized;
            }
        }

        private void OnDodgeInput(InputAction.CallbackContext context)
        {
            if (!CanUse)
            {
                return;
            }
            // 只在按下时读取一次当前方向，避免同帧 Shift 比 Controller.Tick 更早而取得旧方向。
            Vector2 direction = _mode.PlayerController.MovementInputSource.ReadMovement();
            if (direction.sqrMagnitude > 0.001f)
            {
                _lastDirection = direction.normalized;
            }

            Send(PlayerSkillAction.Dodge, _lastDirection);
        }

        private void OnGrenadeInput(InputAction.CallbackContext context)
        {
            if (!CanUse || Mouse.current == null)
            {
                return;
            }

            Ray ray = aimCamera.ScreenPointToRay(Mouse.current.position.ReadValue());
            var plane = new Plane(Vector3.forward, _pawn.transform.position);
            if (plane.Raycast(ray, out float distance))
            {
                Send(PlayerSkillAction.ThrowGrenade, ray.GetPoint(distance));
            }
        }

        private UICommandGate Gate(PlayerSkillAction action) => action == PlayerSkillAction.Dodge ? _dodgeGate : _grenadeGate;

        private void Send(PlayerSkillAction action, Vector2 input)
        {
            EventBus.Instance.Trigger(new PlayerSkillCommand(this, Runtime,
                Gate(action).Issue(Runtime.Owner.Identity.Session, _mode.Phase), action, input));
        }

        private void OnCommand(PlayerSkillCommand command)
        {
            if (command.Target != this || !ReferenceEquals(command.Run, Runtime) || !CanUse ||
                !Gate(command.Action).TryAccept(command.Ticket, Runtime.Owner.Identity.Session, _mode.Phase))
            {
                return;
            }

            if (command.Action == PlayerSkillAction.Dodge)
            {
                if (Runtime.TryDodge())
                {
                    _dodgeDirection = command.PointOrDirection.normalized;
                    _dodgeDistanceLeft = (float)Runtime.Settings.DodgeDistance;
                }
            }
            else
            {
                // 右键专用于场景投掷；菜单/状态详情由 CanUse 的阶段与暂停校验拦截。
                // 不能把覆盖画面的透明 HUD Graphic 当作阻止投掷的条件。
                Vector2 origin = _pawn.transform.position;
                Vector2 point = origin + Vector2.ClampMagnitude(command.PointOrDirection - origin, (float)Runtime.Settings.GrenadeRange);
                Runtime.TryThrow(run => SpawnGrenade(run, origin, point));
            }
        }

        private bool SpawnGrenade(AbilityExecution run, Vector2 origin, Vector2 point)
        {
            if (!CanUse || _pool == null || _pool.CountActive >= Runtime.Settings.GrenadePoolCapacity)
            {
                return false;
            }

            var actor = _pool.Acquire(item =>
            {
                item.Initialize(this, _mode.CombatSession, Runtime.Settings, run.Definition, run.Attack, origin, point);
                _active.Add(item);
            });
            return actor != null;
        }

        /// <summary>只提供本次物理步的方向与速度；实际 Rigidbody 驱动仍属于原 PawnMovement。</summary>
        internal bool TryDodgeMovement(float deltaTime, out Vector3 direction, out float speed)
        {
            direction = Vector3.zero;
            speed = 0;
            if (!CanUse || !Runtime.IsDodging || deltaTime <= 0)
            {
                return false;
            }

            speed = (float)(Runtime.Settings.DodgeDistance / Runtime.DodgeDuration);
            float step = Mathf.Min(_dodgeDistanceLeft, speed * deltaTime);
            _dodgeDistanceLeft -= step;
            direction = _dodgeDirection * (step / (speed * deltaTime));
            return true;
        }

        private void OnRuntimeChanged()
        {
            bool dodging = Runtime?.IsDodging == true;
            if (dodging != _wasDodging)
            {
                _wasDodging = dodging;
                if (dodgeAfterimage != null)
                {
                    dodgeAfterimage.SetDodging(dodging);
                }
                // Ability 在战斗域中结束时立即停掉刚体，避免这一物理步保留已失去无敌的闪避速度。
                if (!dodging)
                {
                    _dodgeDistanceLeft = 0;
                    _pawn?.StopSimulation();
                }
            }
            Notify();
        }

        public void InvalidateInput()
        {
            _dodgeGate.Invalidate();
            _grenadeGate.Invalidate();
        }

        private void Notify()
        {
            if (EventBus.HasInstance)
            {
                EventBus.Instance.Trigger(new PlayerSkillsChanged(this));
            }
        }

        internal void Unregister(AFragmentationGrenadeActor actor) => _active.Remove(actor);

        protected override void OnActorStop(ActorComponentStopReason reason)
        {
            InvalidateInput();
            _subscriptions?.Dispose();
            _subscriptions = null;
            _dodgeInput?.Dispose();
            _grenadeInput?.Dispose();
            _dodgeInput = _grenadeInput = null;
            if (_movementInput != null)
            {
                _movementInput.performed -= OnMovement;
            }

            _movementInput = null;
            if (dodgeAfterimage != null)
            {
                dodgeAfterimage.EndRun();
            }

            if (Runtime != null)
            {
                Runtime.Changed -= OnRuntimeChanged;
                Runtime.Dispose();
                Runtime = null;
            }
            foreach (var actor in _active.ToArray())
            {
                if (actor != null && !actor.IsRetiring)
                {
                    actor.Despawn();
                }
            }

            _active.Clear();
            if (_pawn != null)
            {
                _pawn.BindSkills(null);
                _pawn.StopSimulation();
            }
            _pawn = null;
            _mode = null;
            _wasDodging = false;
            _dodgeDistanceLeft = 0;
            _dodgeDirection = Vector2.zero;
            Notify();
        }

        private void DisposePool()
        {
            _pool?.Dispose();
            _pool = null;
            if (_poolRoot != null)
            {
                Destroy(_poolRoot.gameObject);
            }

            _poolRoot = _factory = null;
        }

        // Stop 先令在场手雷退休，仍经 World 的安全边界归还；实体回收或销毁时再释放库存。
        protected override void OnActorPoolRelease() => DisposePool();

        protected override void OnActorDestroyed() => DisposePool();
    }
}
