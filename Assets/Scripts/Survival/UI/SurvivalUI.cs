using System;
using System.Linq;
using GamePlayArchitecture.Combat;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using EventBus = GamePlayArchitecture.EventSystem;

namespace LifeSurvivor
{
    /// <summary>
    /// 正式 Canvas 的事件视图：框架总线分发命令与状态通知，不用 Update 轮询玩法。
    /// Unity EventSystem 负责鼠标与导航，InputAction 回调负责返回/暂停；两者都只投递总线命令。
    /// </summary>
    public sealed class SurvivalUI : MonoBehaviour
    {
        [Serializable]
        public sealed class UpgradeTitle
        {
            public CombatGrowthAsset Upgrade;
            public string Title;
        }

        private enum View
        {
            None,
            Main,
            Hud,
            Pause,
            ConfirmEnd,
            Upgrade,
            Settlement,
            Permanent,
            Effects
        }

        [SerializeField]
        private ATopDownGameMode mode;
        [SerializeField]
        private GameObject mainPanel;
        [SerializeField]
        private GameObject hudPanel;
        [SerializeField]
        private GameObject pausePanel;
        [SerializeField]
        private GameObject confirmPanel;
        [SerializeField]
        private GameObject upgradePanel;
        [SerializeField]
        private GameObject settlementPanel;
        [SerializeField]
        private GameObject permanentPanel;
        [SerializeField]
        private PermanentUpgradePanel permanentView;
        [SerializeField]
        private Text walletText;
        [SerializeField]
        private Text progressStatusText;
        [SerializeField]
        private Text settlementStatusText;
        [SerializeField]
        private Button reloadProgressButton;
        [SerializeField]
        private Button saveSettlementButton;
        [SerializeField]
        private Button startButton;
        [SerializeField]
        private Button permanentButton;
        [SerializeField]
        private Button quitButton;
        [SerializeField]
        private Button continueButton;
        [SerializeField]
        private Button endButton;
        [SerializeField]
        private Button confirmButton;
        [SerializeField]
        private Button cancelButton;
        [SerializeField]
        private Button retryButton;
        [SerializeField]
        private Button menuButton;
        [SerializeField]
        private Button[] choiceButtons;
        [SerializeField]
        private Text[] choiceTexts;
        [SerializeField]
        private Text healthText;
        [SerializeField]
        private Text experienceText;
        [SerializeField]
        private Text runText;
        [SerializeField]
        private Text bossText;
        [SerializeField]
        private Text upgradeTitle;
        [SerializeField]
        private Text settlementText;
        [SerializeField]
        private Text killsText;
        [SerializeField]
        private Text goldText;
        [SerializeField]
        private Text roundText;
        [SerializeField]
        private Slider healthBar;
        [SerializeField]
        private Slider experienceBar;
        [SerializeField]
        private Slider bossBar;
        [SerializeField]
        private GameObject bossHud;
        [SerializeField]
        private UpgradeTitle[] upgradeTitles;
        [SerializeField]
        private SurvivalEffectBar effects;
        [SerializeField]
        private SurvivalSkillHUD skillHUD;
        [SerializeField]
        private Button effectsButton;
        private View _view;
        private bool _pauseMenu;
        private bool _confirmEnd;
        private bool _permanent;
        private bool _effects;
        private long _displayChoiceId = -1;
        private string[] _displayChoices = Array.Empty<string>();
        private Font _font;
        private EventBus _bus;
        private UIEventSubscriptions _subscriptions;
        private readonly UICommandGate _commands = new UICommandGate();
        private InputAction _backInput;
        private InputAction _pauseInput;
        private Guid _displaySession;
        private SurvivalPhase _displayPhase;

