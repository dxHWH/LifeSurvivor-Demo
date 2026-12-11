using System;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;
using UnityEngine.Rendering;

namespace LifeSurvivor
{
    /// <summary>
    /// 四向身体与持枪层独立表现。位移始终由 Pawn 执行，发射始终由战斗系统执行。
    /// 动作进度以战斗时间积分，攻速变化保留当前进度；一次成功投递只触发一次后坐。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LayeredShooterVisual : ActorComponent, IProjectilePresentation
    {
        protected override int InitializationOrder => -80;

        [SerializeField]
        private LayeredShooterDefinition definition;
        [SerializeField]
        private Transform ground;
        [SerializeField]
        private Transform bodyJoint;
        [SerializeField]
        private Transform armsJoint;
        [SerializeField]
        private SpriteRenderer bodyDisplay;
        [SerializeField]
        private SpriteRenderer armsDisplay;
        [SerializeField]
        private SortingGroup sortingGroup;
        [SerializeField]
        private MeshRenderer muzzleFlash;
        private Rigidbody2D _body;
        private CombatantBehaviour _combat;
        private CombatIdentity _birth;
        private bool _hasBirth;
        private bool _forceFlashFrame;
        private bool _mirrored;
        private long _lastExecution;
        private long _lastWeapon;
        private int _facing = 2;
        private Vector2 _aim = new Vector2(0.84f, -0.54f);
        private double _progress = 1;
        private double _sampledAt;
        private double _duration = 0.28;
        private double _aimUntil;
        private double _referenceInterval;

        public double ShotProgress => _progress;

        public double ShotDuration => _duration;

        private bool Ready => definition != null && ground != null && bodyJoint != null && armsJoint != null &&
            bodyDisplay != null && armsDisplay != null && sortingGroup != null && muzzleFlash != null;

        protected override void OnActorInitialize()
        {
            _body = GetComponent<Rigidbody2D>();
            _combat = GetComponent<CombatantBehaviour>();
            if (enabled)
            {
                ResetCombatPresentation();
            }
        }

        protected override void OnActorStart(ActorComponentContext context)
        {
            var run = CombatActorContext.Require(context, Owner);
            ResetCombatPresentation();
            SyncBirth(run.Session.Runtime.Time);
        }

        public void ResetCombatPresentation()
        {
            _hasBirth = false;
            _lastExecution = _lastWeapon = 0;
            _progress = 1;
            _sampledAt = _aimUntil = 0;
            _referenceInterval = 0;
            _forceFlashFrame = false;
            _mirrored = false;
            _facing = 2;
            _aim = new Vector2(0.84f, -0.54f);
            if (Ready)
            {
                _duration = Math.Max(0.01, definition.NaturalShotDuration);
                Pose(0, Vector2.zero, false);
            }
            if (muzzleFlash != null)
            {
                muzzleFlash.enabled = false;
            }
        }

        protected override void OnActorStop(ActorComponentStopReason reason) => ResetCombatPresentation();

        private void SyncBirth(double now)
        {
            if (_combat == null || !_combat.Target.IsAlive)
            {
                return;
            }

            if (_hasBirth && _birth.Equals(_combat.Target.Identity))
            {
                return;
            }

            ResetCombatPresentation();
            _birth = _combat.Target.Identity;
            _hasBirth = true;
            _sampledAt = now;
        }

        private void LateUpdate()
        {
            if (!Ready)
            {
                return;
            }

            sortingGroup.sortingOrder = Mathf.Clamp(Mathf.RoundToInt(-ground.position.y * 100), -29000, 29000);
            if (!IsRunning || _combat == null || !_combat.Target.IsAlive || _combat.Session == null || Owner == null || Owner.IsRetiring)
            {
                if (_hasBirth)
                {
                    ResetCombatPresentation();
                }

                return;
            }
            double now = _combat.Session.Runtime.Time;
            SyncBirth(now);
            if (!_combat.Session.CanFight)
            {
                return; // 暂停保留姿态和闪光，不以真实时间继续恢复。
            }

            Advance(now);
            Vector2 velocity = _body != null ? _body.velocity : Vector2.zero;
            if (now > _aimUntil && velocity.sqrMagnitude > 0.0004f)
            {
                _facing = Direction(velocity);
                _mirrored = false;
                _aim = definition.Facing(_facing).BarrelAxis.normalized;
            }
            Pose(now, velocity, _forceFlashFrame);
            _forceFlashFrame = false;
        }

        private void Advance(double now)
        {
            // 先用旧时长结算已经走过的进度，再更新时长；暂停中的升级不会倒退或重播后坐。
            _progress = Math.Min(1, _progress + Math.Max(0, now - _sampledAt) / _duration);
            _sampledAt = now;
            double frequency = _combat?.Weapon?.Frequency ?? 0;
            // 参考间隔只在本次出生首次获得有效武器时取一次；不在 SO 再存一份玩法攻速。
            if (_referenceInterval <= 0 && frequency > 0)
            {
                _referenceInterval = 1 / frequency;
            }

            _duration = definition.ShotDuration(frequency > 0 ? 1 / frequency : double.PositiveInfinity, _referenceInterval);
        }

        public Vector3 GetVisualMuzzle(Vector2 direction, double combatTime)
        {
            if (!IsRunning || !isActiveAndEnabled || !Ready)
            {
                return transform.position;
            }

            SyncBirth(combatTime);
            Advance(combatTime);
            SetAim(direction);
            Pose(combatTime, _body != null ? _body.velocity : Vector2.zero, false, true);
            return MuzzlePosition();
        }

        public void OnProjectileReleased(ProjectileShot shot)
        {
            if (!IsRunning || !isActiveAndEnabled || !Ready || _combat == null || !_combat.Target.IsAlive || !shot.Source.Equals(_combat.Target.Identity))
            {
                return;
            }

            SyncBirth(shot.Time);
            if (_lastExecution == shot.Execution && _lastWeapon == shot.Weapon)
            {
                return;
            }

            _lastExecution = shot.Execution;
            _lastWeapon = shot.Weapon;
            if (_referenceInterval <= 0 && !double.IsInfinity(shot.Interval))
            {
                _referenceInterval = shot.Interval;
            }

            _progress = 0;
            _sampledAt = shot.Time;
            _duration = definition.ShotDuration(shot.Interval, _referenceInterval);
            double hold = double.IsInfinity(shot.Interval) ? definition.MinimumAimHold : shot.Interval * 1.25;
            _aimUntil = shot.Time + Math.Max(definition.MinimumAimHold, hold);
            SetAim(shot.Direction);
            _forceFlashFrame = true;
            // 不排队旧动作；极短攻击间隔也至少显示一个实际渲染帧的枪口闪光。
            Pose(shot.Time, _body != null ? _body.velocity : Vector2.zero, true);
        }

        private void SetAim(Vector2 direction)
        {
            if (direction.sqrMagnitude < 0.000001f)
            {
                direction = Vector2.right;
            }

            _aim = direction.normalized;
            _facing = Direction(_aim);
            // 正背面原画的枪管偏向右侧；朝左半区射击时同时镜像身体与持枪层，避免整臂旋转超过直角。
            _mirrored = (_facing == 1 || _facing == 2) && _aim.x < -0.05f;
        }

        private static int Direction(Vector2 direction)
            => Mathf.Abs(direction.x) > Mathf.Abs(direction.y) ? (direction.x < 0 ? 3 : 4) : direction.y < 0 ? 2 : 1;

        private void Pose(double now, Vector2 velocity, bool forceFlash, bool preparingShot = false)
        {
            var pose = definition.Facing(_facing);
            bodyDisplay.sprite = pose.Body;
            armsDisplay.sprite = pose.Arms;
            bodyDisplay.flipX = armsDisplay.flipX = _mirrored;
            bool moving = velocity.sqrMagnitude > 0.0004f;
            float phase = (float)(now * Math.PI * 2 / (moving ? definition.MovementCycle : 1.6));
            float wave = Mathf.Sin(phase);
            float bob = moving ? (1.5f + 2.4f * wave) / 128 : 1.2f * wave / 128;
            float lean = moving ? -Mathf.Clamp(velocity.x, -1, 1) * 2.2f - 0.7f * Mathf.Sin(phase + 0.5f) : -0.25f * wave;
            float recoil = Recoil((float)_progress);
            Vector2 recoilDirection = _aim.normalized;
            bodyJoint.localPosition = (Vector3)(definition.Joint + Vector2.up * bob - recoilDirection * (definition.BodyRecoil * recoil));
            bodyJoint.localRotation = Quaternion.Euler(0, 0, lean);
            bodyJoint.localScale = new Vector3(1 + wave * 0.007f, 1 - wave * 0.012f, 1);
            Vector2 axis = pose.BarrelAxis;
            if (_mirrored)
            {
                axis.x = -axis.x;
            }

            float aimAngle = Mathf.Clamp(Vector2.SignedAngle(axis, _aim), -definition.MaximumArmAngle, definition.MaximumArmAngle);
            armsJoint.localPosition = (Vector3)(definition.Joint + pose.GripOffset + Vector2.up * (bob + Mathf.Sin(phase + 0.8f) / 128) - recoilDirection * (definition.ArmsRecoil * recoil));
            armsJoint.localRotation = Quaternion.Euler(0, 0, aimAngle + (preparingShot || now <= _aimUntil ? 0 : lean) + (_aim.x < 0 ? -2.8f : 2.8f) * recoil);
            armsJoint.localScale = Vector3.one;
            bodyDisplay.transform.localPosition = armsDisplay.transform.localPosition = -(Vector3)definition.Joint;
            bodyDisplay.sortingOrder = 2;
            armsDisplay.sortingOrder = _facing == 1 ? 0 : 3;
            muzzleFlash.sortingOrder = _facing == 1 ? 1 : 4;
            muzzleFlash.enabled = forceFlash || _progress < definition.FlashFraction;
            if (muzzleFlash.enabled)
            {
                muzzleFlash.transform.position = MuzzlePosition();
                muzzleFlash.transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(_aim.y, _aim.x) * Mathf.Rad2Deg);
                float size = forceFlash ? 1 : Mathf.Lerp(1, 0.45f, (float)(_progress / definition.FlashFraction));
                muzzleFlash.transform.localScale = Vector3.one * size;
            }
        }

        private Vector3 MuzzlePosition()
        {
            Vector2 muzzle = definition.Facing(_facing).Muzzle;
            if (_mirrored)
            {
                muzzle.x = -muzzle.x;
            }

            return armsJoint.TransformPoint(muzzle - definition.Joint);
        }

        private static float Recoil(float progress)
        {
            // 快速后坐、缓慢归位，末段轻微回弹；曲线使用归一化进度，因此攻速改变只影响速度。
            if (progress < 0.7f)
            {
                return Mathf.Pow(1 - progress / 0.7f, 2);
            }

            return -0.04f * Mathf.Sin((progress - 0.7f) / 0.3f * Mathf.PI);
        }
    }
}
