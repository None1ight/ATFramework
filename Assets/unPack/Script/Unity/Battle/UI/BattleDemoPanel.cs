using System;
using System.Text;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using QFramework;
using UnityEngine;
using UnityEngine.UI;

namespace ATFramework.Unity.Battle.UI
{
    public sealed class BattleDemoPanelData : UIPanelData { public BattleDemoController Controller; }

    /// <summary>UIKit owns panel lifetime; generated prefab owns all layout and serialized widget bindings.</summary>
    public sealed partial class BattleDemoPanel : UIPanel
    {
        public Text Header, Timeline, Party, Detail, Hint, EventLog, ModalTitle, ModalBody;
        public GameObject BattleControls, TimelineArea, Modal;
        public RectTransform BottomHud;
        public Button MoveButton, AttackButton, MagicButton, DefendButton, WaitButton, CancelButton, ConfirmButton;
        public Button ContinueButton, RetryButton, RestartButton, ModalCloseButton;
        public GameObject MagicListArea;
        public Button FireballButton;
        public Text MagicListText;
        public Text[] ActorLabels = new Text[4];
        public Image[] ActorHealthFills = new Image[4];
        public Text[] ActorHealthTexts = new Text[4];
        public Text[] ActorStateLabels = new Text[4];
        public const float ActorLabelWidth = 164;
        public const float ActorLabelHeight = 38;
        private BattleDemoController controller;
        private Font runtimeFont;
        private sealed class DamageNumber { public Text Label; public Vector3 World; public float Age; }
        private readonly List<DamageNumber> damageNumbers = new List<DamageNumber>();
        private readonly List<Rect> placedActorLabelRects = new List<Rect>();
        private readonly List<Button> abilityButtons = new List<Button>();
        private string[] abilityIds = Array.Empty<string>();
        private const float AbilityButtonWidth = 270, AbilityButtonGap = 12, AbilityRowHeight = 62;
        public int AbilityButtonCount => abilityIds.Length;
        public Button GetAbilityButton(string abilityId)
        { var index = Array.IndexOf(abilityIds, abilityId); return index < 0 ? null : abilityButtons[index]; }
        public int ActiveDamageNumberCount => damageNumbers.Count;
        public bool IsBound => controller != null && isActiveAndEnabled;
        public bool IsBoundTo(BattleDemoController value) => controller == value;

        protected override void OnInit(IUIData uiData = null)
        {
            runtimeFont = Font.CreateDynamicFontFromOSFont(new[] { "PingFang SC", "Arial Unicode MS", "Microsoft YaHei", "Noto Sans CJK SC", "Arial" }, 26);
            if (runtimeFont) foreach (var text in GetComponentsInChildren<Text>(true)) text.font = runtimeFont;
            // 旧 Move/Confirm 序列化引用保留，正常自由态不再作为必经入口。
            Bind(AttackButton, () => controller.ExecuteCommand(BattleDemoSelection.Attack));
            Bind(MagicButton, () => controller.OpenMagicList());
            Bind(DefendButton, () => controller.ExecuteCommand(BattleDemoSelection.Defend));
            Bind(WaitButton, () => controller.ExecuteCommand(BattleDemoSelection.Wait));
            Bind(CancelButton, () => controller.CancelSelection());
            Bind(ConfirmButton, () => controller.ConfirmSelection());
            Bind(ContinueButton, () => controller.ContinueAfterVictory());
            Bind(RetryButton, () => controller.RetryBattle());
            Bind(RestartButton, () => controller.DebugResetDemo());
            Bind(ModalCloseButton, () => controller.CloseModal());
        }

        protected override void OnOpen(IUIData uiData = null)
        { controller = (uiData as BattleDemoPanelData)?.Controller; Refresh(); }

        private void Bind(Button button, Action action)
        { button.onClick.AddListener(() => { if (!controller) return; controller.NotifyUiInteraction(); action(); }); }

