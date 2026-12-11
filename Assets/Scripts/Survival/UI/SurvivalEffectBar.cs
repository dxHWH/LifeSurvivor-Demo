using System;
using System.Collections.Generic;
using System.Linq;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using EventBus = GamePlayArchitecture.EventSystem;

namespace LifeSurvivor
{
    /// <summary>HUD 与暂停详情共用的薄视图。只缓存控件及焦点键，每次通知重新读取唯一效果和成长数据。</summary>
    public sealed class SurvivalEffectBar : MonoBehaviour
    {
        [SerializeField]
        private ATopDownGameMode mode;
        [SerializeField]
        private SurvivalUITheme theme;
        [SerializeField]
        private SurvivalEffectPresentation presentation;
        [SerializeField]
        private SurvivalGrowthSettings growthSettings;
        [SerializeField]
        private SurvivalEffectSlot slotPrefab;
        [SerializeField]
        private ScrollRect hudScroll;
        [SerializeField]
        private ScrollRect detailScroll;
        [SerializeField]
        private RectTransform hudContent;
        [SerializeField]
        private RectTransform detailContent;
        [SerializeField]
        private GameObject detailPanel;
        [SerializeField]
        private GameObject tooltip;
        [SerializeField]
        private Text detailTitle;
        [SerializeField]
        private Text detailBody;
        [SerializeField]
        private Text tooltipTitle;
        [SerializeField]
        private Text tooltipBody;
        [SerializeField]
        private Button backButton;
        private readonly Dictionary<string, SurvivalEffectSlot> _hud = new Dictionary<string, SurvivalEffectSlot>();
        private readonly Dictionary<string, SurvivalEffectSlot> _details = new Dictionary<string, SurvivalEffectSlot>();
        private readonly List<SurvivalEffectSlot> _hudPool = new List<SurvivalEffectSlot>();
        private readonly List<SurvivalEffectSlot> _detailPool = new List<SurvivalEffectSlot>();
        private readonly List<SurvivalEffectSlot> _detailOrder = new List<SurvivalEffectSlot>();
        private UIEventSubscriptions _subscriptions;
        private EventBus _bus;
        private Font _font;
        private RunProgress _run;
        private long _activation;
        private bool _playing;
        private bool _hoverAllowed;
        private bool _inspecting;
        private string _selected;
        private const int Columns = 7;
        private const float Step = 44;
        private const float CellHeight = 40;

        public Button BackButton => backButton;

        public Button FirstButton => _detailOrder.Count > 0 ? _detailOrder[0].Button : backButton;

        public void Initialize(Font font)
        {
            _font = font;
        }

        private void OnEnable()
        {
            _bus = EventBus.Instance;
            if (_bus == null)
            {
                return;
            }

            _subscriptions = new UIEventSubscriptions(_bus);
            _subscriptions.Listen<InspectCommand>(OnInspect);
        }

        private void OnDisable()
        {
            ++_activation;
            _subscriptions?.Dispose();
            _subscriptions = null;
            ClearViews();
            _run = null;
        }

        public void SetContext(bool playing, bool hoverAllowed, bool inspecting)
        {
            if (_playing != playing || _hoverAllowed != hoverAllowed || _inspecting != inspecting)
            {
                ++_activation;
            }

            _playing = playing;
            _hoverAllowed = hoverAllowed;
            _inspecting = inspecting;
            if (!ReferenceEquals(_run, mode.Progress))
            {
                ++_activation;
                ClearViews();
                _run = mode.Progress;
            }
            hudScroll.gameObject.SetActive(playing);
            detailPanel.SetActive(playing && inspecting);
            tooltip.SetActive(false);
            if (!playing)
            {
                ClearViews();
                return;
            }
            Refresh();
        }

        private List<SurvivalEffectRow> Read()
        {
            var runtime = mode.CombatSession?.Runtime;
            var buffs = mode.PlayerCombat?.Runtime?.Buffs;
            if (!_playing || runtime == null || buffs == null || mode.Phase != SurvivalPhase.Playing)
            {
                return new List<SurvivalEffectRow>();
            }

            return SurvivalEffectReader.Read(buffs.GetActiveEffects(),
                            growthSettings.RunUpgrades.Select(x => runtime.Catalog.Get<GrowthDefinition>(x.Data.Id)),
                            growthSettings.Permanent.Select(x => runtime.Catalog.Get<GrowthDefinition>(x.Data.Id)),
                            mode.Growth.RunLevels, mode.Growth.PermanentLevels)
                            .OrderBy(x => x.SortGroup).ThenBy(x => presentation.Find(x.BuffId)?.Negative == true ? 0 : 1).ToList();
        }