        private void Awake()
        {
            // Windows 使用系统中文字体，不将系统字体复制到可分发工程中。
            _font = Font.CreateDynamicFontFromOSFont(new[]
            {
                "Microsoft YaHei",
                "SimHei",
                "Arial"
            }, 24);
            foreach (var label in GetComponentsInChildren<Text>(true))
            {
                label.font = _font;
            }

            effects.Initialize(_font);
            effectsButton.onClick.AddListener(() => Send(SurvivalUIAction.OpenEffects));
            effects.BackButton.onClick.AddListener(() => Send(SurvivalUIAction.CloseEffects));
            startButton.onClick.AddListener(() => Send(SurvivalUIAction.StartRun));
            retryButton.onClick.AddListener(() => Send(SurvivalUIAction.StartRun));
            menuButton.onClick.AddListener(() => Send(SurvivalUIAction.ReturnToMenu));
            continueButton.onClick.AddListener(() => Send(SurvivalUIAction.Resume));
            endButton.onClick.AddListener(() => Send(SurvivalUIAction.RequestEnd));
            cancelButton.onClick.AddListener(() => Send(SurvivalUIAction.CancelEnd));
            confirmButton.onClick.AddListener(() => Send(SurvivalUIAction.ConfirmEnd));
            permanentButton.interactable = permanentPanel != null;
            permanentButton.onClick.AddListener(() => Send(SurvivalUIAction.OpenPermanent));
            permanentView.BackButton.onClick.AddListener(() => Send(SurvivalUIAction.ClosePermanent));
            reloadProgressButton.onClick.AddListener(() => Send(SurvivalUIAction.ReloadProgress));
            saveSettlementButton.onClick.AddListener(() => Send(SurvivalUIAction.RetrySettlement));
            quitButton.onClick.AddListener(() => Send(SurvivalUIAction.Quit));
            for (int i = 0; i < choiceButtons.Length; i++)
            {
                int index = i;
                choiceButtons[i].onClick.AddListener(() => SendChoice(index));
            }
            _backInput = new InputAction("Survival Back", InputActionType.Button);
            _backInput.AddBinding("<Keyboard>/escape");
            _backInput.AddBinding("<Gamepad>/buttonEast");
            _pauseInput = new InputAction("Survival Pause", InputActionType.Button, "<Gamepad>/start");
            _backInput.performed += OnBackInput;
            _pauseInput.performed += OnPauseInput;
        }

        private void OnEnable()
        {
            _bus = EventBus.Instance;
            if (_bus == null)
            {
                return;
            }

            _subscriptions = new UIEventSubscriptions(_bus);
            _subscriptions.Listen<SurvivalUICommand>(OnCommand);
            _subscriptions.Listen<SurvivalUIChanged>(OnStateChanged);
            _subscriptions.Listen<PermanentProgressChanged>(OnPermanentChanged);
            _commands.Invalidate();
            _view = View.None;
            // 订阅后初始化一次，覆盖 Canvas 晚于 GameMode 启用的情况；后续只由通知刷新。
            RefreshFlow();
            RefreshHealth();
            RefreshProgress();
            RefreshClock();
            RefreshEncounter();
            RefreshPermanentStatus();
            _backInput.Enable();
            _pauseInput.Enable();
        }

        private void OnDisable()
        {
            _backInput?.Disable();
            _pauseInput?.Disable();
            _commands.Invalidate();
            _subscriptions?.Dispose();
            _subscriptions = null;
            _pauseMenu = _confirmEnd = _permanent = _effects = false;
            effects?.SetContext(false, false, false);
            skillHUD?.SetContext(false);
            if (mode != null)
            {
                mode.SetPaused(this, false);
            }
        }

        private void OnBackInput(InputAction.CallbackContext context) => Send(
            context.control.device is Keyboard ? SurvivalUIAction.Back : SurvivalUIAction.Cancel);

        private void OnPauseInput(InputAction.CallbackContext context) => Send(SurvivalUIAction.Pause);

        private void Send(SurvivalUIAction action)
        {
            if (!isActiveAndEnabled || _bus == null)
            {
                return;
            }

            _bus.Trigger(new SurvivalUICommand(this, _commands.Issue(_displaySession, _displayPhase), action));
        }

