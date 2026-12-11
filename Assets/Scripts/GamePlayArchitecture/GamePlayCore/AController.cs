using UnityEngine;

namespace GamePlayArchitecture
{
    /// <summary>
    /// 玩家控制器和 AI 的共同基类：维护“谁控制哪个 Pawn”，并提供统一的移动意图入口。
    /// 控制关系必须双向一致，不能只修改一边引用；实际速度和物理运动仍由 Pawn 的移动组件执行。
    /// </summary>
    public class AController : AActor
    {
        /// <summary>当前控制的身体；只能通过 Possess / UnPossess 转移控制权。</summary>
        public APawn ControlledPawn
        {
            get;
            private set;
        }

        // 防止控制权变更回调中又发起新的变更，导致双方引用被交错覆盖。
        private bool _changingPossession;

        /// <summary>玩家输入和 AI 共用的提交权限；输入控制器还可检查输入源是否可用。</summary>
        public virtual bool CanSubmitMovement => isActiveAndEnabled && IsTickEnabled && !IsRetiring && Time.timeScale > 0f;

        /// <summary>只提交意图，不负责速度、deltaTime、Transform 或刚体的具体运动。</summary>
        public bool SubmitMovementInput(Vector3 worldDirection)
        {
            var pawn = ControlledPawn;
            if (pawn == null || pawn.Controller != this)
            {
                return false;
            }

            if (!CanSubmitMovement)
            {
                pawn.StopSimulation();
                return false;
            }
            return pawn.SetMovementInput(worldDirection);
        }

        /// <summary>
        /// 控制一个已激活、尚未退出玩法的 Pawn。先解除双方旧关系，再建立新关系并通知双方。
        /// 回调允许解绑，但不允许在同一次转移尚未完成时再次夺取控制权；后续转移可推迟执行。
        /// </summary>
        public void Possess(APawn pawnToPossess)
        {
            if (_changingPossession || IsRetiring || !isActiveAndEnabled ||
                pawnToPossess == null || !pawnToPossess.CanBePossessed ||
                ControlledPawn == pawnToPossess)
            {
                return;
            }

            _changingPossession = true;
            try
            {
                UnPossess();
                if (pawnToPossess.Controller != null)
                {
                    pawnToPossess.Controller.UnPossess();
                }

                // 解绑回调可能把任意一方归还对象池，因此通知返回后必须重新验证状态。
                if (IsRetiring || !isActiveAndEnabled || pawnToPossess == null ||
                    !pawnToPossess.CanBePossessed || pawnToPossess.Controller != null)
                {
                    return;
                }

                // 先同时写好双方引用，再停止旧运动并发出通知，回调读到的关系才是一致的。
                ControlledPawn = pawnToPossess;
                pawnToPossess.BindController(this);
                pawnToPossess.StopSimulation();
                pawnToPossess.NotifyPossessed(this);
                if (ControlledPawn == pawnToPossess && pawnToPossess.Controller == this)
                {
                    OnPossess(pawnToPossess);
                }
            }
            finally
            {
                _changingPossession = false;
            }
        }

        /// <summary>先清空双方控制关系、停止旧身体，再通知双方；回调可安全请求对象池归还。</summary>
        public void UnPossess()
        {
            APawn previousPawn = ControlledPawn;
            if (previousPawn == null)
            {
                return;
            }

            bool wasChanging = _changingPossession;
            _changingPossession = true;
            // 通知之前就把关系解除，避免 AEnemyPawn 与 AEnemyAIController 的成对回收相互递归解绑。
            ControlledPawn = null;
            bool ownedPawn = previousPawn.Controller == this;
            if (ownedPawn)
            {
                previousPawn.BindController(null);
            }

            try
            {
                if (ownedPawn)
                {
                    previousPawn.StopSimulation();
                    previousPawn.NotifyUnPossessed(this);
                }
            }
            finally
            {
                // 即使 Pawn 的通知抛异常，也要通知控制器并恢复重入标记。
                try
                {
                    OnUnPossess(previousPawn);
                }
                finally
                {
                    _changingPossession = wasChanging;
                }
            }
        }

        /// <summary>控制器停用、关闭 Tick 或权限失效时，连同身体的输入和速度一起停止。</summary>
        public override void StopSimulation()
        {
            ControlledPawn?.StopSimulation();
            base.StopSimulation();
        }

        // 退出玩法、完成归还、最终销毁都做解绑兜底，防止留下指向不可用控制器的 Pawn。
        protected override void OnRetire()
        {
            UnPossess();
            base.OnRetire();
        }

        protected override void OnPoolRelease()
        {
            UnPossess();
            base.OnPoolRelease();
        }

        protected override void OnDestroy()
        {
            UnPossess();
            base.OnDestroy();
        }

        protected virtual void OnPossess(APawn pawn)
        {
        }

        protected virtual void OnUnPossess(APawn pawn)
        {
        }
    }
}