        public void Refresh(long changedHandle = 0)
        {
            if (!_playing || _font == null)
            {
                return;
            }

            var rows = Read();
            var hudRows = SurvivalEffectReader.HudRows(rows);
            double now = mode.CombatSession.Runtime.Time;
            PaintRows(hudRows, _hud, _hudPool, hudContent, false, now, changedHandle);
            float fullHeight = RowsHeight(hudRows.Count);
            ((RectTransform)hudScroll.transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Math.Min(fullHeight, 128));
            hudScroll.vertical = fullHeight > 128;
            if (_inspecting)
            {
                PaintRows(rows, _details, _detailPool, detailContent, true, now, changedHandle);
                _detailOrder.Clear();
                _detailOrder.AddRange(rows.Select(x => _details[x.Key]));
                WireNavigation();
                if (_selected == null || !rows.Any(x => x.Key == _selected))
                {
                    _selected = rows.FirstOrDefault()?.Key;
                }
            }
            // 暂停页中的专属强化格不在 HUD 重复占位，返回时不留下已隐藏格子的悬浮说明。
            var selected = (_inspecting ? rows : hudRows).FirstOrDefault(x => x.Key == _selected);
            if (selected != null)
            {
                ShowDescription(selected, now);
            }
            else
            {
                _selected = null;
                tooltip.SetActive(false);
                detailTitle.text = detailBody.text = "";
            }
        }

        private static float RowsHeight(int count) => count == 0 ? 0 : ((count + Columns - 1) / Columns - 1) * Step + CellHeight;

