using System;
using System.Collections.Generic;
using UnityEngine;

namespace GamePlayArchitecture
{
    /// <summary>
    /// 场景中的统一 Actor 调度器，把 Unity 的更新阶段分发为 Tick、FixedTick 和 LateTick。
    /// 注册表立即记录成员变化，遍历列表只在阶段开始时整理，避免边遍历边增删造成遗漏或重复调用。
    /// LateTick 之后处理 Defer 队列，供对象池归还和依赖镜头最终位置的刷怪操作使用。
    /// </summary>
    public class World : MonoSingleton<World>
    {
        // 同一 Actor 停用再启用会得到新的注册代次。旧遍历项不能冒充这次激活继续 Tick。
        private readonly struct Registration
        {
            public readonly AActor Actor;
            public readonly ulong Generation;

            public Registration(AActor actor, ulong generation)
            {
                Actor = actor;
                Generation = generation;
            }
        }

        // 成员资格立即改变，实际遍历列表在阶段开始时更新；新的激活不继承旧列表项。
        private readonly Dictionary<AActor, ulong> _registrations = new Dictionary<AActor, ulong>();
        private readonly List<Registration> _actors = new List<Registration>();
        private readonly Queue<Registration> _pendingActors = new Queue<Registration>();
        // 此队列处理“安全执行时机”，不是计时器；延迟秒数由 TimerSystem 等调用方处理。
        private readonly Queue<Action> _deferred = new Queue<Action>();
        private ulong _nextGeneration;
        private bool _isShuttingDown;

        /// <summary>当前唯一的权威 GameMode，负责创建和注册本局状态。</summary>
        public AGameModeBase AuthorityGameMode
        {
            get;
            private set;
        }

        public AGameState GameState
        {
            get;
            set;
        }

        protected override void Awake()
        {
            base.Awake();
        }

        private void Update()
        {
            Dispatch(TickPhases.Update, Time.deltaTime);
        }

        // 每个渲染帧可能有零次、一次或多次物理步进，不能把 Update 与 FixedUpdate 理解为一一配对。
        private void FixedUpdate()
        {
            Dispatch(TickPhases.Fixed, Time.fixedDeltaTime);
        }

        private void LateUpdate()
        {
            Dispatch(TickPhases.Late, Time.deltaTime);
            // 先完成所有 Actor 的 LateTick，再处理生成/归还；摄像机跟随已经完成。
            FlushDeferred();
        }

        /// <summary>比较注册代次，而不只是比较对象引用，防止同帧停用再启用后的旧任务继续执行。</summary>
        private bool IsCurrent(Registration registration)
        {
            return registration.Actor != null &&
                _registrations.TryGetValue(registration.Actor, out ulong generation) &&
                generation == registration.Generation;
        }

        /// <summary>移除旧遍历项，接纳等待注册的 Actor，并在其首次调度前确保 BeginPlay 完成。</summary>
        private void FlushRegistrations()
        {
            int writeIndex = 0;
            for (int i = 0; i < _actors.Count; ++i)
            {
                var registration = _actors[i];
                if (IsCurrent(registration))
                {
                    _actors[writeIndex++] = registration;
                }
                else if (registration.Actor == null)
                {
                    // Unity 原生对象已销毁时，其托管引用仍可能作为字典键存在，需要主动移除。
                    _registrations.Remove(registration.Actor);
                }
            }
            if (writeIndex < _actors.Count)
            {
                _actors.RemoveRange(writeIndex, _actors.Count - writeIndex);
            }

            // BeginPlay 可能创建更多 Actor；只处理进入本阶段前已有的队列长度，新增的留到下个阶段。
            int pendingCount = _pendingActors.Count;
            for (int i = 0; i < pendingCount && !_isShuttingDown && _pendingActors.Count > 0; ++i)
            {
                var registration = _pendingActors.Dequeue();
                if (!IsCurrent(registration))
                {
                    if (registration.Actor == null)
                    {
                        _registrations.Remove(registration.Actor);
                    }

                    continue;
                }
                var actor = registration.Actor;
                if (!actor.isActiveAndEnabled || actor.IsRetiring)
                {
                    _registrations.Remove(actor);
                    continue;
                }

                _actors.Add(registration);
                try
                {
                    actor.EnsureBeginPlay();
                }
                catch (Exception exception)
                {
                    actor.IsTickEnabled = false;
                    Debug.LogException(exception, actor);
                    // 初始化失败的 Actor 不可安全复用；停止调度并交给退出流程清理。
                    try
                    {
                        actor.Despawn();
                    }
                    catch (Exception cleanupError)
                    {
                        Debug.LogException(cleanupError, actor);
                    }
                }
            }
        }

