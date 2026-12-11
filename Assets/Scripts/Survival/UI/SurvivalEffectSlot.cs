using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LifeSurvivor
{
    /// <summary>可复用的显示格；只保存显示键和交互绑定，不保存 Buff、层数或剩余时间。</summary>
    public sealed class SurvivalEffectSlot : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
    {
        [SerializeField]
        private Button button;
        [SerializeField]
        private Image border;
        [SerializeField]
        private Image fill;
        [SerializeField]
        private Image sprite;
        [SerializeField]
        private SurvivalEffectIcon symbol;
        [SerializeField]
        private Text badge;
        [SerializeField]
        private Text count;
        [SerializeField]
        private Text marker;
        private SurvivalEffectBar _owner;
        private Coroutine _feedback;
        private bool _detail;
        private bool _retiring;

        public string Key
        {
            get;
            private set;
        }

        public Button Button => button;

        public RectTransform Rect => (RectTransform)transform;

        public void Bind(SurvivalEffectBar owner, string key, bool detail, Font font)
        {
            StopFeedback();
            _owner = owner;
            Key = key;
            _detail = detail;
            _retiring = false;
            badge.font = count.font = marker.font = font;
            transform.localScale = Vector3.one;
            SetAlpha(1, 0);
            gameObject.SetActive(true);
        }

        public void Paint(SurvivalEffectRow row, SurvivalEffectPresentation.Entry entry, SurvivalUITheme theme, double now, bool highlight)
        {
            Color accent = entry?.Negative == true ? theme.Danger : theme.Accent;
            border.color = row.Timed && row.ExpiresAt - now <= 3 ? Color.Lerp(accent, theme.Text, .35f) : accent;
            // Button 的 ColorBlock 负责底色，图本身保持白色以免相乘后过暗。
            fill.color = Color.white;
            badge.color = count.color = theme.Text;
            marker.color = accent;
            symbol.color = sprite.color = accent;
            symbol.SetSymbol(entry?.Symbol ?? SurvivalEffectSymbol.Diamond);
            sprite.sprite = entry?.Icon;
            sprite.enabled = sprite.sprite != null;
            symbol.enabled = !sprite.enabled;
            badge.text = row.BadgeAt(now);
            count.text = row.Effects.Length > 1 ? "×" + row.Effects.Length : "";
            marker.text = row.Kind == SurvivalEffectKind.PermanentUpgrade ? "永" : entry?.Negative == true ? "−" : "";
            // 永久标记与主图形各占一侧，避免 36 像素格内文字压住图标。
            bool permanent = row.Kind == SurvivalEffectKind.PermanentUpgrade;
            symbol.rectTransform.anchoredPosition = sprite.rectTransform.anchoredPosition = new Vector2(permanent ? 5 : 0, permanent ? 4 : 6);
            symbol.rectTransform.sizeDelta = new Vector2(permanent ? 18 : 20, permanent ? 18 : 20);
            sprite.rectTransform.sizeDelta = new Vector2(permanent ? 18 : 22, permanent ? 18 : 22);
            var colors = button.colors;
            colors.normalColor = theme.Panel;
            colors.highlightedColor = theme.SecondaryFocus;
            colors.selectedColor = theme.SecondaryFocus;
            colors.pressedColor = theme.Secondary;
            colors.colorMultiplier = 1;
            button.colors = colors;
            button.interactable = true;
            if (highlight)
            {
                StopFeedback();
                _feedback = StartCoroutine(Pulse());
            }
        }

        // 此协程只做短暂缩放反馈，不读取玩法状态，也不承担效果倒计时。
        private IEnumerator Pulse()
        {
            float elapsed = 0;
            while (elapsed < .18f)
            {
                elapsed += Time.unscaledDeltaTime;
                transform.localScale = Vector3.one * (1 + Mathf.Sin(Mathf.Clamp01(elapsed / .18f) * Mathf.PI) * .1f);
                yield return null;
            }
            transform.localScale = Vector3.one;
            _feedback = null;
        }

        public void Retire()
        {
            StopFeedback();
            _retiring = true;
            button.interactable = false;
            if (isActiveAndEnabled)
            {
                _feedback = StartCoroutine(FadeOut());
            }
            else
            {
                gameObject.SetActive(false);
            }
        }

        private IEnumerator FadeOut()
        {
            SetAlpha(0, .12f);
            yield return new WaitForSecondsRealtime(.12f);
            gameObject.SetActive(false);
            _feedback = null;
        }

        public void ResetView()
        {
            StopFeedback();
            SetAlpha(1, 0);
            _owner = null;
            Key = null;
            _retiring = false;
            gameObject.SetActive(false);
        }

        private void SetAlpha(float alpha, float duration)
        {
            foreach (var graphic in GetComponentsInChildren<Graphic>(true))
            {
                graphic.CrossFadeAlpha(alpha, duration, true);
            }
        }

        private void StopFeedback()
        {
            if (_feedback != null)
            {
                StopCoroutine(_feedback);
            }

            _feedback = null;
            transform.localScale = Vector3.one;
        }

        private void Focus(bool value)
        {
            if (!_retiring && _owner != null)
            {
                _owner.RequestInspect(this, value, _detail);
            }
        }

        public void OnPointerEnter(PointerEventData data) => Focus(true);

        public void OnPointerExit(PointerEventData data) => Focus(false);

        public void OnSelect(BaseEventData data) => Focus(true);

        public void OnDeselect(BaseEventData data) => Focus(false);

        private void OnDisable() => StopFeedback();
    }
}