        private void PaintRows(List<SurvivalEffectRow> rows, Dictionary<string, SurvivalEffectSlot> shown,
            List<SurvivalEffectSlot> pool, RectTransform content, bool detail, double now, long changedHandle)
        {
            var keys = new HashSet<string>(rows.Select(x => x.Key));
            foreach (var key in shown.Keys.Where(x => !keys.Contains(x)).ToArray())
            {
                var old = shown[key];
                shown.Remove(key);
                old.Retire();
            }
            content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, RowsHeight(rows.Count));
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                bool fresh = !shown.TryGetValue(row.Key, out var slot);
                if (fresh)
                {
                    slot = pool.FirstOrDefault(x => !x.gameObject.activeSelf);
                    if (slot == null)
                    {
                        slot = Instantiate(slotPrefab, content, false);
                        pool.Add(slot);
                    }
                    slot.Bind(this, row.Key, detail, _font);
                    shown.Add(row.Key, slot);
                }
                slot.Rect.anchoredPosition = new Vector2(i % Columns * Step, -i / Columns * Step);
                slot.Paint(row, presentation.Find(row.BuffId), theme, now,
                    fresh || row.AffectedBy(changedHandle));
                var navigation = slot.Button.navigation;
                navigation.mode = detail ? Navigation.Mode.Explicit : Navigation.Mode.None;
                slot.Button.navigation = navigation;
            }
        }

        private void WireNavigation()
        {
            for (int i = 0; i < _detailOrder.Count; i++)
            {
                var nav = new Navigation
                {
                    mode = Navigation.Mode.Explicit
                };
                nav.selectOnLeft = i % Columns > 0 ? _detailOrder[i - 1].Button : null;
                nav.selectOnRight = i % Columns < Columns - 1 && i + 1 < _detailOrder.Count ? _detailOrder[i + 1].Button : null;
                nav.selectOnUp = i >= Columns ? _detailOrder[i - Columns].Button : null;
                nav.selectOnDown = i + Columns < _detailOrder.Count ? _detailOrder[i + Columns].Button : backButton;
                _detailOrder[i].Button.navigation = nav;
            }
            backButton.navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = FirstButton
            };
        }

        public void RequestInspect(SurvivalEffectSlot slot, bool show, bool detail)
        {
            if (_bus == null || !isActiveAndEnabled || !_playing || (detail ? !_inspecting : !_hoverAllowed))
            {
                return;
            }

            _bus.Trigger(new InspectCommand(this, _activation, _run, slot, slot.Key, show, detail));
        }

        private void OnInspect(InspectCommand command)
        {
            if (command.Target != this || command.Activation != _activation || !ReferenceEquals(command.Run, _run) ||
                !ReferenceEquals(_run, mode.Progress) || mode.Phase != SurvivalPhase.Playing || !_playing ||
                (command.Detail ? !_inspecting : !_hoverAllowed))
            {
                return;
            }

            var slots = command.Detail ? _details : _hud;
            if (command.Key == null || !slots.TryGetValue(command.Key, out var slot) || slot != command.Slot)
            {
                return;
            }

            if (!command.Show)
            {
                if (!_inspecting && _selected == command.Key)
                {
                    _selected = null;
                    tooltip.SetActive(false);
                }
                return;
            }
            _selected = command.Key;
            var row = Read().FirstOrDefault(x => x.Key == _selected);
            if (row == null)
            {
                return;
            }

            if (command.Detail)
            {
                Reveal(slot);
            }

            ShowDescription(row, mode.CombatSession.Runtime.Time);
        }

        private void Reveal(SurvivalEffectSlot slot)
        {
            float height = detailScroll.viewport.rect.height;

            float contentHeight = detailContent.rect.height;
            if (contentHeight <= height)
            {
                return;
            }

            float top = -slot.Rect.anchoredPosition.y;

            float offset = detailContent.anchoredPosition.y;
            if (top < offset)
            {
                offset = top;
            }
            else if (top + CellHeight > offset + height)
            {
                offset = top + CellHeight - height;
            }

            detailContent.anchoredPosition = new Vector2(0, Mathf.Clamp(offset, 0, contentHeight - height));
        }

        private void ShowDescription(SurvivalEffectRow row, double now)
        {
            var entry = presentation.Find(row.BuffId);
            string title = entry?.Name;
            if (string.IsNullOrWhiteSpace(title))
            {
                title = "持续效果";
            }

            string body = Describe(row, entry, now);
            if (_inspecting)
            {
                detailTitle.text = title;
                detailBody.text = body;
                tooltip.SetActive(false);
            }
            else if (_hoverAllowed && _selected == row.Key)
            {
                tooltipTitle.text = title;
                tooltipBody.text = body;
                tooltip.SetActive(true);
                // 提示贴在状态栏下方，不覆盖原生命/经验区；过长内容在暂停详情中查看。
                var rect = (RectTransform)tooltip.transform;
                rect.anchoredPosition = new Vector2(24, -(140 + ((RectTransform)hudScroll.transform).rect.height + 8));
            }
        }

        private string Describe(SurvivalEffectRow row, SurvivalEffectPresentation.Entry entry, double now)
        {
            var lines = new List<string>();
            if (row.Kind == SurvivalEffectKind.Ammunition)
            {
                lines.Add("合计 " + row.AmmunitionLevel + "级");
            }
            else if (row.Growth != null)
            {
                lines.Add((row.Kind == SurvivalEffectKind.RunUpgrade ? "本局" : "永久") + "  " + row.Level + "级");
                if (row.Effects.Length == 0)
                {
                    lines.Add(row.Level == 0 ? "尚未选择" : "当前未生效");
                }
                else if (row.Growth.Policy == GrowthPolicy.IntervalToFrequency)
                {
                    lines.Add("攻击间隔累计缩短 " + (row.Growth.IntervalReductionPerLevel * row.Level).ToString("0.##") + " 秒");
                }
            }
            if (!string.IsNullOrWhiteSpace(entry?.Description))
            {
                lines.Add(entry.Description);
            }
            // HUD 只保留当前效果摘要，逐项专属等级在原暂停详情页查看。
            if (_inspecting)
            {
                foreach (var upgrade in row.RelatedUpgrades)
                {
                    lines.Add((presentation.Find(upgrade.BuffId)?.Name ?? "专属强化") + "  " + upgrade.Level + "级");
                }
            }

            if (row.Effects.Length > 1)
            {
                lines.Add("独立生效 " + row.Effects.Length + " 份" + (row.Timed ? "；下一份将在 " + SurvivalEffectReader.Duration(row.ExpiresAt - now) + "后结束" : ""));
            }
            else if (row.Timed)
            {
                lines.Add("剩余 " + SurvivalEffectReader.Duration(row.ExpiresAt - now));
            }

            var catalog = mode.CombatSession.Runtime.Catalog;
            foreach (var effect in row.Effects)
            {
                if (row.Effects.Length > 1 && effect.Definition.Lifetime == BuffLifetime.Timed)
                {
                    lines.Add("此份剩余 " + SurvivalEffectReader.Duration(effect.ExpiresAt - now));
                }

                if (effect.Definition.Invulnerable)
                {
                    lines.Add("免受伤害");
                }

                if (effect.Charges > 0)
                {
                    lines.Add("剩余 " + effect.Charges + " 次");
                }

                if (row.Growth?.Policy == GrowthPolicy.IntervalToFrequency)
                {
                    continue;
                }

                foreach (var modifier in effect.Definition.Modifiers)
                {
                    lines.Add(SurvivalUI.DescribeModifier(catalog, modifier));
                }
            }
            return string.Join("\n", lines);
        }

        private void ClearViews()
        {
            foreach (var slot in _hudPool.Concat(_detailPool))
            {
                slot.ResetView();
            }

            _hud.Clear();
            _details.Clear();
            _detailOrder.Clear();
            _selected = null;
            if (tooltip != null)
            {
                tooltip.SetActive(false);
            }

            if (hudContent != null)
            {
                hudContent.anchoredPosition = Vector2.zero;
            }

            if (detailContent != null)
            {
                detailContent.anchoredPosition = Vector2.zero;
            }
        }

        private sealed class InspectCommand : AbstractEventArgs
        {
            public readonly SurvivalEffectBar Target;
            public readonly long Activation;
            public readonly RunProgress Run;
            public readonly SurvivalEffectSlot Slot;
            public readonly string Key;
            public readonly bool Show;
            public readonly bool Detail;

            public InspectCommand(SurvivalEffectBar target, long activation, RunProgress run, SurvivalEffectSlot slot, string key, bool show, bool detail)
            {
                Target = target;
                Activation = activation;
                Run = run;
                Slot = slot;
                Key = key;
                Show = show;
                Detail = detail;
                Priority = Priority.Logic;
            }
        }
    }
}
