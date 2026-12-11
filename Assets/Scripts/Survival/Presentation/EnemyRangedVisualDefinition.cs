using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>喷吐的现成帧和口部锚点；阶段时长读取技能，不能用这些显示字段触发发弹或伤害。</summary>
    [CreateAssetMenu(menuName = "LifeSurvivor/Enemy Ranged Visual")]
    public sealed class EnemyRangedVisualDefinition : ScriptableObject
    {
        public Sprite[] RightWindupFrames;
        public Sprite[] RightReleaseFrames;
        [Tooltip("口部相对于 Character Visual 地面原点的位置，单位来自 PPU128。")]
        public Vector2 MouthUp;
        [Tooltip("口部相对于 Character Visual 地面原点的位置，单位来自 PPU128。")]
        public Vector2 MouthDown;
        [Tooltip("口部相对于 Character Visual 地面原点的位置，单位来自 PPU128。")]
        public Vector2 MouthLeft;
        [Tooltip("口部相对于 Character Visual 地面原点的位置，单位来自 PPU128。")]
        public Vector2 MouthRight;
        public Sprite Spurt;
        [Min(0.01f)]
        public float SpurtScale = 0.25f;
        [Tooltip("喷口效果占技能后摇的比例；只有真实发弹成功后才可显示。")]
        [Range(0.01f, 1)]
        public float EmissionFraction = 0.3f;

        public Vector2 Mouth(int facing)
        {
            switch (facing)
            {
                case 1:
                    return MouthUp;
                case 3:
                    return MouthLeft;
                case 4:
                    return MouthRight;
                default:
                    return MouthDown;
            }
        }
    }
}