        public void Refresh()
        {
            if (!controller) return;
            var snapshot = controller.Snapshot;
            var battle = controller.Mode == BattleDemoMode.Battle || controller.Mode == BattleDemoMode.Result;
            if (BottomHud) BottomHud.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, battle ? 280 : 72);
            Header.text = controller.RegionName + " · " + controller.ModeLabel + (battle && snapshot != null ? "    当前 AT " + snapshot.At : "") +
                (controller.Paused ? "    [已暂停]" : "");
            BattleControls.SetActive(controller.Mode == BattleDemoMode.Battle);
            TimelineArea.SetActive(battle);
            Party.text = controller.PartySummary;
            Hint.text = controller.HelpText;
            Detail.text = controller.SelectionSummary;
            EventLog.text = controller.DebugVisible ? controller.EventLogText : "";
            var canChoose = controller.CanAcceptBattleInput;
            var free = controller.InteractionState == BattleDemoInteractionState.FreePosition;
            var list = controller.InteractionState == BattleDemoInteractionState.MagicList;
            var aim = controller.InteractionState == BattleDemoInteractionState.GroundAim || controller.InteractionState == BattleDemoInteractionState.ActorAim;
            MoveButton.gameObject.SetActive(false);
            AttackButton.gameObject.SetActive(free); MagicButton.gameObject.SetActive(free);
            DefendButton.gameObject.SetActive(free); WaitButton.gameObject.SetActive(free);
            CancelButton.gameObject.SetActive(!free);
            ConfirmButton.gameObject.SetActive(aim);
            MagicListArea.SetActive(list);
            AttackButton.interactable = canChoose && controller.CanConfirm;
            DefendButton.interactable = WaitButton.interactable = canChoose && controller.TurnDraft != null && !controller.TurnDraft.PositionOccupied;
            CancelButton.interactable = canChoose;
            MagicButton.interactable = canChoose && controller.AvailableAbilities.Count > 0;
            ConfirmButton.interactable = aim && controller.CanConfirm;
            RefreshAbilities(list, canChoose);
            if (list && snapshot?.DecisionActorId != null)
            {
                var caster = snapshot.GetActor(snapshot.DecisionActorId.Value);
                MagicListText.text = "技能列表 · 当前 EP " + caster.Ep + "/" + caster.Attributes.MaxEp + "    W/S 选择 · J/Enter 瞄准";
            }
            Colorize(AttackButton, free);
            if (snapshot != null && battle)
            {
                var text = new StringBuilder("AT 时间轴（实际）\n\n");
                if (snapshot.DecisionActorId.HasValue)
                    text.Append("> ").Append(snapshot.GetActor(snapshot.DecisionActorId.Value).Definition.DisplayName).Append("  当前\n");
                var count = 0;
                foreach (var entry in snapshot.Timeline)
                {
                    if (count++ >= 8) break;
                    text.Append(entry.Kind == BattleTimelineKind.CastComplete ? "◇ " :
                        entry.Kind == BattleTimelineKind.StatusTick || entry.Kind == BattleTimelineKind.BuffTick ? "＊ " : "· ")
                        .Append(snapshot.GetActor(entry.ActorId).Definition.DisplayName).Append("\n  ")
                        .Append(entry.At).Append(entry.Kind == BattleTimelineKind.CastComplete ? "  吟唱完成\n" :
                            entry.Kind == BattleTimelineKind.StatusTick || entry.Kind == BattleTimelineKind.BuffTick ? "  状态生效\n" :
                            entry.Kind == BattleTimelineKind.BuffExpire ? "  Buff 到期\n" : "  就绪\n");
                }
                Timeline.text = text.ToString();
                RefreshTimeline(snapshot);
            }
            RefreshModal();
            RefreshActorLabels();
        }