        private void SendChoice(int index)
        {
            if (!isActiveAndEnabled || _bus == null || index < 0 || index >= _displayChoices.Length)
            {
                return;
            }

            _bus.Trigger(new SurvivalUICommand(this, _commands.Issue(_displaySession, _displayPhase),
                            SurvivalUIAction.ChooseUpgrade, _displayChoiceId, _displayChoices[index]));
        }

        private void OnCommand(SurvivalUICommand command)
        {
            if (command.Target != this || mode == null || !isActiveAndEnabled ||
                !_commands.TryAccept(command.Ticket, mode.Progress?.SessionId ?? Guid.Empty, mode.Phase))
            {
                return;
            }

            switch (command.Action)
            {
                case SurvivalUIAction.StartRun:
                    if (_view == View.Main || _view == View.Settlement)
                    {
                        mode.StartRun();
                    }

                    break;
                case SurvivalUIAction.ReturnToMenu:
                    if (_view == View.Settlement)
                    {
                        mode.ReturnToMenu();
                    }

                    break;
                case SurvivalUIAction.Resume:
                    if (_view == View.Pause)
                    {
                        Resume();
                    }

                    break;
                case SurvivalUIAction.RequestEnd:
                    if (_view == View.Pause && mode.Upgrades?.AwaitingChoice != true)
                    {
                        _confirmEnd = true;
                    }

                    break;
                case SurvivalUIAction.CancelEnd:
                    _confirmEnd = false;
                    break;
                case SurvivalUIAction.ConfirmEnd:
                    if (_view == View.ConfirmEnd)
                    {
                        mode.EndVoluntarily();
                    }

                    break;
                case SurvivalUIAction.OpenPermanent:
                    if (_view == View.Main)
                    {
                        _permanent = permanentPanel != null;
                    }

                    break;
                case SurvivalUIAction.ClosePermanent:
                    _permanent = false;
                    break;
                case SurvivalUIAction.OpenEffects:
                    if (_view == View.Pause)
                    {
                        _effects = true;
                    }

                    break;
                case SurvivalUIAction.CloseEffects:
                    if (_view == View.Effects)
                    {
                        _effects = false;
                    }

                    break;
                case SurvivalUIAction.ReloadProgress:
                    if (_view == View.Main)
                    {
                        mode.Permanent.Reload();
                    }

                    break;
                case SurvivalUIAction.RetrySettlement:
                    if (_view == View.Settlement)
                    {
                        mode.RetrySettlement();
                    }

                    break;
                case SurvivalUIAction.ChooseUpgrade:
                    if (_view == View.Upgrade)
                    {
                        mode.Upgrades?.Choose(command.ChoiceId, command.GrowthId);
                    }

                    break;
                case SurvivalUIAction.Quit:
                    if (_view == View.Main)
                    {
                        Quit();
                    }

                    break;
                case SurvivalUIAction.Back:
                    HandleBack(false, true);
                    break;
                case SurvivalUIAction.Pause:
                    HandleBack(true, true);
                    break;
                case SurvivalUIAction.Cancel:
                    HandleBack(false, false);
                    break;
            }
            // 菜单本地状态也只在总线回调内改变；不等待下一帧扫描。
            RefreshFlow();
        }

        private void OnStateChanged(SurvivalUIChanged change)
        {
            if (mode == null || change.Mode != mode || !ReferenceEquals(change.Run, mode.Progress))
            {
                return;
            }

            if ((change.Changes & SurvivalUIChange.Flow) != 0)
            {
                RefreshFlow();
            }

            if ((change.Changes & SurvivalUIChange.Health) != 0)
            {
                RefreshHealth();
            }

            if ((change.Changes & SurvivalUIChange.Progress) != 0)
            {
                RefreshProgress();
            }

            if ((change.Changes & SurvivalUIChange.Clock) != 0)
            {
                RefreshClock();
            }

            if ((change.Changes & SurvivalUIChange.Encounter) != 0)
            {
                RefreshEncounter();
            }

            if ((change.Changes & (SurvivalUIChange.Effects | SurvivalUIChange.EffectTime)) != 0)
            {
                effects.Refresh(change.EffectHandle);
            }
        }

