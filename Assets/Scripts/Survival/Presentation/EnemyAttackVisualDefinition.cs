using System;
using UnityEngine;

namespace LifeSurvivor
{
    [Serializable]
    public sealed class EnemyAttackDirection
    {
        public Sprite Body;
        public Sprite NearArm;
        public Sprite FarArm;
        [Tooltip("部件原图的肩点，换算为地面 Pivot 局部坐标。")]
        public Vector2 NearShoulder;
        [Tooltip("部件原图的肩点，换算为地面 Pivot 局部坐标。")]
        public Vector2 FarShoulder;
        public float NearRestAngle;
        public float FarRestAngle;
        [Tooltip("相对休息姿态的出手角度，只旋转显示部件。")]
        public float NearStrikeAngle;
        [Tooltip("相对休息姿态的出手角度，只旋转显示部件。")]
        public float FarStrikeAngle;

        public bool IsComplete => Body != null && NearArm != null && FarArm != null;
    }

    /// <summary>
    /// 怪物攻击的纯美术参数。右向引用现有攻击图的出手/收招段，其余方向使用已对齐的身体和双臂。
    /// ContactSeconds 是已命中后的表现时长，不是攻击间隔；本资产不进入技能或伤害计算。
    /// </summary>
    [CreateAssetMenu(menuName = "LifeSurvivor/Enemy Attack Visual")]
    public sealed class EnemyAttackVisualDefinition : ScriptableObject
    {
        [Min(0.01f)]
        public float ContactSeconds = 0.26f;
        public Sprite[] RightContactFrames;
        public EnemyAttackDirection Up;
        public EnemyAttackDirection Down;
        public EnemyAttackDirection Left;
        public EnemyAttackDirection Right;
        public float ContactReach = 0.055f;
        public float ContactLean = 6;
        public float ArmReach = 0.025f;
        public float ArmStretch = 0.08f;
        public Vector2 ShadowScale = Vector2.one;

        public EnemyAttackDirection Facing(int direction)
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
    }
}
