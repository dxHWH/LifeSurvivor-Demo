using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>正式角色帧资源：引用已有固定 Sprite ID，播放不创建贴图或修改导入切片。</summary>
    [CreateAssetMenu(menuName = "LifeSurvivor/Character Animation Set")]
    public sealed class CharacterAnimationSet : ScriptableObject
    {
        [Min(1)]
        public float FramesPerSecond = 20;
        public Sprite[] Idle;
        public Sprite[] Up;
        public Sprite[] Down;
        public Sprite[] Left;
        public Sprite[] Right;

        public Sprite[] Frames(int direction)
        {
            switch (direction)
            {
                case 1:
                    return Up;
                case 2:
                    return Down;
                case 3:
                    return Left;
                case 4:
                    return Right;
                default:
                    return Idle;
            }
        }
    }
}
