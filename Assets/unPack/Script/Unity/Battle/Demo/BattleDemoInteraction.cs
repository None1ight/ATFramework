using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Presentation;
using QFramework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace ATFramework.Unity.Battle.Demo
{
    public sealed partial class BattleDemoController
    {
        private const float PreviewIntervalSeconds = 1f / 20;
        private const float TrialSubstepMetres = 0.04f;
        private const float OriginSnapMetres = 0.008f;
        private const float PickPaddingReferencePixels = 10f;
        private BattleDemoTurnDraft turnDraft;
        private BattleDemoReachableArea reachableArea;
        private int[] targetOrder = Array.Empty<int>();
        private float nextPreviewAt;
        private string fireballOccluded = "";
        private bool previewDirty, confirmationArmed;
        private int interactionChangedFrame = -1, terminalFrame = -1;
        private Vector3 battleCameraVelocity;
        public BattleDemoInteractionState InteractionState { get; private set; } = BattleDemoInteractionState.FreePosition;
        public bool IsBattleInputReady => CanAcceptBattleInput && IsTurnDraftCurrent && confirmationArmed &&
            Time.unscaledTime >= inputLockedUntil && interactionChangedFrame != Time.frameCount;
        public BattleDemoTurnDraft TurnDraft => IsTurnDraftCurrent ? turnDraft : null;
        public bool IsTurnDraftCurrent => turnDraft != null && session != null && space != null &&
            turnDraft.Matches(session.SessionId, Snapshot, space.MapVersion);
        public int PresentedMovementCount => playback?.PresentedMovementCount ?? 0;
        public int AnimatedMovementCount => playback?.AnimatedMovementCount ?? 0;
        public string SelectionLabel => InteractionState == BattleDemoInteractionState.MagicList ? "选择魔法" :
            InteractionState == BattleDemoInteractionState.GroundAim ? "火球瞄准" : "自由走位 / 普攻";

        private IEnumerable<ActorViewSnapshot> LivingEnemies() => Snapshot.Actors.Where(actor => actor.IsAlive && actor.Team == BattleTeam.Enemy);
        private void InvalidateInputLatch() { confirmationArmed = false; interactionChangedFrame = Time.frameCount; }
        private void StopTrialAnimation() { if (IsTurnDraftCurrent) GetActor(turnDraft.ActorId)?.Play(CharacterMotion.Idle); }
        private bool EnsureTurnDraft()
        {
            if (!CanAcceptBattleInput) return false;
            if (IsTurnDraftCurrent) return true;
            ClearDraft();
            turnDraft = new BattleDemoTurnDraft(session.SessionId, Snapshot, space.MapVersion);
            destination = turnDraft.Position;
            GetActor(turnDraft.ActorId).SetPosition(turnDraft.Position);
            GetActor(turnDraft.ActorId).SetFacing(turnDraft.FacingLeft);
            draftSession = turnDraft.SessionId; draftToken = turnDraft.DecisionToken;
            Selection = BattleDemoSelection.Attack;
            InteractionState = BattleDemoInteractionState.FreePosition;
            targetOrder = LivingEnemies().OrderBy(actor => viewCamera.WorldToScreenPoint(World(actor.Position, 0)).x)
                .ThenBy(actor => actor.ActorId).Select(actor => actor.ActorId).ToArray();
            SelectInitialAttackTarget();
            reachableArea ??= new BattleDemoReachableArea(runtimeRoot, markerMaterial);
            reachableArea.Rebuild(turnDraft, Snapshot.GetActor(turnDraft.ActorId).Definition, space, Snapshot);
            UpdateDraftOccupancy(); InvalidateInputLatch(); RefreshPreview();
            return true;
        }
        private void SelectInitialAttackTarget()
        {
            var current = Snapshot.GetActor(turnDraft.ActorId);
            var candidates = LivingEnemies().OrderBy(actor => actor.Position.DistanceTo(turnDraft.Position)).ThenBy(actor => actor.ActorId).ToArray();
            targetActorId = null;
            foreach (var candidate in candidates)
            {
                if (turnDraft.Position.DistanceTo(candidate.Position) <= current.Definition.AttackRange && space.HasLineOfSight(turnDraft.Position, candidate.Position))
                { targetActorId = candidate.ActorId; return; }
            }
            if (candidates.Length > 0) targetActorId = candidates[0].ActorId;
        }
        private void MaintainTargetAndPreview()
        {
            if (!IsTurnDraftCurrent) return;
            if (!targetActorId.HasValue || !LivingEnemies().Any(actor => actor.ActorId == targetActorId.Value))
            {
                targetOrder = targetOrder.Where(id => LivingEnemies().Any(actor => actor.ActorId == id)).ToArray();
                SelectInitialAttackTarget(); previewDirty = true;
            }
            if (previewDirty && Time.unscaledTime >= nextPreviewAt) RefreshPreview();
        }
        public bool CycleAttackTarget(int direction)
        {
            if (!EnsureTurnDraft() || InteractionState != BattleDemoInteractionState.FreePosition || direction == 0 || targetOrder.Length == 0) return false;
            var index = Array.IndexOf(targetOrder, targetActorId ?? 0);
            if (index < 0) index = direction > 0 ? -1 : 0;
            return SelectTarget(targetOrder[(index + (direction > 0 ? 1 : -1) + targetOrder.Length) % targetOrder.Length]);
        }
        private void ReadBattleInput(Keyboard keys)
        {
            if (!EnsureTurnDraft()) return;
            var mouse = Mouse.current;
            if (EventSystem.current && EventSystem.current.currentSelectedGameObject) EventSystem.current.SetSelectedGameObject(null);
            // 鼠标悬停 HUD 不阻止键盘；点击 UI 的这一帧留给 UI，终结输入不能多走一步。
            if (lastUiFrame == Time.frameCount || mouse != null && mouse.leftButton.wasPressedThisFrame && PointerOverUi(mouse.position.ReadValue()))
            { StopTrialAnimation(); return; }
            var held = keys != null && (keys.jKey.isPressed || keys.enterKey.isPressed || keys.gKey.isPressed || keys.qKey.isPressed || keys.rKey.isPressed);
            if (!held && interactionChangedFrame != Time.frameCount) confirmationArmed = true;
            var fresh = confirmationArmed && interactionChangedFrame != Time.frameCount;
            if (fresh && keys != null)
            {
                if (keys.escapeKey.wasPressedThisFrame) { CancelSelection(); return; }
                if (InteractionState == BattleDemoInteractionState.FreePosition && keys.gKey.wasPressedThisFrame) { OpenMagicList(); return; }
                if (keys.jKey.wasPressedThisFrame || keys.enterKey.wasPressedThisFrame)
                { if (InteractionState == BattleDemoInteractionState.FreePosition) ExecuteCommand(BattleDemoSelection.Attack); else ConfirmSelection(); return; }
                if (InteractionState == BattleDemoInteractionState.FreePosition)
                {
                    if (keys.gKey.wasPressedThisFrame) { OpenMagicList(); return; }
                    if (keys.qKey.wasPressedThisFrame) { ExecuteCommand(BattleDemoSelection.Defend); return; }
                    if (keys.rKey.wasPressedThisFrame) { ExecuteCommand(BattleDemoSelection.Wait); return; }
                }
            }
            if (mouse != null && mouse.rightButton.wasPressedThisFrame) { CancelSelection(); return; }
            if (keys != null && keys.tabKey.wasPressedThisFrame && InteractionState == BattleDemoInteractionState.FreePosition)
                CycleAttackTarget(keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed ? -1 : 1);
            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                var point = mouse.position.ReadValue();
                if (!PointerOverUi(point))
                {
                    if (InteractionState == BattleDemoInteractionState.FreePosition) PickTarget(point);
                    else if (InteractionState == BattleDemoInteractionState.GroundAim)
                    {
                        var ray = viewCamera.ScreenPointToRay(point);
                        if (new Plane(Vector3.up, Vector3.zero).Raycast(ray, out var distance))
                        { var world = ray.GetPoint(distance); ClickGround(new BattlePoint(world.x, world.z)); }
                    }
                }
            }
            var input = keys == null ? Vector2.zero : new Vector2((keys.dKey.isPressed ? 1 : 0) - (keys.aKey.isPressed ? 1 : 0),
                (keys.wKey.isPressed ? 1 : 0) - (keys.sKey.isPressed ? 1 : 0));
            MoveTacticalCursor(input, Time.unscaledDeltaTime);
        }
        private static bool PointerOverUi(Vector2 position)
        {
            if (!EventSystem.current) return false;
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = position }, hits);
            return hits.Count > 0;
        }
        public void NotifyUiInteraction() => lastUiFrame = Time.frameCount;

        /// <summary>兼容程序化选指令；真实 UI 的终结按钮直接调用 ExecuteCommand，不增加全局确认。</summary>
        public bool SelectMenu(BattleDemoSelection value)
        {
            if (!EnsureTurnDraft()) return false;
            if (value == BattleDemoSelection.Magic) return OpenMagicList();
            if (InteractionState != BattleDemoInteractionState.FreePosition) return false;
            Selection = value == BattleDemoSelection.Move ? BattleDemoSelection.Attack : value;
            RefreshPreview(); return true;
        }
        public bool OpenMagicList()
        {
            if (!EnsureTurnDraft() || InteractionState != BattleDemoInteractionState.FreePosition) return false;
            if (!Snapshot.GetActor(turnDraft.ActorId).Definition.CanUseFireball) { SetMessage("当前角色没有可用魔法。"); return false; }
            StopTrialAnimation(); Selection = BattleDemoSelection.Magic;
            InteractionState = BattleDemoInteractionState.MagicList;
            InvalidateInputLatch(); RefreshPreview(); return true;
        }
        public bool ChooseFireball()
        {
            if (!EnsureTurnDraft() || InteractionState != BattleDemoInteractionState.MagicList) return false;
            InteractionState = BattleDemoInteractionState.GroundAim;
            if (!groundTarget.HasValue) groundTarget = targetActorId.HasValue ? Snapshot.GetActor(targetActorId.Value).Position : turnDraft.Position;
            Selection = BattleDemoSelection.Magic; InvalidateInputLatch(); RefreshPreview(); return true;
        }
        /// <summary>鼠标地面选择只作用于圆心；自由态点击空地不能隐式改变站位。</summary>
        public bool ClickGround(BattlePoint point)
        {
            if (!EnsureTurnDraft() || InteractionState != BattleDemoInteractionState.GroundAim || !point.IsFinite) return false;
            groundTarget = point; invalidPoint = null; RefreshPreview(); return true;
        }
        public bool SelectTarget(int actorId)
        {
            if (!EnsureTurnDraft() || InteractionState != BattleDemoInteractionState.FreePosition || !LivingEnemies().Any(actor => actor.ActorId == actorId)) return false;
            targetActorId = actorId; Selection = BattleDemoSelection.Attack; RefreshPreview(); return true;
        }
        public int PickTarget(Vector2 screenPoint)
        {
            if (!EnsureTurnDraft() || InteractionState != BattleDemoInteractionState.FreePosition) return 0;
            var scale = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
            var candidates = LivingEnemies().Where(item => ActorScreenRect(item.ActorId, scale).Contains(screenPoint))
                .OrderBy(item => Vector2.SqrMagnitude((Vector2)viewCamera.WorldToScreenPoint(GetActor(item.ActorId).Root.transform.position) - screenPoint))
                .ThenBy(item => item.ActorId).Select(item => item.ActorId).ToArray();
            if (candidates.Length == 0) return 0;
            var same = Time.unscaledTime - lastPickTime <= 0.5f && Vector2.Distance(lastPickPosition, screenPoint) <= 6 * scale && candidates.SequenceEqual(lastPickCandidates);
            pickCycle = same ? (pickCycle + 1) % candidates.Length : 0;
            lastPickCandidates = candidates; lastPickPosition = screenPoint; lastPickTime = Time.unscaledTime;
            SelectTarget(candidates[pickCycle]); return candidates[pickCycle];
        }
        public void CancelSelection()
        {
            if (!EnsureTurnDraft()) return;
            StopTrialAnimation();
            if (InteractionState == BattleDemoInteractionState.Submitting) return;
            InteractionState = InteractionState == BattleDemoInteractionState.GroundAim ? BattleDemoInteractionState.MagicList : BattleDemoInteractionState.FreePosition;
            Selection = InteractionState == BattleDemoInteractionState.FreePosition ? BattleDemoSelection.Attack : BattleDemoSelection.Magic;
            invalidPoint = null; InvalidateInputLatch(); feedback?.Sound(BattleDemoSound.Cancel); RefreshPreview();
        }
        public bool ExecuteCommand(BattleDemoSelection command)
        {
            if (!EnsureTurnDraft() || InteractionState != BattleDemoInteractionState.FreePosition) return false;
            if (command != BattleDemoSelection.Attack && command != BattleDemoSelection.Defend && command != BattleDemoSelection.Wait) return false;
            Selection = command; return SubmitSelection();
        }
        public bool ConfirmSelection()
        {
            if (!EnsureTurnDraft()) return false;
            if (InteractionState == BattleDemoInteractionState.MagicList) return ChooseFireball();
            return SubmitSelection();
        }
        private bool SubmitSelection()
        {
            if (!IsTurnDraftCurrent || InteractionState == BattleDemoInteractionState.Submitting || terminalFrame == Time.frameCount) return false;
            StopTrialAnimation();
            // 终结操作同步重算，不信任 20 Hz 缓存；无效位置不改站位、不扣费。
            UpdateDraftOccupancy(); RefreshPreview();
            if (!CanConfirm) { SetMessage(turnDraft.PositionOccupied ? "当前位置与单位重叠，请移开后执行。" : preview?.Message ?? "请先选择有效目标。"); return false; }
            var draft = turnDraft;
            var intent = CurrentIntent();
            var receipt = new BattlePresentedMovement(draft.SessionId, draft.DecisionToken, draft.StateRevision, draft.ActorId, draft.TurnOrigin, draft.Position);
            terminalFrame = Time.frameCount; InteractionState = BattleDemoInteractionState.Submitting;
            InvalidateInputLatch();
            var reply = GameArchitecture.Interface.SendCommand(new SubmitBattleActionCommand(draft.SessionId, intent, receipt));
            if (!reply.Accepted)
            {
                if (IsTurnDraftCurrent) { InteractionState = Selection == BattleDemoSelection.Magic ? BattleDemoInteractionState.GroundAim : BattleDemoInteractionState.FreePosition; RefreshPreview(); }
                else ClearDraft();
                SetMessage(reply.Submission?.Message ?? reply.Reason); return false;
            }
            feedback?.Sound(BattleDemoSound.Confirm); ClearDraft(); return true;
        }
        private BattleActionIntent Intent(BattleCommandKind kind, BattlePoint? move, int? target, BattlePoint? ground) =>
            new BattleActionIntent(Snapshot.DecisionActorId.Value, Snapshot.DecisionToken.Value, kind, move, target, ground);
        private BattleActionIntent CurrentIntent()
        {
            var kind = Selection == BattleDemoSelection.Magic ? BattleCommandKind.Fireball : Selection == BattleDemoSelection.Defend ? BattleCommandKind.Defend :
                Selection == BattleDemoSelection.Wait ? BattleCommandKind.Wait : BattleCommandKind.Attack;
            return Intent(kind, turnDraft.Position, kind == BattleCommandKind.Attack ? targetActorId : null, kind == BattleCommandKind.Fireball ? groundTarget : null);
        }
        private void RefreshPreview()
        {
            preview = null; previewDirty = false; nextPreviewAt = Time.unscaledTime + PreviewIntervalSeconds;
            if (CanAcceptBattleInput && IsTurnDraftCurrent)
            {
                var reply = GameArchitecture.Interface.SendQuery(new EvaluateBattleActionQuery(session.SessionId, CurrentIntent()));
                if (!IsTurnDraftCurrent) { preview = null; return; }
                preview = reply.Preview; turnDraft.PreviewRevision++;
                fireballOccluded = InteractionState == BattleDemoInteractionState.GroundAim && groundTarget.HasValue ?
                    string.Join("、", LivingEnemies().Where(enemy => enemy.Position.DistanceTo(groundTarget.Value) <= Snapshot.Definition.Rules.FireballRadius &&
                        !space.HasLineOfSight(groundTarget.Value, enemy.Position)).Select(enemy => enemy.Definition.DisplayName)) : "";
                SetMessage(InteractionState == BattleDemoInteractionState.MagicList ? "选择火球后进入瞄准；Esc 返回走位，站位保留。" :
                    turnDraft.PositionOccupied ? "当前位置与单位重叠，请移开后执行。" : preview?.Message ?? reply.Reason);
            }
            DrawPreview(); panel?.Refresh();
        }
        private void ClearDraft()
        {
            StopTrialAnimation();
            // 取消整个场景/决策时才释放显示所有权；接受提交后的修订已变化，不能回拉到旧起点。
            if (IsTurnDraftCurrent && session.Phase == BattleSessionPhase.Active) GetActor(turnDraft.ActorId).SetPosition(turnDraft.TurnOrigin);
            turnDraft = null; reachableArea?.SetVisible(false);
            Selection = BattleDemoSelection.Attack; InteractionState = BattleDemoInteractionState.FreePosition;
            destination = groundTarget = invalidPoint = null; targetActorId = null; preview = null;
            draftSession = draftToken = -1; targetOrder = lastPickCandidates = Array.Empty<int>(); InvalidateInputLatch(); DrawPreview();
        }
        private bool SpatialCandidate(BattlePoint from, BattlePoint candidate, out BattlePathResult path)
        {
            path = null;
            var actor = Snapshot.GetActor(turnDraft.ActorId).Definition;
            if (!space.IsPathWalkable(new[] { from, candidate }, actor.Radius) || !space.IsPointWalkable(candidate, actor.Radius)) return false;
            path = space.FindPath(turnDraft.TurnOrigin, candidate, actor.Radius);
            return path.Status == BattlePathStatus.Complete && space.IsPathWalkable(path.Points, actor.Radius) && PathLength(path.Points) <= actor.MovementBudget;
        }
        private void UpdateDraftOccupancy()
        {
            if (!IsTurnDraftCurrent) return;
            var actor = Snapshot.GetActor(turnDraft.ActorId);
            turnDraft.PositionOccupied = Snapshot.Actors.Any(other => other.IsAlive && other.ActorId != actor.ActorId &&
                other.Position.DistanceTo(turnDraft.Position) < actor.Definition.Radius + other.Definition.Radius - BattleRuleConstants.OccupancyToleranceMetres);
        }
        /// <summary>连续短段先防穿墙，再验证固定起点导航预算；只移动本体显示，其他角色与 AT 冻结。</summary>
        public bool MoveTacticalCursor(Vector2 input, float deltaTime)
        {
            if (!EnsureTurnDraft() || InteractionState == BattleDemoInteractionState.Submitting) return false;
            if (InteractionState == BattleDemoInteractionState.MagicList) { StopTrialAnimation(); return false; }
            if (!float.IsFinite(input.x) || !float.IsFinite(input.y) || !float.IsFinite(deltaTime) || deltaTime <= 0 || input.sqrMagnitude == 0)
            { StopTrialAnimation(); return false; }
            var normalized = Vector2.ClampMagnitude(input, 1);
            var right = Vector3.ProjectOnPlane(viewCamera.transform.right, Vector3.up).normalized;
            var forward = Vector3.ProjectOnPlane(viewCamera.transform.forward, Vector3.up).normalized;
            var delta = (right * normalized.x + forward * normalized.y) * (activeConfiguration.TacticalMoveSpeed * Mathf.Min(deltaTime, BattleDemoGeometry.MaximumTickSeconds));
            if (InteractionState == BattleDemoInteractionState.GroundAim)
            {
                var center = groundTarget ?? turnDraft.Position;
                groundTarget = new BattlePoint(center.X + delta.x, center.Z + delta.z); previewDirty = true;
                MaintainTargetAndPreview(); DrawPreview(); return true;
            }
            Selection = BattleDemoSelection.Attack;
            var start = turnDraft.Position; var position = start;
            var count = Mathf.Max(1, Mathf.CeilToInt(delta.magnitude / TrialSubstepMetres));
            var step = new BattlePoint(delta.x / count, delta.z / count);
            BattlePathResult accepted = null;
            for (var i = 0; i < count; i++)
            {
                var candidate = new BattlePoint((float)(position.X + step.X), (float)(position.Z + step.Z));
                if (candidate.DistanceTo(turnDraft.TurnOrigin) < OriginSnapMetres) candidate = turnDraft.TurnOrigin;
                if (!SpatialCandidate(position, candidate, out var path))
                {
                    // 边界保留可行前缀，尝试沿轴滑动；不越过阻挡去采远处点。
                    candidate = new BattlePoint((float)(position.X + step.X), position.Z);
                    if (step.X == 0 || !SpatialCandidate(position, candidate, out path))
                    {
                        candidate = new BattlePoint(position.X, (float)(position.Z + step.Z));
                        if (step.Z == 0 || !SpatialCandidate(position, candidate, out path)) break;
                    }
                }
                position = candidate; accepted = path;
            }
            if (position == start) { StopTrialAnimation(); return false; }
            turnDraft.Position = turnDraft.LastValidPosition = position;
            turnDraft.Path = accepted.Points; turnDraft.PathLength = PathLength(accepted.Points); destination = position;
            var actorView = GetActor(turnDraft.ActorId); actorView.SetPosition(position);
            var horizontal = Vector3.Dot(World(position, 0) - World(start, 0), viewCamera.transform.right);
            if (Mathf.Abs(horizontal) > 0.0001f) { turnDraft.FacingLeft = horizontal < 0; actorView.SetFacing(turnDraft.FacingLeft); }
            actorView.Play(CharacterMotion.Walk); UpdateDraftOccupancy(); previewDirty = true;
            MaintainTargetAndPreview(); DrawPreview(); return true;
        }
        private Rect ActorScreenRect(int actorId, float scale)
        {
            var actor = GetActor(actorId); var foot = viewCamera.WorldToScreenPoint(actor.Root.transform.position);
            if (foot.z <= 0) return Rect.zero;
            var renderer = actor.View.Animation.GetComponent<Renderer>();
            var min = new Vector2(foot.x - 26 * scale, foot.y - 12 * scale);
            var max = new Vector2(foot.x + 26 * scale, foot.y + 32 * scale);
            if (renderer)
            {
                var bounds = renderer.bounds;
                for (var corner = 0; corner < 8; corner++)
                {
                    var screen = viewCamera.WorldToScreenPoint(bounds.center + Vector3.Scale(bounds.extents,
                        new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1)));
                    if (screen.z <= 0) continue;
                    // 保留角色主体命中区，同时限制细长武器把左右范围拉到邻人。
                    min = Vector2.Min(min, new Vector2(Mathf.Max(screen.x, foot.x - 80 * scale), screen.y));
                    max = Vector2.Max(max, new Vector2(Mathf.Min(screen.x, foot.x + 80 * scale), screen.y));
                }
            }
            var padding = PickPaddingReferencePixels * scale;
            return Rect.MinMaxRect(min.x - padding, min.y - padding, max.x + padding, max.y + padding);
        }
        public string HelpText => Mode != BattleDemoMode.Battle ? Mode == BattleDemoMode.Exploration ?
            (CanInvestigate() ? "E 调查石碑 · " : "") + "WASD 移动 · Shift 跑步 · J 先制攻击 · F1 调试 · F5 重置" : message :
            !CanAcceptBattleInput ? "行动播放中 · 等待下一角色回合" : InteractionState == BattleDemoInteractionState.MagicList ?
            "W/S 选择技能 · J/Enter 进入瞄准 · Esc/右键 返回走位" : InteractionState == BattleDemoInteractionState.GroundAim ?
            "WASD / 左键 移动圆心（角色不动）· J/Enter 施放 · Esc/右键 返回列表" :
            "WASD 走位 · 左键/Tab 选敌 · J/Enter 普攻 · G 魔法 · Q 防御 · R 待机";
        public string SelectionSummary
        {
            get
            {
                if (Mode != BattleDemoMode.Battle || !CanAcceptBattleInput || !IsTurnDraftCurrent) return message;
                var actor = Snapshot.GetActor(turnDraft.ActorId);
                var text = new StringBuilder(actor.Definition.DisplayName + "  " + SelectionLabel + "    移动 " + turnDraft.PathLength.ToString("0.00") + "/" + actor.Definition.MovementBudget.ToString("0.0") + " 米");
                text.Append("    预计移动 AT +").Append(Math.Ceiling(turnDraft.PathLength * Snapshot.Definition.Rules.MovementAtPerMetre));
                if (preview?.NextReadyAt != null) text.Append("    预计再次就绪 ").Append(preview.NextReadyAt);
                if (targetActorId.HasValue && InteractionState == BattleDemoInteractionState.FreePosition)
                    text.Append("\n目标 ").Append(Snapshot.GetActor(targetActorId.Value).Definition.DisplayName).Append("    距离 ")
                        .Append(turnDraft.Position.DistanceTo(Snapshot.GetActor(targetActorId.Value).Position).ToString("0.00"));
                if (Selection == BattleDemoSelection.Magic)
                    text.Append("\n火球 EP ").Append(Snapshot.Definition.Rules.FireballEp).Append("    预计吟唱完成 ").Append(preview?.ResolveAt?.ToString() ?? "—").Append("（完成时重判）");
                if (preview != null && preview.PredictedHits.Count > 0)
                    text.Append("    预计命中 ").Append(string.Join("、", preview.PredictedHits.Select(hit => Snapshot.GetActor(hit.TargetActorId).Definition.DisplayName + " −" + hit.Damage)));
                if (!string.IsNullOrEmpty(fireballOccluded)) text.Append("    墙体排除 ").Append(fireballOccluded);
                text.Append("\n").Append(message).Append("    蓝色 可达 / 红色 占位 / 白点 起点 / 金圈 射程 / 彩圈 爆炸");
                return text.ToString();
            }
        }
    }
}
