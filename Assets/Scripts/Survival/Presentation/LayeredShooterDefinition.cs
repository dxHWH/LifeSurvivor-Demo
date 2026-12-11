using System;
using UnityEngine;

namespace LifeSurvivor
{
    [Serializable]
    public sealed class ShooterDirection
    {
        public Sprite Body;
        public Sprite Arms;
        [Tooltip("相对于地面 Pivot 的枪口坐标，单位与 Sprite 的 PPU 一致。")]
        public Vector2 Muzzle;
        [Tooltip("原画枪管的朝向；与实际瞄准方向之间的夹角用于持枪层旋转。")]
        public Vector2 BarrelAxis = Vector2.right;
        [Tooltip("持枪层的局部位置修正；背向时抬高枪管，让枪口能从头部轮廓上方露出。")]
        public Vector2 GripOffset;
    }

    /// <summary>玩家分层表现配置。复用四向原图，不复制攻击间隔、伤害或成长数值。</summary>
    [CreateAssetMenu(menuName = "LifeSurvivor/Layered Shooter")]
    public sealed class LayeredShooterDefinition : ScriptableObject
    {
        public ShooterDirection Up;
        public ShooterDirection Down;
        public ShooterDirection Left;
        public ShooterDirection Right;
        [Min(0.01f)]
        public float NaturalShotDuration = 0.28f;
        [Range(0.1f, 0.95f)]
        public float IntervalFraction = 0.8f;
        [Range(0.05f, 0.5f)]
        public float FlashFraction = 0.24f;
        [Min(0)]
        public float ArmsRecoil = 0.0453125f;
        [Min(0)]
        public float BodyRecoil = 0.0078125f;
        [Min(0.01f)]
        public float MovementCycle = 0.4f;
        [Min(0)]
        public float MinimumAimHold = 0.3f;
        [Range(0, 75)]
        public float MaximumArmAngle = 65;
        public Vector2 Joint = new Vector2(0, 0.3359375f);

        public ShooterDirection Facing(int direction)
        {
            switch (direction)
            {
                case 1:
                    return Up;
                case 3:
                    return Left;
                case 4:
                    return Right;
                default:
                    return Down;
            }
        }

        /// <summary>攻速越快，恢复动作越短；只限制表现，不改变武器自己的冷却。</summary>
        public double ShotDuration(double interval, double referenceInterval)
        {
            double ratio = referenceInterval > 0 && !double.IsInfinity(referenceInterval) ? interval / referenceInterval : 1;
            double natural = Math.Max(0.01, NaturalShotDuration) * Math.Min(1, ratio);
            return Math.Max(0.0001, Math.Min(natural, interval * IntervalFraction));
        }
    }
}