        private void OnPermanentChanged(PermanentProgressChanged change)
        {
            if (mode == null || change.Source != mode.Permanent)
            {
                return;
            }

            RefreshPermanentStatus();
            RefreshFlow();
        }

        private void RefreshFlow()
        {
            if (mode == null)
            {
                return;
            }

            bool couldStart = startButton.interactable;
            if (mode.Phase != SurvivalPhase.Playing)
            {
                _pauseMenu = _confirmEnd = _effects = false;
            }
            if (mode.Phase != SurvivalPhase.MainMenu)
            {
                _permanent = false;
            }

            Guid session = mode.Progress?.SessionId ?? Guid.Empty;
            if (_displaySession != session || _displayPhase != mode.Phase)
            {
                _commands.Invalidate();
            }

            _displaySession = session;
            _displayPhase = mode.Phase;
            bool upgrading = mode.Upgrades?.AwaitingChoice == true;
            View next = mode.Phase == SurvivalPhase.MainMenu ? (_permanent ? View.Permanent : View.Main) :
                mode.Phase == SurvivalPhase.Settlement ? View.Settlement : upgrading ? View.Upgrade :
                _confirmEnd ? View.ConfirmEnd : _effects ? View.Effects : _pauseMenu ? View.Pause : View.Hud;
            bool choiceChanged = upgrading && _displayChoiceId != mode.Upgrades.ChoiceId;
            if (choiceChanged)
            {
                RefreshChoices();
            }

            if (next != _view || choiceChanged)
            {
                Show(next);
            }

            startButton.interactable = retryButton.interactable = mode.CanStart;
            menuButton.interactable = !mode.SettlementPending;
            // 开始按钮触发重新读取后若失败，将键盘焦点交回恢复入口。
            if (_view == View.Main && !mode.CanStart && EventSystem.current?.currentSelectedGameObject == startButton.gameObject)
            {
                EventSystem.current.SetSelectedGameObject(reloadProgressButton.gameObject);
            }
            else if (_view == View.Main && mode.CanStart && !couldStart && EventSystem.current?.currentSelectedGameObject == reloadProgressButton.gameObject)
            {
                EventSystem.current.SetSelectedGameObject(startButton.gameObject);
            }

            if (mode.Phase == SurvivalPhase.MainMenu)
            {
                RefreshPermanentStatus();
            }

            if (mode.Phase == SurvivalPhase.Settlement)
            {
                RefreshSettlement();
            }
        }

        private void HandleBack(bool pauseOnly, bool canOpenPause)
        {
            if (mode.Upgrades?.AwaitingChoice == true)
            {
                return;
            }

            if (_permanent && !pauseOnly)
            {
                _permanent = false;
                return;
            }
            if (mode.Phase == SurvivalPhase.Settlement && !pauseOnly)
            {
                mode.ReturnToMenu();
                return;
            }
            if (mode.Phase != SurvivalPhase.Playing)
            {
                return;
            }

            if (_effects)
            {
                _effects = false;
                return;
            }
            if (_confirmEnd)
            {
                _confirmEnd = false;
                return;
            }
            if (_pauseMenu)
            {
                Resume();
                return;
            }
            if (canOpenPause)
            {
                _pauseMenu = true;
                mode.SetPaused(this, true);
            }
        }

        private void Resume()
        {
            if (mode.Upgrades?.AwaitingChoice == true)
            {
                return;
            }

            _pauseMenu = _confirmEnd = _effects = false;
            mode.SetPaused(this, false);
        }