        private void RefreshAbilities(bool listVisible, bool canChoose)
        {
            var abilities = controller.AvailableAbilities;
            abilityIds = abilities.Select(ability => ability.AbilityId).ToArray();
            // 沿用 writer 绑定的按钮作为模板，只在现有面板父节点中扩展真实授予的技能。
            while (abilityButtons.Count < abilities.Count)
            {
                var index = abilityButtons.Count;
                var button = index == 0 ? FireballButton : Instantiate(FireballButton, FireballButton.transform.parent);
                button.onClick.RemoveAllListeners();
                Bind(button, () => { if (index < abilityIds.Length) controller.ChooseAbility(abilityIds[index]); });
                abilityButtons.Add(button);
            }
            var area = (RectTransform)MagicListArea.transform;
            var width = Mathf.Max(AbilityButtonWidth, area.rect.width);
            var columns = Mathf.Max(1, Mathf.FloorToInt((width + AbilityButtonGap) / (AbilityButtonWidth + AbilityButtonGap)));
            var rows = Mathf.Max(1, Mathf.CeilToInt(abilities.Count / (float)columns));
            var extraHeight = listVisible && abilities.Count > 1 ? rows * AbilityRowHeight + 54 - 66 : 0;
            area.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 66 + extraHeight);
            if (BottomHud && controller.Mode == BattleDemoMode.Battle)
                BottomHud.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 280 + extraHeight);
            var controls = (RectTransform)BattleControls.transform;
            controls.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 210 + extraHeight);
            var detail = (RectTransform)Detail.transform;
            detail.anchoredPosition = new Vector2(detail.anchoredPosition.x, -70 - extraHeight);
            var resources = (RectTransform)MagicListText.transform;
            resources.anchorMin = new Vector2(0, 1); resources.anchorMax = Vector2.one;
            resources.anchoredPosition = abilities.Count <= 1 ? new Vector2(290, -6) : new Vector2(0, -rows * AbilityRowHeight);
            resources.sizeDelta = new Vector2(abilities.Count <= 1 ? -300 : 0, 54);
            for (var index = 0; index < abilityButtons.Count; index++)
            {
                var button = abilityButtons[index];
                button.gameObject.SetActive(index < abilities.Count);
                if (index >= abilities.Count) continue;
                var ability = abilities[index];
                button.name = "Ability_" + ability.AbilityId;
                var rect = (RectTransform)button.transform;
                rect.anchoredPosition = new Vector2(index % columns * (AbilityButtonWidth + AbilityButtonGap), -(index / columns) * AbilityRowHeight);
                rect.sizeDelta = new Vector2(AbilityButtonWidth, 54);
                button.GetComponentInChildren<Text>(true).text = (controller.HighlightedAbilityId == ability.AbilityId ? "▶ " : "") +
                    ability.DisplayName + " · EP " + ability.EpCost;
                button.interactable = canChoose;
                Colorize(button, controller.HighlightedAbilityId == ability.AbilityId);
            }
            if (abilityButtons.Count == 0) FireballButton.gameObject.SetActive(false);
        }

        private static void Colorize(Button button, bool selected)
        {
            if (button.targetGraphic) button.targetGraphic.color = selected ? new Color(0.32f, 0.43f, 0.58f, 1) : new Color(0.15f, 0.19f, 0.25f, 1);
        }

        private void RefreshModal()
        {
            var result = controller.Mode == BattleDemoMode.Result;
            var investigate = controller.Mode == BattleDemoMode.Investigation;
            var reset = controller.ResetConfirmation;
            var fault = controller.Mode == BattleDemoMode.Fault;
            Modal.SetActive(result || investigate || reset || fault);
            var victory = result && controller.Snapshot?.Result?.Outcome == BattleOutcome.Victory;
            ContinueButton.gameObject.SetActive(victory && !reset);
            RetryButton.gameObject.SetActive(result && !victory && !reset);
            RestartButton.gameObject.SetActive(result || reset || fault);
            ModalCloseButton.gameObject.SetActive(investigate || reset);
            ModalTitle.text = reset ? "重新开始 Demo？" : investigate ? controller.InvestigationTitle : fault ? "准备或运行失败" : victory ? "战斗胜利" : "队伍全灭";
            ModalBody.text = reset ? "本次进度和调查标记将重置。" : investigate ?
                controller.InvestigationText + "\n\nE / Enter / Esc 关闭" :
                fault ? controller.LastMessage : controller.PartySummary + (victory ? "\n保留剩余 HP / EP，确认后继续探索。" : "\n重试恢复同一开战快照，调查记录保留。");
        }

        private void LateUpdate() { RefreshActorLabels(); TickDamageNumbers(); }

        public void ShowDamage(Vector3 world, int amount) => ShowResourceNumber(world, amount, false);
        public void ShowHeal(Vector3 world, int amount) => ShowResourceNumber(world, amount, true);

        private void ShowResourceNumber(Vector3 world, int amount, bool healing)
        {
            var label = new GameObject("DamageNumber", typeof(RectTransform), typeof(Text), typeof(Outline)).GetComponent<Text>();
            label.transform.SetParent(transform, false);
            label.transform.SetSiblingIndex(Modal.transform.GetSiblingIndex());
            var rect = (RectTransform)label.transform; rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(180, 60);
            label.font = runtimeFont ? runtimeFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.text = (healing ? "+" : "−") + amount; label.fontSize = 36; label.fontStyle = FontStyle.Bold;
            label.alignment = TextAnchor.MiddleCenter; label.raycastTarget = false;
            label.color = healing ? new Color(0.45f, 1, 0.65f) : new Color(1, 0.87f, 0.42f);
            label.GetComponent<Outline>().effectDistance = new Vector2(2, -2);
            damageNumbers.Add(new DamageNumber { Label = label, World = world });
        }

        private void TickDamageNumbers()
        {
            if (!controller || !controller.ViewCamera) return;
            for (var index = damageNumbers.Count - 1; index >= 0; index--)
            {
                var number = damageNumbers[index];
                if (!controller.Paused && !(controller.Session?.IsPaused ?? false)) number.Age += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                if (!number.Label || number.Age >= 0.9f)
                { if (number.Label) Destroy(number.Label.gameObject); damageNumbers.RemoveAt(index); continue; }
                var screen = controller.ViewCamera.WorldToScreenPoint(number.World);
                RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, screen, null, out var point);
                ((RectTransform)number.Label.transform).anchoredPosition = point + Vector2.up * number.Age * 70;
                var color = number.Label.color; color.a = Mathf.Clamp01((0.9f - number.Age) / 0.3f); number.Label.color = color;
            }
        }

        public void ClearDamageNumbers()
        { foreach (var number in damageNumbers) if (number.Label) Destroy(number.Label.gameObject); damageNumbers.Clear(); }
        private void RefreshActorLabels()
        {
            if (!controller || !controller.ViewCamera) return;
            placedActorLabelRects.Clear();
            // Stable ActorId order keeps the same actor on the first row while nearby labels move up.
            for (var index = 0; index < ActorLabels.Length; index++)
            {
                var actor = controller.GetActor(index + 1);
                var label = ActorLabels[index];
                if (!label) continue;
                UpdateActorLabel(index, actor, controller.ViewCamera);
            }
        }

        protected override void OnClose()
        {
            controller = null;
            ClearDamageNumbers();
            if (runtimeFont) Destroy(runtimeFont);
        }

        public void UpdateActorLabel(int index, BattleDemoActor actor, Camera camera)
        {
            var label = ActorLabels[index];
            var visible = actor != null && actor.Root && actor.Root.activeSelf;
            label.transform.parent.gameObject.SetActive(visible);
            if (!visible) return;
            var foot = camera.WorldToViewportPoint(actor.Root.transform.position);
            if (foot.z <= 0 || foot.x < 0 || foot.x > 1 || foot.y < 0 || foot.y > 1)
            { label.transform.parent.gameObject.SetActive(false); return; }
            var screen = camera.WorldToScreenPoint(actor.Root.transform.position + Vector3.up * 2.1f);
            label.transform.parent.gameObject.SetActive(screen.z > 0);
            if (screen.z <= 0) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, screen, null, out var point);
            var root = (RectTransform)label.transform.parent;
            var viewport = ((RectTransform)transform).rect;
            var size = new Vector2(Mathf.Min(ActorLabelWidth, viewport.width - 16),
                Mathf.Min(ActorLabelHeight, viewport.height - 16));
            root.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, size.x);
            root.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, size.y);
            var bounds = PlaceActorLabel(point, size, viewport);
            root.anchoredPosition = new Vector2(bounds.center.x, bounds.yMin);
            placedActorLabelRects.Add(bounds);
            label.text = FormatActorDisplayName(actor.DisplayName, actor.View.Profile.DisplayName);
            var maximumHp = Mathf.Max(0, actor.MaxHp);
            var hp = Mathf.Clamp(actor.Hp, 0, maximumHp);
            var healthText = ActorHealthTexts[index];
            if (healthText)
            {
                healthText.text = hp + "/" + maximumHp;
            }

            var stateLabel = ActorStateLabels[index];
            if (stateLabel)
            {
                var state = "";
                if (!actor.IsAlive)
                {
                    state = "倒下";
                }
                else if (actor.Casting)
                {
                    state = "吟唱";
                }
                else if (actor.Defending)
                {
                    state = "防御";
                }

                stateLabel.text = state +
                    string.Concat(actor.Statuses.Select(status => " [" +
                        (controller?.Snapshot?.Definition.GetStatus(status.StatusId).DisplayName ?? status.StatusId) +
                        (status.Stacks > 1 ? "×" + status.Stacks : "") + "]")) +
                    string.Concat(actor.Buffs.Select(buff => " [" + buff.BuffId +
                        (buff.Layers.Count > 1 ? "×" + buff.Layers.Count : "") + "]"));
                stateLabel.color = !actor.IsAlive ? EnemyTimelineTint : CurrentTimelineTint;
            }

            var fill = ActorHealthFills[index];
            fill.color = GetActorHealthTint(actor.Definition.Team);
            fill.fillAmount = maximumHp > 0 ? (float)hp / maximumHp : 0;
        }

        public static string FormatActorDisplayName(string displayName, string characterName = null)
        {
            if (!string.IsNullOrEmpty(displayName) && displayName.Length >= 3 &&
                (displayName[0] == 'H' || displayName[0] == 'E') &&
                char.IsDigit(displayName[1]) && char.IsDigit(displayName[2]) &&
                (displayName.Length == 3 || char.IsWhiteSpace(displayName[3])))
            {
                var name = displayName.Substring(3).TrimStart();
                return string.IsNullOrEmpty(name) ? characterName ?? displayName : name;
            }

            return displayName ?? characterName ?? "";
        }

        public static Color GetActorHealthTint(BattleTeam team)
        {
            return team == BattleTeam.Player ? PlayerTimelineTint : EnemyTimelineTint;
        }

        private Rect PlaceActorLabel(Vector2 desired, Vector2 size, Rect viewport)
        {
            const float margin = 8;
            var minY = viewport.yMin + margin;
            var maxY = viewport.yMax - margin - size.y;
            var x = Mathf.Clamp(desired.x - size.x * 0.5f, viewport.xMin + margin, viewport.xMax - margin - size.x);
            var y = Mathf.Clamp(desired.y, minY, maxY);
            var rowHeight = size.y + 6;
            var rows = Mathf.CeilToInt(viewport.height / rowHeight);
            var result = new Rect(x, y, size.x, size.y);
            // Prefer upward rows. If the top of the viewport is reached, use lower rows that remain visible.
            for (var attempt = 0; attempt <= rows * 2; attempt++)
            {
                var candidateY = attempt <= rows ? y + attempt * rowHeight : y - (attempt - rows) * rowHeight;
                if (candidateY < minY || candidateY > maxY) continue;
                result.y = candidateY;
                var overlaps = false;
                foreach (var placed in placedActorLabelRects)
                {
                    var padded = new Rect(placed.xMin - 4, placed.yMin - 4, placed.width + 8, placed.height + 8);
                    if (result.Overlaps(padded)) { overlaps = true; break; }
                }
                if (!overlaps) return result;
            }
            return result;
        }
    }
}