        /// <summary>按本阶段掩码调用已初始化且有效的 Actor；每次调用前重新检查成员资格和状态。</summary>
        private void Dispatch(TickPhases phase, float deltaTime)
        {
            if (_isShuttingDown)
            {
                return;
            }

            FlushRegistrations();
            for (int i = 0; i < _actors.Count; ++i)
            {
                var registration = _actors[i];
                if (!IsCurrent(registration))
                {
                    continue;
                }

                var actor = registration.Actor;
                if (!actor.HasBegunPlay || actor.HasFailedBeginPlay || !actor.isActiveAndEnabled || actor.IsRetiring ||
                    !actor.IsTickEnabled || (actor.EnabledTickPhases & phase) == 0)
                {
                    continue;
                }

                try
                {
                    switch (phase)
                    {
                        case TickPhases.Update:
                            actor.Tick(deltaTime);
                            break;
                        case TickPhases.Fixed:
                            actor.FixedTick(deltaTime);
                            break;
                        case TickPhases.Late:
                            actor.LateTick(deltaTime);
                            break;
                    }
                }
                catch (Exception exception)
                {
                    // 单个对象报错不应阻断其他 Actor，也不应让本帧待归还的池对象一直滞留。
                    Debug.LogException(exception, actor);
                }
            }
        }

        /// <summary>处理进入本次刷新时已有的延迟操作；执行过程中新增的操作留到下个 LateUpdate。</summary>
        private void FlushDeferred()
        {
            int count = _deferred.Count;
            for (int i = 0; i < count && !_isShuttingDown && _deferred.Count > 0; ++i)
            {
                try
                {
                    _deferred.Dequeue().Invoke();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception, this);
                }
            }
        }

        /// <summary>
        /// 在 LateTick 之后、Actor 和物理回调之外执行操作。
        /// 若在一个延迟操作中再次排队，新操作等待下个 LateUpdate，避免在同一轮无限展开。
        /// </summary>
        public static void Defer(Action action)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }
            // 场景销毁由拥有者直接 Dispose 池；不能仅为了保留旧场景的回调而创建一个新 World。
            if (!HasInstance)
            {
                return;
            }

            var world = Instance;
            if (world != null && !world._isShuttingDown)
            {
                world._deferred.Enqueue(action);
            }
        }

        /// <summary>记录激活对象并发放新注册代次；实际 BeginPlay 和加入遍历列表留到下个阶段。</summary>
        public static void RegisterAActor(AActor actor)
        {
            if (actor == null || !actor.isActiveAndEnabled || actor.IsRetiring)
            {
                return;
            }

            var world = Instance;
            if (world == null || world._isShuttingDown || world._registrations.ContainsKey(actor))
            {
                return;
            }

            ulong generation = ++world._nextGeneration;
            world._registrations.Add(actor, generation);
            world._pendingActors.Enqueue(new Registration(actor, generation));
        }

        /// <summary>立即使当前注册失效并停止模拟；即使旧列表项尚未移除，也不会再次调度它。</summary>
        public static void UnregisterAActor(AActor actor)
        {
            // 停用、销毁或卸载场景时不能创建替代 World。
            if (ReferenceEquals(actor, null) || !HasInstance)
            {
                return;
            }
            // 先注销成员资格，再清理持续物理状态，防止停止回调重入时又调度到旧注册。
            if (Instance._registrations.Remove(actor) && actor != null)
            {
                actor.StopSimulation();
            }
        }

        /// <summary>登记本局唯一 GameMode；已有另一个有效 GameMode 时拒绝覆盖。</summary>
        public static void RegisterGameMode(AGameModeBase gameMode)
        {
            if (gameMode == null)
            {
                return;
            }

            var world = Instance;
            if (world == null || world._isShuttingDown)
            {
                return;
            }

            if (world.AuthorityGameMode != null && world.AuthorityGameMode != gameMode)
            {
                Log.E("[World] Multiple GameModes registered; keeping the existing authority.");
                return;
            }
            world.AuthorityGameMode = gameMode;
            Log.N($"[World] Registered GameMode: {gameMode.GetType().Name}");
        }

        /// <summary>只有当前权威 GameMode 能替换 GameState，避免多个模式争用本局状态。</summary>
        public void RegisterGameState(AGameMode authority, AGameState newGameState)
        {
            if (newGameState == null)
            {
                return;
            }

            if (authority == null || authority != AuthorityGameMode)
            {
                Log.E("[World] Rejected GameState registration from a non-authoritative GameMode.");
                Destroy(newGameState.gameObject);
                return;
            }
            if (GameState != null && GameState != newGameState)
            {
                Destroy(GameState.gameObject);
            }

            GameState = newGameState;
            Log.N($"[World] Registered GameState: {newGameState.GetType().Name}");
        }

        public void UnRegisterGameState(AGameState oldGameState)
        {
            if (GameState == oldGameState)
            {
                GameState = null;
            }
        }

        /// <summary>销毁时终止调度并丢弃注册和延迟队列；池的实体资源仍由各自拥有者释放。</summary>
        protected override void OnDestroy()
        {
            _isShuttingDown = true;
            _registrations.Clear();
            _actors.Clear();
            _pendingActors.Clear();
            _deferred.Clear();
            base.OnDestroy();
        }
    }
}