        private void RefreshChoices()
        {
            var service = mode.Upgrades;
            _displayChoiceId = service.ChoiceId;
            _displayChoices = service.Choices.Length == 0 ? new string[]
            {
                null
            } : service.Choices.Select(x => x.Data.Id).ToArray();
            upgradeTitle.text = "等级 " + mode.Progress.Level + "  ·  选择强化";
            for (int i = 0; i < choiceButtons.Length; i++)
            {
                bool available = i < _displayChoices.Length;
                choiceButtons[i].gameObject.SetActive(available);
                if (!available)
                {
                    continue;
                }
                // 候选不足三项时仍居中排列；一项也必须确认，不能自动跳过升级。
                ((RectTransform)choiceButtons[i].transform).anchoredPosition = new Vector2((i - (_displayChoices.Length - 1) * 0.5f) * 350, -35);
                string id = _displayChoices[i];
                if (id == null)
                {
                    choiceTexts[i].text = "金币奖励\n\n+" + service.FallbackGold + " 金币";
                    continue;
                }
                var title = upgradeTitles.FirstOrDefault(x => x.Upgrade != null && x.Upgrade.Data.Id == id);
                var definition = mode.CombatSession.Runtime.Catalog.Get<GrowthDefinition>(id);
                int level = mode.Growth.GetLevel(id);
                string step = string.IsNullOrEmpty(definition.UnlockWeapon) ? "\n\n升至 " + (level + 1) + " 级" : "";
                choiceTexts[i].text = (title?.Title ?? id) + "\n\n" + Describe(definition) + step;
            }
        }

        private string Describe(GrowthDefinition growth) => DescribeGrowth(mode.CombatSession.Runtime.Catalog, growth, mode.Growth.GetLevel(growth.Id));

        public static string DescribeGrowth(CombatCatalog catalog, GrowthDefinition growth, int level = 0)
        {
            if (!string.IsNullOrEmpty(growth.UnlockWeapon))
            {
                string skill = catalog.Get<WeaponDefinition>(growth.UnlockWeapon).Skill;
                var ammunition = catalog.All<AmmunitionDefinition>().First(x => x.Skill == skill);
                string text = ammunition.Kind == AmmunitionKind.Fire ? "命中燃烧，持续伤害" :
                    ammunition.Kind == AmmunitionKind.Electric ? "命中附加电弧与僵直\n命中标记者触发连锁" :
                    ammunition.Kind == AmmunitionKind.Frost ? "命中减速，低概率冻结" :
                    ammunition.Kind == AmmunitionKind.Armor ? "贯穿敌人，伤害递减" : "首次命中造成范围爆炸";
                // 解锁也可能带有正式属性收益（如穿甲伤害与射程）；与专属强化共用配置描述。
                var benefits = catalog.Get<BuffDefinition>(growth.Buff).Modifiers.Select(x => DescribeModifier(catalog, x)).ToArray();
                if (benefits.Length > 0)
                {
                    text += "\n" + string.Join("\n", benefits);
                }

                return text + "\n本局只能选择一种弹药";
            }
            if (growth.Policy == GrowthPolicy.IntervalToFrequency)
            {
                return "攻击间隔 −" + growth.IntervalReductionPerLevel.ToString("0.##") + " 秒";
            }

            if (growth.Policy == GrowthPolicy.IntervalToFrequencyPercent)
            {
                double current = growth.BaseInterval / (growth.BaseInterval - growth.IntervalReductionPerLevel * level);
                double next = growth.BaseInterval / (growth.BaseInterval - growth.IntervalReductionPerLevel * (level + 1));
                return "基础射速 +" + ((next - current) * 100).ToString("0.##") + "%";
            }
            return string.Join("\n", catalog.Get<BuffDefinition>(growth.Buff).Modifiers.Select(x => DescribeModifier(catalog, x)));
        }

