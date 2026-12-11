using GamePlayArchitecture;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 最小直线追踪 AI：在 World.Tick 中计算目标方向，经 AController 提交给敌人 Pawn。
    /// 与玩家共用 Pawn 和 Rigidbody2DPawnMovement 的移动链路，不直接修改 Transform。
    /// 本类由独立的 ActorPool 复用，每次借出都必须重新绑定追踪目标和对局状态。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AEnemyAIController : AController
    {
        // 当前租用对应的玩家与比赛状态；归还时清空，不能把上局或上次租用的目标带入下一次。
        private APawn _target;
        private AGameState _gameState;
        // 世界单位。进入这个距离后提交零方向；它不是攻击距离，也不负责伤害判定。
        private float _stoppingDistance;
        private bool _rangedHolding;

        /// <summary>当前追踪对象，便于其他玩法或诊断读取。</summary>
        public APawn Target => _target;

        /// <summary>
        /// 先保留基类对启用、Tick、退出玩法和暂停的检查，再检查目标与比赛。
        /// Pawn 在实际物理移动前也会读取该权限，因此不能只在 AI.Tick 中判断一次。
        /// </summary>
        public override bool CanSubmitMovement => base.CanSubmitMovement
            && _target != null && _target.CanBePossessed
            && _gameState != null && _gameState.MatchState == AGameState.EMatchState.InProgress;

        /// <summary>填写本次追踪参数；正常由刷怪器在控制器激活及 Possess 之前调用。</summary>
        /// <param name="target">追踪的玩家本体；为空或失效时停止提交移动。</param>
        /// <param name="gameState">只有 InProgress 状态允许追踪。</param>
        /// <param name="stoppingDistance">中心点之间的停止距离，负值按零处理。</param>
        public void Configure(APawn target, AGameState gameState, float stoppingDistance)
        {
            _target = target;
            _gameState = gameState;
            _stoppingDistance = Mathf.Max(0f, stoppingDistance);
        }

        /// <summary>更新本次移动意图；速度和物理时间步长仍由移动执行器负责。</summary>
        public override void Tick(float deltaTime)
        {
            base.Tick(deltaTime);
            if (!CanSubmitMovement || ControlledPawn == null || deltaTime <= 0f)
            {
                // 只 return 会留下上一帧的方向或刚体速度，必须显式停止本体模拟。
                StopSimulation();
                return;
            }

            // 只取 XY；比较平方距离避免为距离判断开平方。
            // 归一化后无论离目标多远都按 MoveSpeed 移动，不把距离当速度倍率。
            Vector2 direction = _target.transform.position - ControlledPawn.transform.position;
            // 已开始的冲撞不能被砸地中断；空闲时近身优先砸地，其余时机仍可冲撞。
            // 两种技能只覆盖移动意图，继续使用原 Controller、Pawn 和刚体链路。
            if (ControlledPawn is AEnemyPawn enemy)
            {
                if (enemy.Controlled)
                {
                    SubmitMovementInput(Vector3.zero);
                    return;
                }
                if (enemy.Dash != null && enemy.Dash.Phase != BossDash.DashPhase.Chase && enemy.Dash.TryGetMovement(_target, out Vector3 activeDash))
                {
                    SubmitMovementInput(activeDash);
                    return;
                }
                if (enemy.Slam != null && enemy.Slam.TryGetMovement(_target, out Vector3 slamInput))
                {
                    SubmitMovementInput(slamInput);
                    return;
                }
                if (enemy.Dash != null && enemy.Dash.TryGetMovement(_target, out Vector3 dashInput))
                {
                    SubmitMovementInput(dashInput);
                    return;
                }
            }
            if (ControlledPawn is AEnemyPawn ranged && ranged.Combat != null && ranged.Combat.Weapon != null)
            {
                // 自动武器仍由 CombatSession 尝试释放。这里只决定移动，不能另发弹或另算攻击冷却。
                var run = ranged.Combat.Abilities?.Find(ranged.Combat.Weapon.Ability)?.Active;
                if (run != null && run.IsActive)
                {
                    SubmitMovementInput(Vector3.zero);
                    return;
                }
                double holdDistance = _rangedHolding ? ranged.RangedResumeDistance : ranged.RangedStopDistance;
                _rangedHolding = direction.sqrMagnitude <= holdDistance * holdDistance;
                SubmitMovementInput(_rangedHolding ? Vector3.zero : (Vector3)direction.normalized);
                return;
            }
            SubmitMovementInput(direction.sqrMagnitude > _stoppingDistance * _stoppingDistance
                ? (Vector3)direction.normalized : Vector3.zero);
        }

        /// <summary>先清理旧租用的数据；Acquire 后续的配置回调再填入本轮目标。</summary>
        protected override void OnPoolAcquire()
        {
            base.OnPoolAcquire();
            ClearTarget();
            EnabledTickPhases = TickPhases.Update;
        }

        /// <summary>身体退出玩法或主动解绑时同步归还 AI，保持两个池的租用成对结束。</summary>
        protected override void OnUnPossess(APawn pawn)
        {
            base.OnUnPossess(pawn);
            ClearTarget();
            // AI 自己先开始归还时 IsRetiring 已为 true，不再递归提交同一次归还。
            if (IsPoolManaged && !IsRetiring)
            {
                Despawn();
            }
        }

        /// <summary>安全边界完成归还后的兜底清理；此时组件已经处于非激活状态。</summary>
        protected override void OnPoolRelease()
        {
            base.OnPoolRelease();
            ClearTarget();
        }

        private void ClearTarget()
        {
            _target = null;
            _gameState = null;
            _stoppingDistance = 0f;
            _rangedHolding = false;
        }
    }
}
