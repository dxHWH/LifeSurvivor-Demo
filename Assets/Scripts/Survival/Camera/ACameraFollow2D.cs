using GamePlayArchitecture;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 通过 World.LateTick 跟随玩家在画面上的 XY 位置，保持摄像机启动时的 Z 深度。
    /// 使用目标 Transform 上经过刚体插值的显示位置，减少物理帧与渲染帧频率不同造成的抖动。
    /// 本组件只处理镜头跟随，不承担玩家移动、碰撞或对局状态管理。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class ACameraFollow2D : AActor
    {
        // 通常拖入 Player 的 Transform；不直接读取 Rigidbody2D.position 作为跟随位置。
        [SerializeField, Tooltip("The player's Transform. Rigidbody2D interpolation is respected.")]
        private Transform target;
        // 世界坐标中的观察偏移，例如 (0, 1) 表示视线中心位于玩家上方一个单位。
        [SerializeField, Tooltip("World-space offset on the XY plane.")]
        private Vector2 offset;
        // 平滑时间越小，镜头越快贴近目标；设为 0 时本次更新直接到达目标位置。
        [SerializeField, Min(0f), Tooltip("Smoothing time in seconds. Zero follows immediately.")]
        private float smoothTime = 0.12f;
        // 首次 BeginPlay 时立即对准目标，避免开局从场景中保存的旧位置慢慢移过来。
        [SerializeField]
        private bool snapOnStart = true;

        // SmoothDamp 的跨帧状态；切换目标或暂停时清零，避免沿用之前的追赶趋势。
        private Vector2 _velocity;
        // 固定观察深度，不跟随玩家的 Z，也不在每帧重新采样摄像机的 Z。
        private float _depth;
        private Transform _previousTarget;

        /// <summary>当前配置的目标；目标存在不代表此刻一定满足跟随条件。</summary>
        public Transform Target => target;

        // 排除自身及摄像机子对象，避免“镜头移动带动目标，目标又反过来驱动镜头”的反馈。
        private bool CanFollow => target != null && target.gameObject.activeInHierarchy
            && target != transform && !target.IsChildOf(transform);

        private void Awake()
        {
            _depth = transform.position.z;
        }

        protected override void OnEnable()
        {
            _velocity = Vector2.zero;
            // 只注册 Late 阶段。不要再添加 Unity LateUpdate，否则会重复更新镜头。
            EnabledTickPhases = TickPhases.Late;
            base.OnEnable();
        }

        /// <summary>每个实例首次进入框架时调用；再次启用不会重新执行开局对准。</summary>
        public override void BeginPlay()
        {
            base.BeginPlay();
            if (snapOnStart)
            {
                SnapToTarget();
            }
        }

        /// <summary>在本帧其他常规更新之后追赶目标；时间为零时保持当前镜头位置。</summary>
        public override void LateTick(float deltaTime)
        {
            base.LateTick(deltaTime);
            // 同时覆盖运行时直接在 Inspector 中替换目标的情况。
            if (_previousTarget != target)
            {
                _previousTarget = target;
                _velocity = Vector2.zero;
            }

            if (!CanFollow || deltaTime <= 0f)
            {
                _velocity = Vector2.zero;
                return;
            }

            // Rigidbody2D.position 是物理模拟位置，Transform 才是插值后的显示位置。
            // 玩家与镜头使用同一份显示位置，画面中的相对运动才更稳定。
            Vector2 desired = (Vector2)target.position + offset;
            Vector2 position;
            if (smoothTime <= 0f)
            {
                position = desired;
                _velocity = Vector2.zero;
            }
            else
            {
                // 传入 World 提供的游戏时间步长；SmoothDamp 内部负责本次平滑推进。
                position = Vector2.SmoothDamp(transform.position, desired, ref _velocity,
                    smoothTime, Mathf.Infinity, deltaTime);
            }

            // 只更新 XY，始终保留 Awake 时记下的观察深度。
            transform.position = new Vector3(position.x, position.y, _depth);
        }

        /// <summary>运行时替换或重生玩家时重新绑定，并清除旧目标留下的平滑状态。</summary>
        /// <param name="newTarget">新的目标；传 null 后镜头保持当前位置。</param>
        /// <param name="snap">为 true 时立即对准；为 false 时从当前位置平滑追赶。</param>
        public void SetTarget(Transform newTarget, bool snap = true)
        {
            target = newTarget;
            _previousTarget = newTarget;
            _velocity = Vector2.zero;
            if (snap)
            {
                SnapToTarget();
            }
        }

        /// <summary>立即对准目标加偏移，不等待 LateTick；显式调用时不受暂停时间步长限制。</summary>
        public void SnapToTarget()
        {
            _velocity = Vector2.zero;
            if (!CanFollow)
            {
                return;
            }

            Vector2 position = (Vector2)target.position + offset;
            transform.position = new Vector3(position.x, position.y, _depth);
        }

        /// <summary>停用组件或关闭 Tick 时清除平滑速度，但不修改镜头当前坐标。</summary>
        public override void StopSimulation()
        {
            _velocity = Vector2.zero;
            base.StopSimulation();
        }
    }
}