        public static string DescribeModifier(CombatCatalog catalog, ModifierDefinition modifier)
        {
            if (modifier.Stat == AmmoStats.BlastKnockback && modifier.Value > 0)
            {
                return "爆炸击退敌人";
            }

            if (modifier.Operation == ModifierOperation.IndependentReduction)
            {
                return "受到伤害减少 " + (modifier.Value * 100).ToString("0.##") + "%";
            }

            var stat = catalog.Get<StatDefinition>(modifier.Stat);
            bool percentage = modifier.Operation == ModifierOperation.Percent || stat.Unit == "ratio";
            string value = (modifier.Value * (percentage ? 100 : 1)).ToString("0.##");
            string unit = percentage ? "%" : stat.Unit == "seconds" ? " 秒" :
                stat.Role == StatRole.ProjectileCount ? " 发" : stat.Unit == "count" ? " 次" : "";
            return StatName(stat) + (modifier.Value >= 0 ? " +" : " ") + value + unit;
        }

        public static string StatName(StatDefinition stat)
        {
            switch (stat.Id)
            {
                case AmmoStats.BurnDuration:
                    return "燃烧时间";
                case AmmoStats.BurnDamage:
                    return "燃烧伤害";
                case AmmoStats.ShockDuration:
                    return "僵直时间";
                case AmmoStats.ArcCharges:
                    return "电弧触发次数";
                case AmmoStats.LightningDamage:
                    return "闪电伤害倍率";
                case AmmoStats.FrostDuration:
                    return "减速时间";
                case AmmoStats.FrostSlow:
                    return "减速比例";
                case AmmoStats.FreezeChance:
                    return "冻结概率";
                case AmmoStats.FreezeDuration:
                    return "冻结时间";
                case AmmoStats.PierceLoss:
                    return "每次穿透衰减";
                case AmmoStats.BlastRadius:
                    return "爆炸半径";
                case AmmoStats.BlastDamage:
                    return "爆炸伤害倍率";
                case AmmoStats.BlastKnockback:
                    return "爆炸击退";
                case AmmoStats.KnockbackDuration:
                    return "击退时间";
                case AmmoStats.KnockbackSpeed:
                    return "击退速度";
                default:
                    return StatName(stat.Role);
            }
        }

        public static string StatName(StatRole role)
        {
            switch (role)
            {
                case StatRole.Attack:
                    return "伤害";
                case StatRole.AttackFrequency:
                    return "射速";
                case StatRole.ProjectileCount:
                    return "每次弹数";
                case StatRole.ExtraPierce:
                    return "额外穿透";
                case StatRole.MaxHealth:
                    return "最大生命";
                case StatRole.MoveSpeed:
                    return "移动速度";
                case StatRole.PickupRadius:
                    return "拾取半径";
                case StatRole.Range:
                    return "射程";
                case StatRole.ProjectileSpeed:
                    return "弹体速度";
                case StatRole.CritChance:
                    return "暴击率";
                case StatRole.CritMultiplier:
                    return "暴击倍率";
                case StatRole.Defense:
                    return "防御";
                default:
                    return role.ToString();
            }
        }

        private void Show(View next)
        {
            _commands.Invalidate();
            _view = next;
            mainPanel.SetActive(next == View.Main);
            hudPanel.SetActive(mode.Phase == SurvivalPhase.Playing);
            pausePanel.SetActive(next == View.Pause);
            confirmPanel.SetActive(next == View.ConfirmEnd);
            upgradePanel.SetActive(next == View.Upgrade);
            settlementPanel.SetActive(next == View.Settlement);
            if (permanentPanel != null)
            {
                permanentPanel.SetActive(next == View.Permanent);
            }

            effects.SetContext(mode.Phase == SurvivalPhase.Playing, next == View.Hud, next == View.Effects);
            skillHUD.SetContext(mode.Phase == SurvivalPhase.Playing);
            if (next == View.Settlement)
            {
                RefreshSettlement();
            }

            if (next != View.Upgrade)
            {
                _displayChoiceId = -1;
            }

            Button first = next == View.Main ? startButton : next == View.Pause ? continueButton : next == View.ConfirmEnd ? cancelButton :
                            next == View.Upgrade ? choiceButtons[0] : next == View.Settlement ? (mode.SettlementPending ? saveSettlementButton : retryButton) :
                            next == View.Permanent ? permanentView.FirstButton : next == View.Effects ? effects.FirstButton : null;
            if (next == View.Main && !mode.CanStart)
            {
                first = reloadProgressButton;
            }

            if (next == View.Main)
            {
                RefreshPermanentStatus();
            }

            if (mode.Phase == SurvivalPhase.Playing)
            {
                RefreshHealth();
                RefreshProgress();
                RefreshClock();
                RefreshEncounter();
            }
            EventSystem.current?.SetSelectedGameObject(first != null ? first.gameObject : null);
        }

