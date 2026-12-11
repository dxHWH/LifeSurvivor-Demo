using System;
using UnityEngine;

namespace GamePlayArchitecture
{
    /// <summary>
    /// 附属于同一 GameObject 上唯一 Actor 的玩法组件。Actor 在 BeginPlay/首次借出时绑定并初始化，
    /// 在具备出生数据后开始，在退休、停用或对局结束时停止，在安全归还及销毁时释放资源。
    /// 子类使用下方钩子，不另写 Awake/OnEnable/OnDisable/OnDestroy，也不自行启动生命周期。
    /// </summary>
    public abstract class ActorComponent : MonoBehaviour, IActorComponentLifecycle
    {
        public AActor Owner
        {
            get;
            private set;
        }

        public bool IsRunning => Owner != null && Owner.IsActorComponentRunning(this);

        /// <summary>先初始化依赖，再初始化使用方；停止与释放采用相反顺序。</summary>
        protected virtual int InitializationOrder => 0;

        /// <summary>提供出生等基础状态的组件一旦停用，所有依赖它的组件都必须先停止。</summary>
        protected virtual bool StopsActorContextWhenDisabled => false;

        internal void AttachOwner(AActor owner)
        {
            if (owner == null || owner.gameObject != gameObject)
            {
                throw new InvalidOperationException("ActorComponent 必须挂在所属 Actor 的同一 GameObject 上。");
            }

            if (Owner != null && Owner != owner)
            {
                throw new InvalidOperationException("ActorComponent 不能更换所属 Actor。");
            }

            Owner = owner;
        }

        int IActorComponentLifecycle.InitializationOrder => InitializationOrder;

        // 池配置在 GameObject 激活前执行，此处只检查组件开关，不能使用 isActiveAndEnabled。
        bool IActorComponentLifecycle.CanStart => this != null && enabled;

        void IActorComponentLifecycle.Initialize() => OnActorInitialize();

        void IActorComponentLifecycle.Start(ActorComponentContext context) => OnActorStart(context);

        void IActorComponentLifecycle.Stop(ActorComponentStopReason reason) => OnActorStop(reason);

        void IActorComponentLifecycle.PoolAcquire() => OnActorPoolAcquire();

        void IActorComponentLifecycle.PoolRelease() => OnActorPoolRelease();

        void IActorComponentLifecycle.Destroy() => OnActorDestroyed();

        protected virtual void OnActorInitialize()
        {
        }

        protected abstract void OnActorStart(ActorComponentContext context);

        protected abstract void OnActorStop(ActorComponentStopReason reason);

        protected virtual void OnActorPoolAcquire()
        {
        }

        protected virtual void OnActorPoolRelease()
        {
        }

        protected virtual void OnActorDestroyed()
        {
        }

        protected void OnDisable()
        {
            if (Owner == null)
            {
                return;
            }
            // Unity 不保证各组件 OnDisable 顺序。身体先停用时让 Actor 按依赖逆序统一停止。
            if (!Owner.isActiveAndEnabled || Owner.IsRetiring || StopsActorContextWhenDisabled)
            {
                Owner.StopActorComponents(ActorComponentStopReason.Disabled);
            }
            else
            {
                Owner.StopActorComponent(this);
            }
        }

        protected void OnDestroy()
        {
            if (Owner == null)
            {
                return;
            }

            if (StopsActorContextWhenDisabled)
            {
                Owner.StopActorComponents(ActorComponentStopReason.Destroyed);
            }

            Owner.DestroyActorComponent(this);
        }
    }
}
