using System;
using System.Linq;
using GamePlayArchitecture.Combat;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace LifeSurvivor
{
    /// <summary>
    /// 正式 Canvas 的薄视图：读取 GameMode/RunProgress/最终属性，按钮只提交命令。
    /// EventSystem 负责鼠标、导航和确认；本组件只处理跨面板返回/暂停，升级期间不能关闭或跳过。
    /// </summary>
    public sealed class SurvivalUI : MonoBehaviour
    {
        [Serializable] public sealed class UpgradeTitle { public CombatGrowthAsset Upgrade; public string Title; }
        private enum View { None, Main, Hud, Pause, ConfirmEnd, Upgrade, Settlement, Permanent }
        [SerializeField] private TopDownGameMode mode;
        [SerializeField] private GameObject mainPanel, hudPanel, pausePanel, confirmPanel, upgradePanel, settlementPanel;
        [SerializeField] private GameObject permanentPanel;
        [SerializeField] private Button startButton, permanentButton, quitButton, continueButton, endButton, confirmButton, cancelButton, retryButton, menuButton;
        [SerializeField] private Button[] choiceButtons;
        [SerializeField] private Text[] choiceTexts;
        [SerializeField] private Text healthText, experienceText, runText, bossText, upgradeTitle, settlementText;
        [SerializeField] private Slider healthBar, experienceBar, bossBar;
        [SerializeField] private GameObject bossHud;
        [SerializeField] private UpgradeTitle[] upgradeTitles;
        private View _view;
        private bool _pauseMenu, _confirmEnd, _permanent;
        private long _displayChoiceId = -1;
        private string[] _displayChoices = Array.Empty<string>();
        private Font _font;

        private void Awake()
        {
            // Windows 使用系统中文字体，不将系统字体复制到可分发工程中。
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "SimHei", "Arial" }, 24);
            foreach (var label in GetComponentsInChildren<Text>(true)) label.font = _font;
            startButton.onClick.AddListener(mode.StartRun);
            retryButton.onClick.AddListener(mode.StartRun);
            menuButton.onClick.AddListener(mode.ReturnToMenu);
            continueButton.onClick.AddListener(Resume);
            endButton.onClick.AddListener(() => { _confirmEnd = true; });
            cancelButton.onClick.AddListener(() => { _confirmEnd = false; });
            confirmButton.onClick.AddListener(mode.EndVoluntarily);
            permanentButton.interactable = permanentPanel != null;
            permanentButton.onClick.AddListener(() => { _permanent = permanentPanel != null; });
            quitButton.onClick.AddListener(Quit);
            for (int i = 0; i < choiceButtons.Length; i++)
            { int index = i; choiceButtons[i].onClick.AddListener(() => Choose(index)); }
        }

        private void Update()
        {
            if (mode == null) return;
            HandleBack();
            if (mode.Phase != SurvivalPhase.Playing) { _pauseMenu = _confirmEnd = false; }
            bool upgrading = mode.Upgrades?.AwaitingChoice == true;
            View next = mode.Phase == SurvivalPhase.MainMenu ? (_permanent ? View.Permanent : View.Main) :
                mode.Phase == SurvivalPhase.Settlement ? View.Settlement : upgrading ? View.Upgrade :
                _confirmEnd ? View.ConfirmEnd : _pauseMenu ? View.Pause : View.Hud;
            bool choiceChanged = upgrading && _displayChoiceId != mode.Upgrades.ChoiceId;
            if (choiceChanged) RefreshChoices();
            if (next != _view || choiceChanged) Show(next);
            if (mode.Phase == SurvivalPhase.Playing) RefreshHud();
            startButton.interactable = retryButton.interactable = mode.CanStart;
        }

        private void HandleBack()
        {
            bool back = Keyboard.current?.escapeKey.wasPressedThisFrame == true || Gamepad.current?.buttonEast.wasPressedThisFrame == true;
            bool pause = Keyboard.current?.escapeKey.wasPressedThisFrame == true || Gamepad.current?.startButton.wasPressedThisFrame == true;
            if (mode.Upgrades?.AwaitingChoice == true) return;
            if (_permanent && back) { _permanent = false; return; }
            if (mode.Phase == SurvivalPhase.Settlement && back) { mode.ReturnToMenu(); return; }
            if (mode.Phase != SurvivalPhase.Playing) return;
            if (_confirmEnd) { if (back || pause) _confirmEnd = false; return; }
            if (_pauseMenu) { if (back || pause) Resume(); return; }
            if (pause) { _pauseMenu = true; mode.SetPaused(this, true); }
        }
        private void Resume()
        {
            if (mode.Upgrades?.AwaitingChoice == true) return;
            _pauseMenu = _confirmEnd = false; mode.SetPaused(this, false);
        }
        private void Choose(int index)
        {
            if (index < 0 || index >= _displayChoices.Length) return;
            // 显示票据直到下一次刷新才替换，重复点击旧卡不能提交下一等级。
            mode.Upgrades?.Choose(_displayChoiceId, _displayChoices[index]);
        }
        private void RefreshChoices()
        {
            var service = mode.Upgrades;
            _displayChoiceId = service.ChoiceId;
            _displayChoices = service.Choices.Length == 0 ? new string[] { null } : service.Choices.Select(x => x.Data.Id).ToArray();
            upgradeTitle.text = "等级 " + mode.Progress.Level + "  ·  选择强化";
            for (int i = 0; i < choiceButtons.Length; i++)
            {
                bool available = i < _displayChoices.Length;
                choiceButtons[i].gameObject.SetActive(available);
                if (!available) continue;
                // 候选不足三项时仍居中排列；一项也必须确认，不能自动跳过升级。
                ((RectTransform)choiceButtons[i].transform).anchoredPosition = new Vector2((i - (_displayChoices.Length - 1) * 0.5f) * 350, -35);
                string id = _displayChoices[i];
                if (id == null) { choiceTexts[i].text = "金币奖励\n\n+" + service.FallbackGold + " 金币\n\n确认领取"; continue; }
                var title = upgradeTitles.FirstOrDefault(x => x.Upgrade != null && x.Upgrade.Data.Id == id);
                var definition = mode.CombatSession.Runtime.Catalog.Get<GrowthDefinition>(id);
                int level = mode.Growth.GetLevel(id);
                choiceTexts[i].text = (title?.Title ?? id) + "\n\n" + Describe(definition) + "\n\n等级 " + level + " → " + (level + 1) +
                    (definition.HasLevelCap ? " / " + definition.LevelCap : "");
            }
        }
        private string Describe(GrowthDefinition growth)
        {
            if (growth.Policy == GrowthPolicy.IntervalToFrequency) return "攻击间隔 −" + growth.IntervalReductionPerLevel.ToString("0.##") + " 秒";
            var catalog = mode.CombatSession.Runtime.Catalog;
            return string.Join("\n", catalog.Get<BuffDefinition>(growth.Buff).Modifiers.Select(x =>
                StatName(catalog.Get<StatDefinition>(x.Stat).Role) + " +" + x.Value.ToString("0.##") +
                (x.Operation == ModifierOperation.Percent ? "（比例）" : "")));
        }
        public static string StatName(StatRole role)
        {
            switch (role)
            {
                case StatRole.Attack: return "伤害"; case StatRole.AttackFrequency: return "攻击频率";
                case StatRole.ProjectileCount: return "每次弹数"; case StatRole.ExtraPierce: return "额外穿透";
                case StatRole.MaxHealth: return "最大生命"; case StatRole.MoveSpeed: return "移动速度";
                case StatRole.PickupRadius: return "拾取半径"; case StatRole.Range: return "射程";
                case StatRole.ProjectileSpeed: return "弹体速度"; case StatRole.CritChance: return "暴击率";
                case StatRole.CritMultiplier: return "暴击倍率"; case StatRole.Defense: return "防御";
                default: return role.ToString();
            }
        }
        private void Show(View next)
        {
            _view = next;
            mainPanel.SetActive(next == View.Main);
            hudPanel.SetActive(mode.Phase == SurvivalPhase.Playing);
            pausePanel.SetActive(next == View.Pause); confirmPanel.SetActive(next == View.ConfirmEnd);
            upgradePanel.SetActive(next == View.Upgrade); settlementPanel.SetActive(next == View.Settlement);
            if (permanentPanel != null) permanentPanel.SetActive(next == View.Permanent);
            if (next == View.Settlement) RefreshSettlement();
            if (next != View.Upgrade) _displayChoiceId = -1;
            Button first = next == View.Main ? startButton : next == View.Pause ? continueButton : next == View.ConfirmEnd ? cancelButton :
                next == View.Upgrade ? choiceButtons[0] : next == View.Settlement ? retryButton : null;
            EventSystem.current?.SetSelectedGameObject(first != null ? first.gameObject : null);
        }
        private void RefreshHud()
        {
            var player = mode.PlayerCombat?.Runtime; var progress = mode.Progress;
            if (player == null || progress == null) return;
            healthText.text = "生命  " + player.Health.ToString("0.#") + " / " + player.MaximumHealth.ToString("0.#");
            healthBar.value = (float)(player.Health / player.MaximumHealth);
            experienceText.text = "等级 " + progress.Level + "    经验 " + progress.CurrentExperience + " / " + progress.NextLevelExperience;
            experienceBar.value = Mathf.Clamp01((float)((double)progress.CurrentExperience / progress.NextLevelExperience));
            runText.text = FormatTime(mode.SurvivalSeconds) + "    击杀 " + progress.Kills + "    金币 " + progress.Gold + "    第 " + mode.Enemies.Waves.Round + " 轮";
            var boss = mode.Enemies.Boss?.Combat;
            bool showBoss = boss != null && boss.Target.IsAlive; bossHud.SetActive(showBoss);
            if (showBoss)
            {
                bossText.text = "大 BOSS  " + boss.Runtime.Health.ToString("0") + " / " + boss.Runtime.MaximumHealth.ToString("0");
                bossBar.value = (float)(boss.Runtime.Health / boss.Runtime.MaximumHealth);
            }
        }
        private void RefreshSettlement()
        {
            var p = mode.Progress; if (p == null) return;
            settlementText.text = (p.EndReason == RunEndReason.Defeated ? "生命耗尽" : "主动结束") + "\n\n存活时间     " + FormatTime(p.SurvivalSeconds) +
                "\n最终等级     " + p.Level + "\n总击杀数     " + p.Kills + "\n精英 / 大 Boss     " + p.EliteKills + " / " + p.BossKills +
                "\n带出金币     " + p.Gold + "\n结算后余额     " + (mode.SettlementBalance?.ToString() ?? "—");
        }
        public static string FormatTime(double seconds)
        { long total = (long)Math.Max(0, seconds); return (total / 60).ToString("00") + ":" + (total % 60).ToString("00"); }
        private void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
        private void OnDestroy() { mode?.SetPaused(this, false); if (_font != null) Destroy(_font); }
    }
}
