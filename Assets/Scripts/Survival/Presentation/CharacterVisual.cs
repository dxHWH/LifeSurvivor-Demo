using System;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;
using UnityEngine.Rendering;

namespace LifeSurvivor
{
    /// <summary>
    /// 怪物显示的唯一调度者：Boss 技能阶段 > 远程武器阶段 > 已命中的短攻击 > 待机/移动。
    /// 使用本局战斗时间，所有动作只写显示子物体；不提交技能、移动输入或伤害。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CharacterVisual : ActorComponent, IEnemyAttackPresentation, IProjectilePresentation
    {
        protected override int InitializationOrder => -80;

        [SerializeField]
        private CharacterAnimationSet animations;
        [SerializeField]
        private SpriteRenderer display;
        [SerializeField]
        private Color tint = Color.white;
        [SerializeField]
        private EnemyAttackVisualDefinition attacks;
        [SerializeField]
        private EnemyAttackRig attackRig;
        [SerializeField]
        private SortingGroup sortingGroup;
        [SerializeField]
        private EnemyRangedVisualDefinition rangedVisual;
        [SerializeField]
        private SpriteRenderer rangedSpurt;
        private Rigidbody2D _body;
        private CombatantBehaviour _combat;
        private BossDash _dash;
        private BossSlam _slam;
        private CombatIdentity _birth;
        private bool _hasBirth;
        private bool _contactActive;
        private bool _firstContactFrame;
        private long _lastImpact;
        private long _lastShot;
        private double _shotAt;
        private Vector2 _shotDirection;
        // 朝向与是否移动分开保存。速度归零表示站定，不能等同于转向正面（向下）。
        private int _facing = 2;
        private int _contactDirection;
        private double _started;
        private double _contactStarted;
        private double _impactStarted = double.NegativeInfinity;

        protected override void OnActorInitialize()
        {
            // 初始菜单需要静态姿态；禁用的备用表现组件不能覆盖当前显示。
            if (enabled)
            {
                ResetEnemyPresentation();
            }
        }

        protected override void OnActorStart(ActorComponentContext context)
        {
            var run = CombatActorContext.Require(context, Owner);
            ResetEnemyPresentation();
            SyncBirth(run.Session.Runtime.Time);
        }

        protected override void OnActorStop(ActorComponentStopReason reason) => ResetEnemyPresentation();

        /// <summary>兼容已有新局入口；池激活、退休及出生身份变化都清掉上一轮的动作。</summary>
        public void ResetAnimation() => ResetEnemyPresentation();

        public void ResetEnemyPresentation()
        {
            _body = GetComponent<Rigidbody2D>();
            _combat = GetComponent<CombatantBehaviour>();
            _dash = GetComponent<BossDash>();
            _slam = GetComponent<BossSlam>();
            _hasBirth = _contactActive = _firstContactFrame = false;
            _lastImpact = 0;
            _lastShot = 0;
            _shotAt = 0;
            _shotDirection = Vector2.right;
            _facing = 2;
            _contactDirection = 4;
            _started = _combat != null && _combat.Session != null ? _combat.Session.Runtime.Time : 0;
            _contactStarted = 0;
            _impactStarted = double.NegativeInfinity;
            if (attackRig != null)
            {
                attackRig.Hide();
            }

            if (rangedSpurt != null)
            {
                rangedSpurt.enabled = false;
            }

            if (display != null)
            {
                display.enabled = true;
                display.flipX = false;
                ApplyFrame(0, 0);
            }
        }

        private void SyncBirth(double now)
        {
            if (_hasBirth && _birth.Equals(_combat.Target.Identity))
            {
                return;
            }

            ResetEnemyPresentation();
            _birth = _combat.Target.Identity;
            _hasBirth = true;
            _started = now;
        }

        public void OnContactImpact(EnemyContactImpact impact)
        {
            if (!IsRunning || attacks == null || _combat == null || !_combat.Target.IsAlive || _combat.Session == null ||
                !_combat.Session.CanFight || !impact.Source.Equals(_combat.Target.Identity))
            {
                return;
            }

            SyncBirth(impact.Time);
            if (impact.Sequence <= _lastImpact)
            {
                return;
            }

            _lastImpact = impact.Sequence;
            _impactStarted = impact.Time;
            // 预警和收招仍可能造成原有普通接触伤害，但其表现不能打断或旋转已锁方向的冲刺动作。
            if (impact.IsDash || HasDashPose(out _) || _slam != null && _slam.IsActive || ActiveRangedRun() != null)
            {
                return;
            }

            _contactDirection = impact.Direction.sqrMagnitude > 0.000001f ? Direction(impact.Direction) : _facing;
            _facing = _contactDirection;
            _contactStarted = impact.Time;
            _contactActive = _firstContactFrame = true;
        }

        private bool HasDashPose(out BossDash.Presentation state)
        {
            state = default;
            return _dash != null && _dash.TryGetPresentation(out state) && state.Source.Equals(_birth) && state.Phase != BossDash.DashPhase.Chase;
        }

        private AbilityExecution ActiveRangedRun()
        {
            if (rangedVisual == null || _combat == null || _combat.Weapon == null)
            {
                return null;
            }

            var run = _combat.Abilities?.Find(_combat.Weapon.Ability)?.Active;
            return run != null && run.IsActive ? run : null;
        }

        public void ResetCombatPresentation() => ResetEnemyPresentation();

        public Vector3 GetVisualMuzzle(Vector2 direction, double combatTime)
        {
            if (rangedVisual == null || display == null)
            {
                return transform.position;
            }

            return display.transform.TransformPoint(rangedVisual.Mouth(Direction(direction)));
        }

        public void OnProjectileReleased(ProjectileShot shot)
        {
            if (!IsRunning || rangedVisual == null || _combat == null || !_combat.Target.IsAlive || _combat.Weapon == null ||
                !shot.Source.Equals(_combat.Target.Identity) || shot.Weapon != _combat.Weapon.Instance)
            {
                return;
            }

            SyncBirth(shot.Time);
            if (shot.Execution <= _lastShot)
            {
                return;
            }

            _lastShot = shot.Execution;
            _shotAt = shot.Time;
            _shotDirection = shot.Direction;
            _facing = Direction(_shotDirection);
            _contactActive = _firstContactFrame = false;
        }

        private bool ShowRanged(double now)
        {
            var run = ActiveRangedRun();
            if (run == null)
            {
                return false;
            }

            bool preparing = !run.Committed;
            if (preparing && _combat.Session.TryGetTargetPosition(run.Target, out var position))
            {
                _facing = Direction((Vector2)(position - transform.position));
            }
            else if (_lastShot == run.Id)
            {
                _facing = Direction(_shotDirection);
            }
            // 只有真实成功通知才显示喷吐；前摇取消、目标离开射程或池已满都不会假装发出一弹。
            if (!preparing && _lastShot != run.Id)
            {
                return false;
            }

            float progress = Mathf.Clamp01((float)(preparing ?
                            (now - run.StartedAt) / Math.Max(0.001, run.Definition.WindupSeconds) :
                            (now - _shotAt) / Math.Max(0.001, run.Definition.RecoverySeconds)));
            _contactActive = _firstContactFrame = false;
            var frames = preparing ? rangedVisual.RightWindupFrames : rangedVisual.RightReleaseFrames;
            if (_facing == 4 && frames != null && frames.Length > 0)
            {
                if (attackRig != null)
                {
                    attackRig.Hide();
                }

                display.enabled = true;
                display.color = tint;
                display.sprite = frames[Mathf.Min(frames.Length - 1, (int)(progress * frames.Length))];
                return true; // 右向帧已有口部毒液，不再叠加同一个喷口效果。
            }
            if (attacks == null || attackRig == null || !attackRig.ShowSpit(attacks, _facing, preparing, progress, rangedVisual.EmissionFraction, tint))
            {
                return false;
            }

            display.enabled = false;
            if (!preparing && progress < rangedVisual.EmissionFraction && rangedSpurt != null)
            {
                rangedSpurt.sprite = rangedVisual.Spurt;
                rangedSpurt.enabled = rangedSpurt.sprite != null;
                rangedSpurt.transform.position = attackRig.MouthPosition(rangedVisual.Mouth(_facing));
                rangedSpurt.transform.right = _shotDirection;
                rangedSpurt.transform.localScale = Vector3.one * rangedVisual.SpurtScale;
                rangedSpurt.color = tint;
                rangedSpurt.sortingOrder = _facing == 1 ? -2 : 4;
            }
            return true;
        }

        private void LateUpdate()
        {
            if (display == null || animations == null)
            {
                return;
            }

            int order = Mathf.Clamp(Mathf.RoundToInt(-display.transform.position.y * 100), -29000, 29000);
            if (sortingGroup != null)
            {
                sortingGroup.sortingOrder = order;
                display.sortingOrder = 0;
            }
            else
            {
                display.sortingOrder = order;
            }

            if (!IsRunning || _combat == null || !_combat.Target.IsAlive || _combat.Session == null || Owner == null || Owner.IsRetiring)
            {
                if (_hasBirth || _contactActive)
                {
                    ResetEnemyPresentation();
                }

                return;
            }
            double now = _combat.Session.Runtime.Time;
            SyncBirth(now);
            if (!_combat.Session.CanFight)
            {
                return; // 暂停/升级冻结当前姿态，不使用真实时间或额外 Timer。
            }

            if (rangedSpurt != null)
            {
                rangedSpurt.enabled = false;
            }

            if (_slam != null && _slam.TryGetPresentation(out var slam) && slam.Source.Equals(_birth))
            {
                _contactActive = _firstContactFrame = false;
                _facing = 2;
                if (attackRig != null)
                {
                    attackRig.Hide();
                }

                display.enabled = true;
                display.color = tint;
                display.sprite = _slam.Visual.Show(slam);
                return;
            }
            if (attacks != null && attackRig != null && HasDashPose(out var dash))
            {
                _contactActive = _firstContactFrame = false;
                _facing = Direction(dash.Direction);
                float impact = 1 - Mathf.Clamp01((float)((now - _impactStarted) / Math.Max(0.01, attacks.ContactSeconds)));
                if (attackRig.ShowDash(attacks, _facing, dash, now, impact, tint))
                {
                    display.enabled = false;
                    return;
                }
            }
            if (ShowRanged(now))
            {
                return;
            }

            if (_contactActive && attacks != null)
            {
                // 至少显示一次出手帧；低帧率下不把命中帧直接跳过，也不延长任何战斗状态。
                float progress = _firstContactFrame ? 0 : Mathf.Clamp01((float)((now - _contactStarted) / Math.Max(0.01, attacks.ContactSeconds)));
                _firstContactFrame = false;
                if (progress < 1 && ShowContact(progress))
                {
                    return;
                }

                _contactActive = false;
            }
            ShowLocomotion(now);
        }

        private bool ShowContact(float progress)
        {
            var frames = attacks.RightContactFrames;
            if (_contactDirection == 4 && frames != null && frames.Length > 0)
            {
                if (attackRig != null)
                {
                    attackRig.Hide();
                }

                display.enabled = true;
                display.color = tint;
                display.sprite = frames[Mathf.Min(frames.Length - 1, (int)(progress * frames.Length))];
                return true;
            }
            if (attackRig != null && attackRig.ShowContact(attacks, _contactDirection, progress, tint))
            {
                display.enabled = false;
                return true;
            }
            return false;
        }

        private void ShowLocomotion(double now)
        {
            Vector2 velocity = _body != null ? _body.velocity : Vector2.zero;
            bool moving = velocity.sqrMagnitude >= 0.0004f;
            // 击退速度只表示强制位移，不能覆盖受击前的朝向；结束后再按正常移动转向。
            bool knockedBack = Owner is AEnemyPawn enemy && enemy.IsKnockedBack;
            if (moving && !knockedBack)
            {
                _facing = Direction(velocity);
            }
            // 走停、转向和攻击只切显示状态，不反复从第零帧开始；暂停仍由同一本局时钟冻结。
            double frameTime = Math.Max(0, now - _started) * animations.FramesPerSecond;
            if (!moving && _facing != 2 && attacks != null && attackRig != null)
            {
                // 现成 idle 图只有正面；其余方向用已有部件轻微呼吸，避免朝下跳变或冻结一张移动帧。
                int idleLength = Math.Max(1, animations.Idle?.Length ?? 0);
                float phase = (float)(frameTime % idleLength / idleLength) * Mathf.PI * 2;
                if (attackRig.ShowIdle(attacks, _facing, phase, tint))
                {
                    display.enabled = false;
                    return;
                }
            }
            if (attackRig != null)
            {
                attackRig.Hide();
            }

            display.enabled = true;
            // 只有朝下站定才使用原正面 idle；缺部件时也退回同朝向帧，不强行朝下。
            ApplyFrame(!moving && _facing == 2 ? 0 : _facing, (int)frameTime);
        }

        private static int Direction(Vector2 vector)
        {
            if (vector.sqrMagnitude < 0.000001f)
            {
                return 4;
            }

            return Mathf.Abs(vector.x) > Mathf.Abs(vector.y) ? (vector.x < 0 ? 3 : 4) : vector.y < 0 ? 2 : 1;
        }

        private void ApplyFrame(int direction, int frame)
        {
            if (animations == null || display == null)
            {
                return;
            }

            var frames = animations.Frames(direction);
            if (frames == null || frames.Length == 0)
            {
                return;
            }

            display.sprite = frames[Mathf.Max(0, frame) % frames.Length];
            display.color = tint;
        }
    }
}
