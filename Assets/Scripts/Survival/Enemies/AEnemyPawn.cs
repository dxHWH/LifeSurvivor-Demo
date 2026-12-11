using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    public enum EnemyKind
    {
        Normal,
        Elite,
        Boss
    }
    /// <summary>
    /// 敌人的身体和复用状态。追踪方向由 AEnemyAIController 决定，实际位移交给移动组件。
    /// 同一实例会被对象池多次借出，因此把每轮重置放在 OnPoolAcquire，而不是 BeginPlay。
    /// 生命和状态交给 CombatantBehaviour；死亡先通知掉落与计数，再请求一次 Despawn，不另算伤害。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody2D), typeof(Rigidbody2DPawnMovement))]
    public sealed class AEnemyPawn : APawn, ICombatDisplacementReceiver
    {
        [SerializeField]
        private EnemyKind kind;
        [Tooltip("仅带自动武器的远程敌人使用：进入最终射程的此比例后站定。")]
        [SerializeField, Range(0.1f, 1)]
        private float rangedStopFraction = 0.85f;
        [Tooltip("站定后，目标超过最终射程的此比例才重新追逐，避免在边界来回抖动。")]
        [SerializeField, Range(0.1f, 1)]
        private float rangedResumeFraction = 0.95f;

        public EnemyKind Kind => kind;

        public double RangedStopDistance => (_combat?.Weapon?.Range ?? 0) * Mathf.Clamp(rangedStopFraction, 0.1f, 1);

        public double RangedResumeDistance => (_combat?.Weapon?.Range ?? 0) * Mathf.Clamp(rangedResumeFraction, Mathf.Clamp(rangedStopFraction, 0.1f, 1), 1);

        public CombatantBehaviour Combat => _combat;

        public BossDash Dash
        {
            get;
            private set;
        }

        public BossSlam Slam
        {
            get;
            private set;
        }

        public event System.Action<AEnemyPawn> Retired;

        // 首次使用时缓存组件；Prefab 根对象和子对象的 Collider 都需要在退出玩法时关闭。
        private Rigidbody2D _body;
        private Collider2D[] _colliders;
        // 与 _colliders 一一对应。恢复原始启用状态，而不是把所有碰撞体一律打开。
        private bool[] _colliderStates;
        // 首次使用时保存默认配置，避免上次租用的速度、缩放或旋转污染下次生成。
        private bool _initiallySimulated;
        private float _initialSpeed;
        private Vector3 _initialScale;
        private Quaternion _initialRotation;
        private CombatantBehaviour _combat;
        // 仅属于本次租用：通知在退休前发出，释放时清空，不能带到下次出生。
        private System.Action<EnemyDeath> _deathReceiver;
        private string _dropTableId;
        private bool _deathReported;
        private Combatant _controlOwner;
        private bool _controlled;
        private long _knockbackHandle;
        private Vector2 _knockbackDirection;
        private float _knockbackSpeed;

        public bool Controlled => _controlled;

        /// <summary>读取原击退 Buff 句柄；表现层据此区分强制位移，不另存状态或计时。</summary>
        public bool IsKnockedBack => _knockbackHandle != 0;

        /// <summary>移动仍经 APawn，只追加本次生命有效和战斗未暂停的限制。</summary>
        public override bool CanMove => base.CanMove && _combat != null && _combat.Target.IsAlive && _combat.Session != null && _combat.Session.CanFight;

        /// <summary>刷怪器在 Acquire 配置委托中调用。完成生命初始化后才激活并交给 AI。</summary>
        public void InitializeCombat(ACombatSessionBehaviour session, System.Action<EnemyDeath> deathReceiver = null,
            int round = 1, double healthPerRound = 0, double damagePerRound = 0)
        {
            _combat = GetComponent<CombatantBehaviour>();
            if (_combat == null || GetComponent<EnemyContactAttack>() == null)
            {
                throw new System.InvalidOperationException("Enemy prefab needs CombatantBehaviour and EnemyContactAttack.");
            }

            Dash = GetComponent<BossDash>();
            Slam = GetComponent<BossSlam>();
            _combat.Died -= OnCombatDeath;
            _combat.Died += OnCombatDeath;
            // 在填满生命之前提交本次出生成长；使用最终值初始化，不修改 SO 或旧轮敌人。
            StartActorComponents(new SurvivalActorContext(_combat, session, entity =>
{
    string buff = session.Runtime.Catalog.Get<CharacterDefinition>(_combat.CharacterAsset.Data.Id).RoundScalingBuff;
    if (string.IsNullOrEmpty(buff))
    {
        if (round != 1)
        {
            throw new System.InvalidOperationException("Assign a round-scaling Buff for this character.");
        }

        return;
    }
    entity.Buffs.Apply(new BuffSpec(buff, entity.Capture(), new EffectExecution(), "round.spawn",
        parameters: new System.Collections.Generic.Dictionary<string, double>
        {
            ["HealthGrowth"] = (round - 1) * healthPerRound,
            ["DamageGrowth"] = (round - 1) * damagePerRound
        }));
}, dashDamageScale: 1 + (round - 1) * damagePerRound));
            _dropTableId = session.Runtime.Catalog.Get<CharacterDefinition>(_combat.CharacterAsset.Data.Id).DropTable;
            _deathReceiver = deathReceiver;
            BindControl();
        }

        private void BindControl()
        {
            UnbindControl();
            _controlOwner = _combat.Runtime;
            _controlOwner.Tags.Changed += RefreshControl;
            _controlOwner.Buffs.Changed += OnControlBuffChanged;
            RefreshControl();
        }

        private void OnControlBuffChanged(BuffChange change) => RefreshControl();

        private void RefreshControl()
        {
            bool controlled = _controlOwner != null && _controlOwner.IsAlive && _controlOwner.Tags.Has("State.Control");
            if (_knockbackHandle != 0 && (_controlOwner == null || !_controlOwner.Buffs.Contains(_knockbackHandle)))
            {
                _knockbackHandle = 0;
                _knockbackDirection = Vector2.zero;
                _knockbackSpeed = 0;
                StopSimulation();
            }
            bool entered = controlled && !_controlled;
            _controlled = controlled;
            if (entered)
            {
                StopSimulation();
                Dash?.InterruptControl();
            }
        }

        private void UnbindControl()
        {
            if (_controlOwner != null)
            {
                _controlOwner.Tags.Changed -= RefreshControl;
                _controlOwner.Buffs.Changed -= OnControlBuffChanged;
            }
            _controlOwner = null;
            _controlled = false;
            _knockbackHandle = 0;
            _knockbackDirection = Vector2.zero;
            _knockbackSpeed = 0;
        }

        public void BeginKnockback(long buffHandle, Vector2 direction, float speed)
        {
            if (_controlOwner == null || !_controlOwner.IsAlive || !_controlOwner.Buffs.Contains(buffHandle))
            {
                return;
            }

            _knockbackHandle = buffHandle;
            _knockbackDirection = direction;
            _knockbackSpeed = speed;
        }

        public override void FixedTick(float deltaTime)
        {
            if (!_controlled)
            {
                base.FixedTick(deltaTime);
                return;
            }
            // 控制只替换本次物理移动意图；期限仍由 Buff 管理，不直接移动 Transform 或另开计时器。
            float speed = Movement.MoveSpeed;
            try
            {
                Movement.MoveSpeed = _knockbackHandle != 0 ? _knockbackSpeed : 0;
                SetMovementInput(_knockbackHandle != 0 ? (Vector3)_knockbackDirection : Vector3.zero);
                base.FixedTick(deltaTime);
            }
            finally
            {
                Movement.MoveSpeed = speed;
            }
        }

        private void OnCombatDeath(DamageResult result)
        {
            if (IsRetiring || _deathReported || !result.Applied || !result.Killed)
            {
                return;
            }
            // 先锁定再通知，订阅者重入也不能重复掉落；通知失败仍需成对归还身体与 AI。
            _deathReported = true;
            var death = new EnemyDeath(result, transform.position, _dropTableId, kind);
            try
            {
                _deathReceiver?.Invoke(death);
            }
            finally
            {
                if (!IsRetiring)
                {
                    Despawn();
                }
            }
        }

        /// <summary>仅缓存一次组件和默认值，供借出、定位、退出玩法等入口共同使用。</summary>
        private void CacheDefaults()
        {
            // 池工厂返回非激活对象，首次 OnPoolAcquire 可能早于 Awake；不能依赖 Awake 缓存。
            if (_body != null)
            {
                return;
            }

            _body = GetComponent<Rigidbody2D>();
            _colliders = GetComponentsInChildren<Collider2D>(true);
            _colliderStates = new bool[_colliders.Length];
            for (int i = 0; i < _colliders.Length; i++)
            {
                _colliderStates[i] = _colliders[i].enabled;
            }

            _initiallySimulated = _body.simulated;
            _initialSpeed = Movement.MoveSpeed;
            _initialScale = transform.localScale;
            _initialRotation = transform.rotation;
        }

        /// <summary>每次借出时仍处于非激活状态，先恢复本体，再由刷怪器配置出生位置。</summary>
        protected override void OnPoolAcquire()
        {
            CacheDefaults();
            // APawn 的基类钩子清除旧输入和刚体速度，并恢复移动组件的初始启用状态。
            base.OnPoolAcquire();
            _deathReported = false;
            _deathReceiver = null;
            _dropTableId = null;
            UnbindControl();
            // AActor 已停止全部附属组件及战斗出生，这里只恢复身体默认值。
            Movement.MoveSpeed = _initialSpeed;
            transform.localScale = _initialScale;
            transform.rotation = _initialRotation;
            // Transform 与物理刚体分别同步，避免刚体保留上次租用的朝向。
            _body.rotation = _initialRotation.eulerAngles.z;
            _body.simulated = _initiallySimulated;
            for (int i = 0; i < _colliders.Length; i++)
            {
                if (_colliders[i] != null)
                {
                    _colliders[i].enabled = _colliderStates[i];
                }
            }
        }

        /// <summary>
        /// 设置世界坐标出生点。刷怪器在 Acquire 的配置回调中调用，此时对象还没有激活。
        /// 同时设置 Transform 和 Rigidbody2D，避免复用时显示或物理从旧位置开始。
        /// </summary>
        /// <param name="position">包含玩家所在平面 Z 值的世界坐标。</param>
        public void SetSpawnPosition(Vector3 position)
        {
            CacheDefaults();
            transform.position = position;
            _body.position = position;
        }

        /// <summary>立即退出玩法的钩子；此时对象可能尚未隐藏，不能继续参与物理或控制。</summary>
        protected override void OnRetire()
        {
            UnbindControl();
            CacheDefaults();
            // 真正归还要等 World 的延迟队列。先关闭碰撞和模拟，避免这段间隔继续挡住其他对象。
            foreach (Collider2D collider in _colliders)
            {
                if (collider != null)
                {
                    collider.enabled = false;
                }
            }

            _body.simulated = false;
            Retired?.Invoke(this);
            Retired = null;
            _deathReceiver = null;
            _dropTableId = null;
            if (_combat != null)
            {
                _combat.Died -= OnCombatDeath;
            }
            // 本次出生已由 AActor 停止，旧 Buff/碰撞票据不能跨安全归还边界继续工作。
            // APawn 会解除控制权；AEnemyAIController 收到解绑通知后也请求归还自己的池。
            base.OnRetire();
        }

        /// <summary>安全归还时再清一次引用；空闲实例不持有上一局的接收者。</summary>
        protected override void OnPoolRelease()
        {
            _deathReceiver = null;
            _dropTableId = null;
            base.OnPoolRelease();
        }

        /// <summary>控制器先被回收或主动解绑时，也归还敌人身体，防止留下无人控制的池对象。</summary>
        protected override void OnUnPossess(AController previousController)
        {
            base.OnUnPossess(previousController);
            // 解绑通知触发前双方引用已经清空；IsRetiring 防止“身体归还 → AI 归还”再次触发本体归还。
            if (IsPoolManaged && !IsRetiring)
            {
                Despawn();
            }
        }
    }
}