        private void RefreshHealth()
        {
            var player = mode.PlayerCombat?.Runtime;
            if (mode.Phase != SurvivalPhase.Playing || player == null)
            {
                return;
            }

            healthText.text = "生命  " + player.Health.ToString("0.#");
            healthBar.value = (float)(player.Health / player.MaximumHealth);
        }

        private void RefreshProgress()
        {
            var progress = mode.Progress;
            if (mode.Phase != SurvivalPhase.Playing || progress == null)
            {
                return;
            }

            experienceText.text = "等级 " + progress.Level;
            experienceBar.value = Mathf.Clamp01((float)((double)progress.CurrentExperience / progress.NextLevelExperience));
            killsText.text = "击杀  " + progress.Kills;
            goldText.text = "金币  " + progress.Gold;
        }

        private void RefreshClock()
        {
            if (mode.Phase == SurvivalPhase.Playing)
            {
                runText.text = FormatTime(mode.SurvivalSeconds);
            }
        }

        private void RefreshEncounter()
        {
            if (mode.Phase != SurvivalPhase.Playing)
            {
                return;
            }

            roundText.text = "第 " + (mode.Enemies.Waves?.Round ?? 1) + " 轮";
            var boss = mode.Enemies.Boss?.Combat;
            bool showBoss = boss != null && boss.Target.IsAlive;
            bossHud.SetActive(showBoss);
            if (showBoss)
            {
                bossText.text = "首领";
                bossBar.value = (float)(boss.Runtime.Health / boss.Runtime.MaximumHealth);
            }
        }

        private void RefreshSettlement()
        {
            var p = mode.Progress;
            if (p == null)
            {
                return;
            }

            settlementText.text = (p.EndReason == RunEndReason.Defeated ? "生命耗尽" : "主动结束") + "\n\n存活时间     " + FormatTime(p.SurvivalSeconds) +
                            "\n等级     " + p.Level + "\n击杀     " + p.Kills + "\n精英     " + p.EliteKills + "\n首领     " + p.BossKills +
                            "\n" + (mode.SettlementPending ? "待保存金币" : "带出金币") + "     " + p.Gold +
                            "\n余额     " + (mode.SettlementBalance?.ToString() ?? "—");
            bool wasRetry = saveSettlementButton.gameObject.activeSelf;
            saveSettlementButton.gameObject.SetActive(mode.SettlementPending);
            settlementStatusText.text = mode.SettlementPending ? "保存失败，请重试" : "";
            settlementStatusText.gameObject.SetActive(mode.SettlementPending);
            if (wasRetry && !mode.SettlementPending && _view == View.Settlement)
            {
                EventSystem.current?.SetSelectedGameObject(retryButton.gameObject);
            }
        }

        private void RefreshPermanentStatus()
        {
            var progress = mode.Permanent;
            bool ready = progress?.IsReady == true;
            walletText.text = "永久金币  " + (ready ? progress.State.Gold.ToString() : "—");
            progressStatusText.text = ready ? progress.Notice : "存档读取失败，请重试";
            progressStatusText.gameObject.SetActive(!string.IsNullOrEmpty(progressStatusText.text));
        }

        public static string FormatTime(double seconds)
        {
            long total = (long)Math.Max(0, seconds);
            return (total / 60).ToString("00") + ":" + (total % 60).ToString("00");
        }

        private void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void OnDestroy()
        {
            _subscriptions?.Dispose();
            _backInput?.Dispose();
            _pauseInput?.Dispose();
            if (_font != null)
            {
                Destroy(_font);
            }
        }
    }
}
