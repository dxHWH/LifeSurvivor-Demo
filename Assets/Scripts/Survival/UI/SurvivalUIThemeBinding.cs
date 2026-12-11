using System;
using UnityEngine;
using UnityEngine.UI;

namespace LifeSurvivor
{
    /// <summary>正式场景保存控件与色彩角色的绑定；场景本身也保存相同外观，编辑时可以直接查看。</summary>
    [DisallowMultipleComponent]
    public sealed class SurvivalUIThemeBinding : MonoBehaviour
    {
        public enum Role
        {
            Backdrop,
            Panel,
            Inset,
            Border,
            Text,
            Muted,
            Accent,
            Health,
            Experience,
            Danger
        }

        [Serializable]
        public sealed class Paint
        {
            public Graphic Target;
            public Role Color;
        }

        [Serializable]
        public sealed class ButtonPaint
        {
            public Button Target;
            public Text Label;
            public bool Primary;
        }

        [SerializeField]
        private SurvivalUITheme theme;
        [SerializeField]
        private Paint[] graphics = Array.Empty<Paint>();
        [SerializeField]
        private ButtonPaint[] buttons = Array.Empty<ButtonPaint>();

        private void Awake()
        {
            if (theme == null)
            {
                return;
            }

            foreach (var paint in graphics)
            {
                if (paint.Target != null)
                {
                    paint.Target.color = Resolve(paint.Color);
                }
            }

            foreach (var paint in buttons)
            {
                if (paint.Target == null)
                {
                    continue;
                }

                Color normal = paint.Primary ? theme.Primary : theme.Secondary;
                Color focus = paint.Primary ? theme.PrimaryFocus : theme.SecondaryFocus;
                var colors = paint.Target.colors;
                colors.normalColor = normal;
                colors.highlightedColor = focus;
                colors.selectedColor = focus;
                colors.pressedColor = Color.Lerp(normal, theme.Inset, 0.35f);
                colors.disabledColor = theme.Panel;
                colors.colorMultiplier = 1;
                colors.fadeDuration = 0.08f;
                // 目标图本身为白色，避免 ColorBlock 与旧图色相乘而使焦点过暗。
                if (paint.Target.targetGraphic != null)
                {
                    paint.Target.targetGraphic.color = Color.white;
                }

                paint.Target.colors = colors;
                if (paint.Label != null)
                {
                    paint.Label.color = paint.Primary ? theme.Inset : theme.Text;
                }
            }
        }

        private Color Resolve(Role role)
        {
            switch (role)
            {
                case Role.Backdrop:
                    return theme.Backdrop;
                case Role.Panel:
                    return theme.Panel;
                case Role.Inset:
                    return theme.Inset;
                case Role.Border:
                    return theme.Border;
                case Role.Muted:
                    return theme.Muted;
                case Role.Accent:
                    return theme.Accent;
                case Role.Health:
                    return theme.Health;
                case Role.Experience:
                    return theme.Experience;
                case Role.Danger:
                    return theme.Danger;
                default:
                    return theme.Text;
            }
        }
    }
}
