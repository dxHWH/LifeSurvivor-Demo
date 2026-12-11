using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>废墟界面的共用配色；只管理外观，不参与钱包、成长和对局状态。</summary>
    [CreateAssetMenu(menuName = "LifeSurvivor/UI Theme")]
    public sealed class SurvivalUITheme : ScriptableObject
    {
        public Color Backdrop = new Color(0.035f, 0.055f, 0.047f, 0.95f);
        public Color Panel = new Color(0.075f, 0.11f, 0.09f, 0.98f);
        public Color Inset = new Color(0.035f, 0.06f, 0.047f, 1);
        public Color Border = new Color(0.26f, 0.32f, 0.25f, 1);
        public Color Text = new Color(0.9f, 0.91f, 0.84f, 1);
        public Color Muted = new Color(0.57f, 0.63f, 0.55f, 1);
        public Color Accent = new Color(0.76f, 0.65f, 0.39f, 1);
        public Color Health = new Color(0.47f, 0.64f, 0.4f, 1);
        public Color Experience = new Color(0.35f, 0.57f, 0.49f, 1);
        public Color Danger = new Color(0.85f, 0.42f, 0.31f, 1);
        public Color Primary = new Color(0.67f, 0.56f, 0.32f, 1);
        public Color PrimaryFocus = new Color(0.87f, 0.76f, 0.48f, 1);
        public Color Secondary = new Color(0.14f, 0.21f, 0.16f, 1);
        public Color SecondaryFocus = new Color(0.29f, 0.39f, 0.28f, 1);
    }
}
