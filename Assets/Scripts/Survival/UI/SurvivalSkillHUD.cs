using System;
using UnityEngine;
using UnityEngine.UI;
using EventBus = GamePlayArchitecture.EventSystem;

namespace LifeSurvivor
{
    /// <summary>右上第一排显示闪避，第二排显示库存手雷；图标不处理输入或复制玩法状态。</summary>
    public sealed class SurvivalSkillHUD : MonoBehaviour
    {
        [Serializable]
        private sealed class Slot
        {
            public Image Border;
            public Image CooldownShade;
            public Graphic Icon;
            public Text Seconds;
            public Text Count;
        }

        [SerializeField]
        private ATopDownGameMode mode;
        [SerializeField]
        private SurvivalUITheme theme;
        [SerializeField]
        private GameObject content;
        [SerializeField]
        private Slot dodge;
        [SerializeField]
        private Slot grenade;
        private EventBus _bus;
        private UIEventSubscriptions _subscriptions;
        private PlayerSkillRuntime _run;
        private SurvivalSkillHUDClock _clock;
        private bool _visible;

        private void OnEnable()
        {
            _bus = EventBus.Instance;
            if (_bus == null)
            {
                return;
            }

            _subscriptions = new UIEventSubscriptions(_bus);
            _subscriptions.Listen<PlayerSkillsChanged>(OnSkillsChanged);
            Sync();
        }

        public void SetContext(bool visible)
        {
            _visible = visible;
            Sync();
        }

        private void OnSkillsChanged(PlayerSkillsChanged change)
        {
            if (change.Source != mode.PlayerSkills || change.Source == null ||
                !ReferenceEquals(change.Run, change.Source.Runtime))
            {
                return;
            }

            Sync();
        }

        private void Sync()
        {
            var current = _visible && isActiveAndEnabled && mode.Phase == SurvivalPhase.Playing ? mode.PlayerSkills?.Runtime : null;
            if (current != null && !current.Owner.IsAlive)
            {
                current = null;
            }

            if (!ReferenceEquals(_run, current))
            {
                _clock?.Dispose();
                _clock = null;
                _run = current;
                if (current != null)
                {
                    // 回调锁定本次运行实例；派发后仍由原事件的 Run 引用再次防止旧局串入。
                    var boundRun = current;
                    _clock = new SurvivalSkillHUDClock(current, () =>
{
    if (_visible && isActiveAndEnabled && ReferenceEquals(_run, boundRun) &&
        ReferenceEquals(mode.PlayerSkills?.Runtime, boundRun) && _bus != null)
    {
        _bus.Trigger(new PlayerSkillsChanged(mode.PlayerSkills));
    }
});
                }
            }
            content.SetActive(current != null);
            if (current == null)
            {
                return;
            }

            var reading = SurvivalSkillHUDReading.Read(current);
            Paint(dodge, reading.DodgeRemaining, false);
            Paint(grenade, reading.GrenadeRemaining, reading.Grenades == 0);
            grenade.Count.text = "×" + reading.Grenades;
            grenade.Count.color = reading.Grenades == 0 ? theme.Danger : theme.Text;
        }

        private void Paint(Slot slot, double remaining, bool empty)
        {
            bool cooling = remaining > 0;
            slot.Border.color = empty ? theme.Danger : theme.Accent;
            // 手绘 Image 保留原色，仅在空库存或冷却中压暗；简笔闪避图标继续使用主题色。
            slot.Icon.color = slot.Icon is Image ? (empty || cooling ? new Color(.65f, .65f, .65f, 1) : Color.white) :
                empty || cooling ? theme.Muted : theme.Accent;
            slot.CooldownShade.gameObject.SetActive(cooling);
            slot.Seconds.text = SurvivalSkillHUDReading.Seconds(remaining);
            slot.Seconds.color = theme.Text;
        }

        private void OnDisable()
        {
            // 先封闭已经排队的回调，再释放显示预约；隐藏视图不能继续替原技能计时。
            _subscriptions?.Dispose();
            _subscriptions = null;
            _clock?.Dispose();
            _clock = null;
            _run = null;
            if (content != null)
            {
                content.SetActive(false);
            }
        }
    }
}
