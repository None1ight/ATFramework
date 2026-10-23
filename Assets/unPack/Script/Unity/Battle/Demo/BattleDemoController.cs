using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Presentation;
using ATFramework.Unity.Battle.Space;
using ATFramework.Unity.Battle.UI;
using QFramework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace ATFramework.Unity.Battle.Demo
{
    public enum BattleDemoMode { Preparing, Exploration, Investigation, Entering, Battle, Result, Fault }
    public enum BattleDemoSelection { Move, Attack, Magic, Defend, Wait }

    /// <summary>独立可玩样例；应用层拥有会话，场景拥有输入、视图和探索恢复。</summary>
    public sealed partial class BattleDemoController : MonoBehaviour
    {
        public const string ReadyLog = "[ATFramework] Battle Demo gameplay ready.";
        [SerializeField] private BattleDemoConfiguration configuration;
        private BattleDemoConfiguration activeConfiguration;
        [SerializeField] private Camera viewCamera;
        private readonly Dictionary<int, BattleDemoActor> actors = new Dictionary<int, BattleDemoActor>();
        private readonly Queue<string> eventLog = new Queue<string>();
        private UnityBattleSpace space;
        private UnityBattleSpaceConfiguration spatialConfiguration;
        private BattleDemoExploration exploration;
        private BattleDemoPlayback playback;
        private BattleDemoFeedback feedback;
        private BattleDemoPanelLoader panelLoader;
        private BattleDemoPanel panel;
        private IBattleSessionSystem session;
        private BattleDemoCameraRig cameraRig;
        private Transform runtimeRoot;
        private Transform battleFocus;
        private Transform investigationView;
        private Material markerMaterial, groundMaterial, wallMaterial, propMaterial;
        private ForestScenePresentation forestPresentation;
        private LineRenderer boundary, pathLine, destinationRing, actionRange, movementRange, fireballCircle;
        private readonly Dictionary<int, LineRenderer> lockedCastCircles = new Dictionary<int, LineRenderer>();
        private BattlePoint? destination, groundTarget, invalidPoint;
        private int? targetActorId;
        private BattlePreview preview;
        private long bindingId;
        private long draftSession = -1, draftToken = -1;
        private int lastUiFrame = -1;
        private float inputLockedUntil;
        private bool failNextExpansion, destroyed;
        private bool missingNextEntryView;
        private sealed class RecoveryActor
        {
            public ActorDefinition Definition;
            public Vector2 Position;
            public int Hp, Ep;
            public bool FacingLeft, Active;
        }
        private sealed class ExplorationRecovery
        {
            public Dictionary<int, RecoveryActor> Actors;
            public int LeaderId;
            public bool EnemiesCleared, AutomaticExploration, AutomaticEnemyTurns, AutomaticPump;
        }
        private ExplorationRecovery entryRecovery;
        private Coroutine entryRoutine;
        private bool focused = true;
        private bool gameplayReady;
        private UIRoot uiRoot;
        private Vector2 previousUiResolution;
        private float previousUiMatch;
        private RenderMode previousUiRenderMode;
        private bool previousUiCameraActive;
        private float lastPickTime = -1;
        private Vector2 lastPickPosition;
        private int[] lastPickCandidates = Array.Empty<int>();
        private int pickCycle;
        private readonly PlanningClock planningClock = new PlanningClock();
        private long stoppedAiToken = -1;
        private string message = "正在准备地图、角色与战斗会话…";
        public bool GameplayReady { get => gameplayReady && session != null && session.BindingId == bindingId; private set => gameplayReady = value; }
        public BattleDemoMode Mode { get; private set; } = BattleDemoMode.Preparing;
        public BattleDemoSelection Selection { get; private set; } = BattleDemoSelection.Move;
        public bool InvestigationRead { get; private set; }
        public bool ResetConfirmation { get; private set; }
        public bool DebugVisible { get; private set; }
        public bool AutomaticEnemyTurns { get; set; } = true;
        public bool AutomaticPump { get; set; } = true;
        public bool AutomaticExploration { get; set; } = true;
        public bool Paused => !focused || ResetConfirmation;
        public string LastMessage => message;
        public string LastEntryFailure { get; private set; } = "";
        public Camera ViewCamera => viewCamera;
        public IBattleSessionSystem Session => session;
        public BattleViewSnapshot Snapshot => session?.Snapshot;
        public BattleDemoPanel Panel => panel;
        public BattlePreview Preview => preview;
        public BattlePoint? DraftDestination => destination;
        public BattlePoint? DraftGroundTarget => groundTarget;
        public int? DraftTargetActorId => targetActorId;
        public int LeaderActorId => exploration?.LeaderId ?? 1;
        public long OldPlaybackCallbackSessionId => playback?.OldCallbackSessionId ?? 0;
        public bool CanAcceptBattleInput => GameplayReady && Mode == BattleDemoMode.Battle && !Paused &&
            session != null && session.Phase == BattleSessionPhase.Active && Snapshot?.Phase == BattlePhase.AwaitDecision &&
            Snapshot.DecisionActorId.HasValue && Snapshot.GetActor(Snapshot.DecisionActorId.Value).Team == BattleTeam.Player;
        public bool CanConfirm => CanAcceptBattleInput && Selection != BattleDemoSelection.Move && preview != null && preview.IsValid;
        public string EventLogText => "Session " + session?.SessionId + " / Binding " + bindingId + " / " + session?.Phase +
            "\n" + string.Join("\n", actors.Values.OrderBy(actor => actor.ActorId).Select(actor => actor.ActorId + " 逻辑脚底 " + actor.Point.ToString("F2"))) +
            "\n" + string.Join("\n", eventLog.ToArray());
        public string ModeLabel => Mode == BattleDemoMode.Preparing ? "准备中" : Mode == BattleDemoMode.Exploration ? "探索" :
            Mode == BattleDemoMode.Investigation ? "调查" : Mode == BattleDemoMode.Entering ? "进入战斗" :
            Mode == BattleDemoMode.Result ? "战斗结算" : Mode == BattleDemoMode.Fault ? "运行异常" :
            session?.Phase == BattleSessionPhase.Playing ? "行动表现" : CanAcceptBattleInput ? "指令战斗 · 玩家决策" : "指令战斗 · 敌方 / AT 推进";

        /// <summary>准备前设置资源；准备后仅替换调参。探索/结算立即新开局，其余阶段暂存到重置；本场重试不变。</summary>
        public void Configure(BattleDemoConfiguration value, Camera camera)
        {
            if (!GameplayReady) { configuration = value; viewCamera = camera; return; }
            if (!value) throw new ArgumentNullException(nameof(value));
            value.ValidateTuning(spatialConfiguration); value.ValidateResources(camera);
            if (camera != viewCamera || value.PanelPrefab != activeConfiguration.PanelPrefab ||
                value.MarkerMaterial != activeConfiguration.MarkerMaterial || value.SurfaceMaterial != activeConfiguration.SurfaceMaterial ||
                !value.ActorPrefabs.SequenceEqual(activeConfiguration.ActorPrefabs))
                throw new InvalidOperationException("GameplayReady 后只支持替换调参；资源或相机变化需要重新加载场景。");
            configuration = value;
            if (Mode == BattleDemoMode.Exploration || Mode == BattleDemoMode.Result) DebugResetDemo();
        }

        private BattleDemoConfiguration CaptureConfiguration()
        {
            if (!configuration) throw new BattlePreparationException("Configuration: 缺少配置引用");
            configuration.ValidateTuning(spatialConfiguration); configuration.ValidateResources(viewCamera);
            // Unity 复制序列化数组及嵌套调参，隔离 Inspector 或调用方随后对源资产的修改。
            return Instantiate(configuration);
        }

        private void CreateExploration()
        {
            exploration = new BattleDemoExploration(activeConfiguration, actors, viewCamera, space, TryEncounter, SetMessage, spatialConfiguration);
            exploration.Reset();
        }
        public BattleDemoActor GetActor(int actorId) => actors.TryGetValue(actorId, out var actor) ? actor : null;

        private IEnumerator Start()
        {
            var deadline = Time.realtimeSinceStartup + 20;
            while (!destroyed)
            {
                if (GameArchitecture.IsInitialized)
                {
                    session = GameArchitecture.Interface.GetSystem<IBattleSessionSystem>();
                    if (session != null && GameArchitecture.Interface.SendQuery(new IsApplicationReadyQuery())) break;
                }
                if (Time.realtimeSinceStartup >= deadline) { Fault("战斗系统未注册，请检查 GameEntry 和 ApplicationReady。"); yield break; }
                yield return null;
            }
            if (destroyed) yield break;
            try { Prepare(); }
            catch (Exception error) { Fault("Demo 准备失败：" + error.Message); Debug.LogException(error, this); yield break; }
            // Required Spine initialization and UIKit OnOpen must have reached their first frame.
            yield return null;
            if (!panel || !panel.IsBound || session.Phase != BattleSessionPhase.Ready)
            { Fault("地图或界面绑定未完成。"); yield break; }
            GameplayReady = true;
            Mode = BattleDemoMode.Exploration;
            SetMessage("WASD 移动 · Shift 跑步 · E 调查 · J 原野先制攻击");
            Debug.Log(ReadyLog, this);
            panel.Refresh();
        }

        private void Prepare()
        {
            spatialConfiguration = UnityBattleSpaceConfiguration.CreateDemo();
            activeConfiguration = CaptureConfiguration();
            runtimeRoot = new GameObject("ATBattleDemo.Runtime").transform;
            runtimeRoot.SetParent(transform, false);
            forestPresentation = GetComponent<ForestScenePresentation>();
            space = new UnityBattleSpace(spatialConfiguration, runtimeRoot);
            markerMaterial = CloneMaterial(activeConfiguration.MarkerMaterial, "BattleMarkers", Color.white);
            groundMaterial = CloneMaterial(activeConfiguration.SurfaceMaterial, "BattleGround", new Color(0.25f, 0.29f, 0.29f));
            wallMaterial = CloneMaterial(activeConfiguration.SurfaceMaterial, "RuleWalls", new Color(0.27f, 0.3f, 0.36f));
            propMaterial = CloneMaterial(activeConfiguration.SurfaceMaterial, "Investigation", new Color(0.52f, 0.56f, 0.6f));
            CreateMapViews();
            var definition = activeConfiguration.CaptureDefinition();
            for (var index = 0; index < BattleDemoGeometry.ActorCount; index++)
            {
                var actor = new BattleDemoActor(index + 1, activeConfiguration.ActorPrefabs[index], runtimeRoot, viewCamera, markerMaterial);
                if (forestPresentation) forestPresentation.BindCharacter(actor.View);
                var stats = definition.Actors.First(item => item.ActorId == actor.ActorId);
                actor.SetResources(stats, stats.MaxHp, stats.MaxEp);
                actors.Add(actor.ActorId, actor);
            }
            SetSpawnPositions();
            Physics.SyncTransforms();
            CreateExploration();
            feedback = new BattleDemoFeedback(runtimeRoot, markerMaterial, actors, () => panel,
                () => Snapshot?.Definition.Rules.FireballRadius ?? activeConfiguration.FireballRadius);
            playback = new BattleDemoPlayback(this, actors, activeConfiguration.PlaybackSpeed, OnObservedEvent, feedback);
            RebindSession();
            session.Changed += SessionChanged;
            cameraRig = viewCamera.GetComponent<BattleDemoCameraRig>();
            if (!cameraRig) cameraRig = viewCamera.gameObject.AddComponent<BattleDemoCameraRig>();
            cameraRig.Configure(actors[1].Root.transform);
            if (forestPresentation) forestPresentation.FollowFocus(viewCamera, actors[1].Root.transform);
            battleFocus = new GameObject("BattleFocus").transform;
            battleFocus.SetParent(runtimeRoot, false);
            panelLoader = new BattleDemoPanelLoader(activeConfiguration.PanelPrefab);
            uiRoot = UIKit.Root;
            previousUiResolution = uiRoot.GetResolution(); previousUiMatch = uiRoot.GetMatchOrWidthOrHeight();
            previousUiRenderMode = uiRoot.Canvas.renderMode; previousUiCameraActive = uiRoot.UICamera && uiRoot.UICamera.gameObject.activeSelf;
            uiRoot.SetResolution(1920, 1080, 0.5f); uiRoot.ScreenSpaceOverlayRenderMode();
            panel = UIKit.OpenPanel<BattleDemoPanel>(UILevel.Common, new BattleDemoPanelData { Controller = this });
            DrawPreview();
        }

        private void CreateMapViews()
        {
            foreach (var area in spatialConfiguration.GroundAreas)
                Primitive("WalkableGround", PrimitiveType.Cube, new Vector3(area.center.x, -0.12f, area.center.y),
                    new Vector3(area.width, 0.24f, area.height), groundMaterial, true);
            foreach (var wall in spatialConfiguration.Walls)
                Primitive("RuleWallVisual", PrimitiveType.Cube, wall.center, wall.size, wallMaterial, false);
            investigationView = Primitive("InvestigationStone", PrimitiveType.Cube,
                new Vector3(activeConfiguration.InvestigationPoint.x, 0.45f, activeConfiguration.InvestigationPoint.y), new Vector3(0.6f, 0.9f, 0.4f), propMaterial, false).transform;
            Primitive("ForegroundOcclusionTrunk_VisualOnly", PrimitiveType.Cylinder, new Vector3(-3, 0.6f, 3.6f),
                new Vector3(0.25f, 0.6f, 0.25f), wallMaterial, false);
            Primitive("ForegroundOcclusionCanopy_VisualOnly", PrimitiveType.Sphere, new Vector3(-3, 1.8f, 3.6f),
                new Vector3(2.1f, 1.3f, 1.4f), groundMaterial, false);
            if (forestPresentation)
            {
                forestPresentation.CreateScenery(runtimeRoot);
                foreach (Transform child in runtimeRoot)
                {
                    if (child.name == "WalkableGround" || child.name.StartsWith("ForegroundOcclusion", StringComparison.Ordinal))
                        child.GetComponent<Renderer>().enabled = false;
                    else if (child.name == "RuleWallVisual") forestPresentation.DressObstacle(child.gameObject);
                }
                forestPresentation.DressInvestigation(investigationView.gameObject);
            }
            boundary = Line("BattleArea", new Color(0.65f, 0.7f, 0.8f), 0.04f);
            var battle = spatialConfiguration.BattleArea;
            boundary.loop = true; boundary.positionCount = 4;
            boundary.SetPositions(new[] { new Vector3(battle.xMin, 0.03f, battle.yMin), new Vector3(battle.xMax, 0.03f, battle.yMin),
                new Vector3(battle.xMax, 0.03f, battle.yMax), new Vector3(battle.xMin, 0.03f, battle.yMax) });
            pathLine = Line("PreviewPath", new Color(0.3f, 0.85f, 1), 0.06f);
            destinationRing = Line("PreviewDestination", Color.white, 0.06f);
            actionRange = Line("CommandRange", new Color(1, 0.75f, 0.3f), 0.035f);
            movementRange = Line("MovementMaximum_ActualPathValidated", new Color(0.3f, 0.7f, 0.85f), 0.025f);
            fireballCircle = Line("FireballArea", new Color(1, 0.4f, 0.2f), 0.06f);
            for (var id = 1; id <= 4; id++) lockedCastCircles.Add(id, Line("LockedCastGround_" + id, new Color(1, 0.65f, 0.15f), 0.055f));
        }

        private LineRenderer Line(string name, Color color, float width)
        { var line = BattleDemoDrawing.CreateLine(name, runtimeRoot, markerMaterial, width); line.startColor = line.endColor = color; return line; }
        private GameObject Primitive(string name, PrimitiveType kind, Vector3 position, Vector3 scale, Material material, bool collider)
        {
            var item = GameObject.CreatePrimitive(kind); item.name = name; item.transform.SetParent(runtimeRoot, false);
            item.transform.position = position; item.transform.localScale = scale; item.GetComponent<Renderer>().sharedMaterial = material;
            if (!collider) Destroy(item.GetComponent<Collider>());
            return item;
        }
        private static Material CloneMaterial(Material template, string name, Color color)
        {
            if (!template || !template.shader) throw new InvalidOperationException("Demo 序列化材质引用缺失，请重新运行 writer。");
            return new Material(template) { name = name, color = color };
        }

        private void SetSpawnPositions()
        {
            actors[1].SetPosition(activeConfiguration.LeaderSpawn); actors[2].SetPosition(activeConfiguration.FollowerSpawn);
            actors[3].SetPosition(activeConfiguration.EnemyOneSpawn); actors[4].SetPosition(activeConfiguration.EnemyTwoSpawn);
        }

        private void Update()
        {
            if (!GameplayReady) return;
            if (Mode == BattleDemoMode.Entering && !EntryObjectsReady())
            { RollbackEntry("展开动画中必需表现对象缺失"); return; }
            feedback?.Tick(Time.unscaledDeltaTime);
            var keys = Keyboard.current;
            if (keys != null && keys.f1Key.wasPressedThisFrame) DebugVisible = !DebugVisible;
            if (keys != null && keys.f5Key.wasPressedThisFrame)
            { ResetConfirmation = true; session.SetPaused(bindingId, true); if (Mode == BattleDemoMode.Exploration) exploration.Stop(); }
            if (!focused || ResetConfirmation) { panel.Refresh(); return; }
            if (Mode == BattleDemoMode.Investigation)
            {
                if (keys != null && (keys.eKey.wasPressedThisFrame || keys.enterKey.wasPressedThisFrame || keys.escapeKey.wasPressedThisFrame)) CloseModal();
            }
            else if (Mode == BattleDemoMode.Exploration && Time.unscaledTime >= inputLockedUntil)
            {
                if (keys != null && keys.eKey.wasPressedThisFrame && CanInvestigate())
                { InvestigationRead = true; Mode = BattleDemoMode.Investigation; exploration.Stop(); }
                else
                {
                    if (keys != null && keys.jKey.wasPressedThisFrame) DebugBeginFieldAttack();
                    var input = keys == null ? Vector2.zero : new Vector2((keys.dKey.isPressed ? 1 : 0) - (keys.aKey.isPressed ? 1 : 0),
                        (keys.wKey.isPressed ? 1 : 0) - (keys.sKey.isPressed ? 1 : 0));
                    if (AutomaticExploration) exploration.Tick(input, keys != null && (keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed), Time.unscaledDeltaTime);
                }
            }
            else if (Mode == BattleDemoMode.Battle)
            {
                UpdateBattle();
                if (CanAcceptBattleInput && Time.unscaledTime >= inputLockedUntil) ReadBattleInput(keys);
            }
            panel.Refresh();
        }

        private void UpdateBattle()
        {
            if (session.Phase == BattleSessionPhase.Faulted || Snapshot?.Phase == BattlePhase.Faulted)
            { Fault(session.Diagnostic + " " + Snapshot?.Fault); return; }
            if (session.Phase == BattleSessionPhase.Ended && Snapshot?.Result != null)
            { Mode = BattleDemoMode.Result; ClearDraft(); return; }
            if (session.Phase != BattleSessionPhase.Active || Snapshot == null) return;
            if (Snapshot.Phase == BattlePhase.CanAdvance) { if (AutomaticPump) session.Pump(session.SessionId); return; }
            if (Snapshot.Phase != BattlePhase.AwaitDecision || !Snapshot.DecisionActorId.HasValue) return;
            if (Snapshot.GetActor(Snapshot.DecisionActorId.Value).Team == BattleTeam.Enemy)
            {
                if (!AutomaticEnemyTurns) return;
                if (stoppedAiToken == Snapshot.DecisionToken) return;
                var planned = session.PlanAi(session.SessionId, planningClock);
                if (planned.Accepted && planned.Intent != null)
                {
                    var reply = GameArchitecture.Interface.SendCommand(new SubmitBattleActionCommand(session.SessionId, planned.Intent));
                    if (reply.Accepted) return;
                    SetMessage("敌方行动拒绝：" + reply.Reason);
                }
                else SetMessage("敌方规划失败：" + planned.Reason);
                stoppedAiToken = Snapshot.DecisionToken ?? -1;
                return;
            }
            if (draftSession != session.SessionId || draftToken != Snapshot.DecisionToken)
            {
                ClearDraft(); draftSession = session.SessionId; draftToken = Snapshot.DecisionToken ?? -1;
                SelectMenu(BattleDemoSelection.Attack);
            }
        }

        private void ReadBattleInput(Keyboard keys)
        {
            if (keys != null)
            {
                if (keys.mKey.wasPressedThisFrame) SelectMenu(BattleDemoSelection.Move);
                else if (keys.jKey.wasPressedThisFrame) SelectMenu(BattleDemoSelection.Attack);
                else if (keys.gKey.wasPressedThisFrame) SelectMenu(BattleDemoSelection.Magic);
                else if (keys.qKey.wasPressedThisFrame) SelectMenu(BattleDemoSelection.Defend);
                else if (keys.rKey.wasPressedThisFrame) SelectMenu(BattleDemoSelection.Wait);
                if (keys.tabKey.wasPressedThisFrame)
                    CycleAttackTarget(keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed ? -1 : 1);
                var direction = new Vector2((keys.dKey.isPressed ? 1 : 0) - (keys.aKey.isPressed ? 1 : 0),
                    (keys.wKey.isPressed ? 1 : 0) - (keys.sKey.isPressed ? 1 : 0));
                MoveTacticalCursor(direction, Time.unscaledDeltaTime);
                if (keys.escapeKey.wasPressedThisFrame) CancelSelection();
                if (keys.enterKey.wasPressedThisFrame && lastUiFrame != Time.frameCount) ConfirmSelection();
            }
            var mouse = Mouse.current;
            if (mouse == null) return;
            if (mouse.rightButton.wasPressedThisFrame) CancelSelection();
            if (!mouse.leftButton.wasPressedThisFrame || lastUiFrame == Time.frameCount) return;
            var point = mouse.position.ReadValue();
            if (PointerOverUi(point)) return;
            if ((Selection == BattleDemoSelection.Attack || Selection == BattleDemoSelection.Move) && PickTarget(point) != 0) return;
            if (Selection == BattleDemoSelection.Attack || Selection == BattleDemoSelection.Move || Selection == BattleDemoSelection.Magic)
            {
                var ray = viewCamera.ScreenPointToRay(point);
                if (new Plane(Vector3.up, Vector3.zero).Raycast(ray, out var distance))
                { var world = ray.GetPoint(distance); ClickGround(new BattlePoint(world.x, world.z)); }
            }
        }

        private static bool PointerOverUi(Vector2 position)
        {
            if (!EventSystem.current) return false;
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = position }, hits);
            return hits.Count > 0;
        }
        public void NotifyUiInteraction() => lastUiFrame = Time.frameCount;

        public bool SelectMenu(BattleDemoSelection value)
        {
            if (!CanAcceptBattleInput) return false;
            if (value == BattleDemoSelection.Magic && !Snapshot.GetActor(Snapshot.DecisionActorId.Value).Definition.CanUseFireball) return false;
            Selection = value; targetActorId = null; groundTarget = null; invalidPoint = null;
            if (value == BattleDemoSelection.Attack) SelectInitialAttackTarget();
            else if (value == BattleDemoSelection.Magic)
            {
                var enemy = LivingEnemies().OrderBy(actor => actor.Position.DistanceTo(destination ?? Snapshot.GetActor(Snapshot.DecisionActorId.Value).Position)).FirstOrDefault();
                if (enemy != null) groundTarget = enemy.Position;
            }
            feedback?.Sound(BattleDemoSound.Confirm);
            RefreshPreview(); return true;
        }

        public bool ClickGround(BattlePoint point)
        {
            if (!CanAcceptBattleInput || Selection != BattleDemoSelection.Move && Selection != BattleDemoSelection.Attack && Selection != BattleDemoSelection.Magic) return false;
            var moving = Selection != BattleDemoSelection.Magic;
            if (!point.IsFinite || !space.IsPointWalkable(point, moving ? BattleDemoGeometry.NavigationRadius : 0d))
            { invalidPoint = point; SetMessage("落点不在合法地面；保留原有预览。"); DrawPreview(); return false; }
            if (moving)
            {
                var candidate = Intent(BattleCommandKind.Wait, point, null, null);
                var reply = GameArchitecture.Interface.SendQuery(new EvaluateBattleActionQuery(session.SessionId, candidate));
                if (!reply.Accepted || reply.Preview == null || !reply.Preview.IsValid)
                { invalidPoint = point; SetMessage(reply.Preview?.Message ?? reply.Reason); DrawPreview(); return false; }
                destination = point;
            }
            else groundTarget = point;
            invalidPoint = null; RefreshPreview(); return true;
        }

        public bool SelectTarget(int actorId)
        {
            if (!CanAcceptBattleInput || Selection != BattleDemoSelection.Attack) return false;
            var actor = Snapshot.Actors.FirstOrDefault(value => value.ActorId == actorId);
            if (actor == null || !actor.IsAlive || actor.Team != BattleTeam.Enemy) return false;
            targetActorId = actorId; RefreshPreview(); return true;
        }

        public int PickTarget(Vector2 screenPoint)
        {
            if (!CanAcceptBattleInput || Selection != BattleDemoSelection.Attack && Selection != BattleDemoSelection.Move) return 0;
            var scale = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
            var candidates = LivingEnemies()
                .Select(item => new { item.ActorId, Screen = (Vector2)viewCamera.WorldToScreenPoint(GetActor(item.ActorId).Root.transform.position) })
                .Where(item => ActorScreenRect(item.ActorId, scale).Contains(screenPoint))
                .OrderBy(item => Vector2.SqrMagnitude(item.Screen - screenPoint)).ThenBy(item => item.ActorId).Select(item => item.ActorId).ToArray();
            if (candidates.Length == 0) return 0;
            if (Selection == BattleDemoSelection.Move) SelectMenu(BattleDemoSelection.Attack);
            var same = Time.unscaledTime - lastPickTime <= 0.5f && Vector2.Distance(lastPickPosition, screenPoint) <= 6 * scale && candidates.SequenceEqual(lastPickCandidates);
            pickCycle = same ? (pickCycle + 1) % candidates.Length : 0;
            lastPickCandidates = candidates; lastPickPosition = screenPoint; lastPickTime = Time.unscaledTime;
            SelectTarget(candidates[pickCycle]); return candidates[pickCycle];
        }

        public void CancelSelection()
        {
            if (!CanAcceptBattleInput) return;
            feedback?.Sound(BattleDemoSound.Cancel);
            if (Selection != BattleDemoSelection.Move)
            { Selection = BattleDemoSelection.Move; targetActorId = null; groundTarget = null; }
            else destination = null;
            invalidPoint = null; RefreshPreview();
        }

        public bool ConfirmSelection()
        {
            if (!CanConfirm)
            {
                if (CanAcceptBattleInput) SetMessage(Selection == BattleDemoSelection.Move ?
                    "站位尚未执行：J 普攻 / G 火球 / Q 防御 / R 待机，选好后 Enter 执行。" : preview?.Message ?? "请先选择有效目标。");
                return false;
            }
            var reply = GameArchitecture.Interface.SendCommand(new SubmitBattleActionCommand(session.SessionId, CurrentIntent()));
            if (!reply.Accepted) { SetMessage(reply.Submission?.Message ?? reply.Reason); RefreshPreview(); return false; }
            feedback?.Sound(BattleDemoSound.Confirm);
            ClearDraft(); return true;
        }

        private BattleActionIntent Intent(BattleCommandKind kind, BattlePoint? move, int? target, BattlePoint? ground) =>
            new BattleActionIntent(Snapshot.DecisionActorId.Value, Snapshot.DecisionToken.Value, kind, move, target, ground);
        private BattleActionIntent CurrentIntent()
        {
            var kind = Selection == BattleDemoSelection.Attack ? BattleCommandKind.Attack : Selection == BattleDemoSelection.Magic ?
                BattleCommandKind.Fireball : Selection == BattleDemoSelection.Defend ? BattleCommandKind.Defend : BattleCommandKind.Wait;
            return Intent(kind, destination, targetActorId, groundTarget);
        }
        private void RefreshPreview()
        {
            preview = null;
            if (CanAcceptBattleInput)
            {
                var reply = GameArchitecture.Interface.SendQuery(new EvaluateBattleActionQuery(session.SessionId, CurrentIntent()));
                preview = reply.Preview;
                if (Selection == BattleDemoSelection.Attack && !targetActorId.HasValue) SetMessage("请选择普攻目标；移动草稿已保留。");
                else if (Selection == BattleDemoSelection.Magic && !groundTarget.HasValue) SetMessage("请选择固定火球圆心；完成时重新检查范围与墙体视线。");
                else if (preview != null) SetMessage(preview.Message);
            }
            DrawPreview(); panel?.Refresh();
        }
        private void ClearDraft()
        {
            Selection = BattleDemoSelection.Move; destination = null; groundTarget = null; targetActorId = null;
            preview = null; invalidPoint = null; draftSession = draftToken = -1;
            lastPickCandidates = Array.Empty<int>(); DrawPreview();
        }

        private void DrawPreview()
        {
            if (!boundary) return;
            var inBattle = Mode == BattleDemoMode.Entering || Mode == BattleDemoMode.Battle || Mode == BattleDemoMode.Result;
            boundary.gameObject.SetActive(inBattle);
            var show = CanAcceptBattleInput;
            pathLine.gameObject.SetActive(show && preview != null && preview.Path.Count > 1);
            if (preview != null) BattleDemoDrawing.SetPath(pathLine, preview.Path);
            destinationRing.gameObject.SetActive(show && (destination.HasValue || invalidPoint.HasValue));
            var marker = invalidPoint ?? destination;
            if (marker.HasValue && marker.Value.IsFinite)
                BattleDemoDrawing.SetCircle(destinationRing, World(marker.Value, 0.07f), BattleDemoGeometry.ActorRadius);
            destinationRing.startColor = destinationRing.endColor = invalidPoint.HasValue ? new Color(1, 0.3f, 0.3f) : Color.white;
            movementRange.gameObject.SetActive(show); actionRange.gameObject.SetActive(show && Selection != BattleDemoSelection.Move);
            fireballCircle.gameObject.SetActive(show && Selection == BattleDemoSelection.Magic && groundTarget.HasValue);
            if (show)
            {
                var current = Snapshot.GetActor(Snapshot.DecisionActorId.Value);
                BattleDemoDrawing.SetCircle(movementRange, World(current.Position, 0.04f), (float)current.Definition.MovementBudget);
                BattleDemoDrawing.SetCircle(actionRange, World(destination ?? current.Position, 0.055f),
                    Selection == BattleDemoSelection.Magic ? (float)Snapshot.Definition.Rules.FireballRange : (float)current.Definition.AttackRange);
                if (groundTarget.HasValue) BattleDemoDrawing.SetCircle(fireballCircle, World(groundTarget.Value, 0.065f), (float)Snapshot.Definition.Rules.FireballRadius);
            }
            foreach (var actor in actors.Values)
                actor.Highlight(show && Snapshot.DecisionActorId == actor.ActorId, show && targetActorId == actor.ActorId);
            foreach (var pair in lockedCastCircles)
            {
                var current = inBattle && Snapshot != null ? actors[pair.Key] : null;
                var visible = current != null && current.IsAlive && current.CastGroundTarget.HasValue;
                pair.Value.gameObject.SetActive(visible);
                if (visible) BattleDemoDrawing.SetCircle(pair.Value, World(current.CastGroundTarget.Value, 0.08f), (float)Snapshot.Definition.Rules.FireballRadius);
            }
        }

        private void TryEncounter(int enemyId, bool preemptive) => StartEncounter(enemyId, preemptive);
        private bool StartEncounter(int enemyId, bool preemptive)
        {
            if (!GameplayReady || Mode != BattleDemoMode.Exploration || exploration.EnemiesCleared || Paused || session.IsPaused) return false;
            entryRecovery = CaptureExplorationRecovery();
            Mode = BattleDemoMode.Entering;
            try
            {
                if (missingNextEntryView)
                {
                    missingNextEntryView = false;
                    if (actors[2].View) Destroy(actors[2].View);
                    RollbackEntry("展开表现对象缺失：H02 View", 2); return false;
                }
                if (!EntryObjectsReady()) { RollbackEntry("展开表现对象缺失"); return false; }
                exploration.Stop();
                if (!TryDeploy(enemyId, out var positions))
                { RollbackEntry("附近没有足够的战斗站位，请调整位置后重试。"); return false; }
                var definition = activeConfiguration.CaptureDefinition();
                var initial = new BattleInitialSnapshot(definition, actors.Values.OrderBy(actor => actor.ActorId).Select(actor =>
                    new ActorInitialState(actor.ActorId, positions[actor.ActorId], actor.Hp, actor.Ep,
                        facing: new BattlePoint(actor.FacingLeft ? -1 : 1, 0))),
                    preemptive ? BattleOpening.Preemptive : BattleOpening.Normal, exploration.LeaderId, snapshotId: "encounter-01");
                if (!EntryObjectsReady()) { RollbackEntry("创建战斗前展开表现对象缺失"); return false; }
                var reply = session.Begin(initial);
                if (!reply.Accepted) { RollbackEntry("入场校验失败：" + reply.Reason); return false; }
                SetBodies(false); ClearDraft();
                AutomaticEnemyTurns = AutomaticPump = true; stoppedAiToken = -1;
                LastEntryFailure = "";
                SetMessage(preemptive ? "先制成功 · 领队首先行动" : "进入战斗 · 正常开局");
                entryRoutine = StartCoroutine(AnimateEntry(positions));
                return true;
            }
            catch (Exception error) { RollbackEntry("入场准备失败：" + error.Message); return false; }
        }

        private bool TryDeploy(int enemyId, out Dictionary<int, BattlePoint> positions)
        {
            positions = new Dictionary<int, BattlePoint>();
            if (failNextExpansion) { failNextExpansion = false; return false; }
            var leader = actors[exploration.LeaderId];
            var contact = actors[enemyId];
            if (!space.IsPointWalkable(Point(leader.Point), BattleDemoGeometry.NavigationRadius) || !space.IsPointWalkable(Point(contact.Point), BattleDemoGeometry.NavigationRadius) ||
                Vector2.Distance(leader.Point, contact.Point) < BattleDemoGeometry.MinimumSeparation ||
                space.FindPath(Point(leader.Point), Point(contact.Point), BattleDemoGeometry.NavigationRadius).Status != BattlePathStatus.Complete) return false;
            positions.Add(leader.ActorId, Point(leader.Point)); positions.Add(contact.ActorId, Point(contact.Point));
            foreach (var actor in actors.Values.OrderBy(item => item.ActorId))
            {
                if (positions.ContainsKey(actor.ActorId)) continue;
                var candidateList = new List<BattlePoint> { Point(actor.Point) };
                candidateList.AddRange(activeConfiguration.DeploymentOffsets.Select(offset => Point(leader.Point + offset)));
                if (actor.ActorId > 2)
                {
                    var area = spatialConfiguration.BattleArea;
                    for (var x = area.xMin + activeConfiguration.DeploymentGridSpacing / 2; x < area.xMax; x += activeConfiguration.DeploymentGridSpacing)
                        for (var z = area.yMin + activeConfiguration.DeploymentGridSpacing / 2; z < area.yMax; z += activeConfiguration.DeploymentGridSpacing) candidateList.Add(new BattlePoint(x, z));
                }
                var legal = new List<Tuple<BattlePoint, double, int>>();
                for (var index = 0; index < candidateList.Count; index++)
                {
                    var candidate = candidateList[index];
                    if (!space.IsPointWalkable(candidate, BattleDemoGeometry.NavigationRadius) || positions.Values.Any(other => other.DistanceTo(candidate) < BattleDemoGeometry.MinimumSeparation)) continue;
                    var path = space.FindPath(Point(leader.Point), candidate, BattleDemoGeometry.NavigationRadius);
                    if (path.Status != BattlePathStatus.Complete) continue;
                    var length = PathLength(path.Points);
                    if (actor.ActorId <= 2 && length > activeConfiguration.DeploymentPlayerPathLimit) continue;
                    if (index == 0) { legal.Insert(0, Tuple.Create(candidate, -1d, index)); break; }
                    legal.Add(Tuple.Create(candidate, length, index));
                }
                if (legal.Count == 0) return false;
                positions.Add(actor.ActorId, legal.OrderBy(item => item.Item2).ThenBy(item => item.Item3).First().Item1);
            }
            return true;
        }

        private IEnumerator AnimateEntry(Dictionary<int, BattlePoint> positions)
        {
            if (!RunEntryPresentation(() => { })) yield break;
            var before = actors.Values.ToDictionary(actor => actor.ActorId, actor => actor.Point);
            var duration = activeConfiguration.EntryDuration;
            var elapsed = 0f;
            if (!RunEntryPresentation(() =>
            {
                foreach (var actor in actors.Values)
                    if (actor.IsAlive && Vector2.Distance(before[actor.ActorId], Vec(positions[actor.ActorId])) > 0.01f) actor.Play(CharacterMotion.Walk, true);
            })) yield break;
            while (elapsed < duration)
            {
                if (!Paused) elapsed += Mathf.Min(Time.unscaledDeltaTime, BattleDemoGeometry.MaximumTickSeconds);
                if (!RunEntryPresentation(() =>
                {
                    foreach (var actor in actors.Values) actor.SetPosition(Vector2.Lerp(before[actor.ActorId], Vec(positions[actor.ActorId]), Mathf.Clamp01(elapsed / duration)));
                    UpdateBattleCamera();
                })) yield break;
                yield return null;
            }
            if (!RunEntryPresentation(() =>
            {
                SyncViews(true);
                foreach (var actor in actors.Values) actor.Play(actor.IsAlive ? CharacterMotion.Idle : CharacterMotion.Down, true);
            })) yield break;
            Mode = BattleDemoMode.Battle; entryRoutine = null; inputLockedUntil = Time.unscaledTime + 0.1f; DrawPreview();
        }

        private bool EntryObjectsReady() => actors.Count == BattleDemoGeometry.ActorCount && actors.Values.All(actor => actor.PresentationReady);

        private bool RunEntryPresentation(Action presentation)
        {
            if (!EntryObjectsReady()) { RollbackEntry("展开动画中必需表现对象缺失"); return false; }
            try { presentation(); return true; }
            catch (Exception error) { RollbackEntry("展开动画失败：" + error.Message); return false; }
        }

        private ExplorationRecovery CaptureExplorationRecovery() => new ExplorationRecovery
        {
            Actors = actors.Values.ToDictionary(actor => actor.ActorId, actor => new RecoveryActor
            {
                Definition = actor.Definition, Position = actor.Point, Hp = actor.Hp, Ep = actor.Ep,
                FacingLeft = actor.FacingLeft, Active = !actor.Root || actor.Root.activeSelf
            }),
            LeaderId = exploration.LeaderId, EnemiesCleared = exploration.EnemiesCleared,
            AutomaticExploration = AutomaticExploration, AutomaticEnemyTurns = AutomaticEnemyTurns, AutomaticPump = AutomaticPump
        };

        private void RollbackEntry(string reason, int forceRebuildActorId = 0)
        {
            StopEntry();
            // Invalidate the old session before any view recreation or cancellation callback can run.
            session.End(session.SessionId);
            playback.Cancel(); feedback?.Clear();
            LastEntryFailure = reason;
            try
            {
                if (entryRecovery == null) throw new InvalidOperationException("缺少入场前探索恢复快照");
                foreach (var pair in entryRecovery.Actors)
                {
                    var actor = actors[pair.Key]; var saved = pair.Value;
                    if (pair.Key == forceRebuildActorId || !actor.PresentationReady)
                    {
                        if (actor.Root) { actor.Root.SetActive(false); Destroy(actor.Root); }
                        actor = new BattleDemoActor(pair.Key, activeConfiguration.ActorPrefabs[pair.Key - 1], runtimeRoot, viewCamera, markerMaterial);
                        if (forestPresentation) forestPresentation.BindCharacter(actor.View);
                        actors[pair.Key] = actor;
                    }
                    actor.SetResources(saved.Definition, saved.Hp, saved.Ep);
                    actor.SetPosition(saved.Position); actor.SetFacing(saved.FacingLeft);
                    actor.Root.SetActive(saved.Active); actor.Play(actor.IsAlive ? CharacterMotion.Idle : CharacterMotion.Down, true);
                }
                Mode = BattleDemoMode.Exploration;
                RebindSession();
                ClearDraft(); SetBodies(true);
                exploration.EnemiesCleared = entryRecovery.EnemiesCleared;
                exploration.SetLeader(entryRecovery.LeaderId); exploration.SuppressFailedEncounter();
                AutomaticExploration = entryRecovery.AutomaticExploration;
                AutomaticEnemyTurns = entryRecovery.AutomaticEnemyTurns; AutomaticPump = entryRecovery.AutomaticPump;
                cameraRig.enabled = true; cameraRig.Configure(actors[entryRecovery.LeaderId].Root.transform);
                if (forestPresentation) forestPresentation.FollowFocus(viewCamera, actors[entryRecovery.LeaderId].Root.transform);
                inputLockedUntil = Time.unscaledTime + 0.15f;
                SetMessage(reason + "；已恢复探索，请调整位置后重试。"); panel?.Refresh();
            }
            catch (Exception error)
            {
                RebindSession();
                Fault("入场回滚失败：" + error.Message);
            }
        }

        public bool DebugStartBattle(bool preemptive = false)
        {
            if (!GameplayReady || Mode != BattleDemoMode.Exploration || Paused || session.IsPaused) return false;
            if (!EntryObjectsReady())
            { entryRecovery = CaptureExplorationRecovery(); RollbackEntry("入场准备前必需表现对象缺失"); return false; }
            // A debug start establishes a reproducible legal encounter before using the ordinary entry flow.
            actors[exploration.LeaderId].SetPosition(new Vector2(4.2f, -1));
            actors[3].SetPosition(new Vector2(5, -1));
            actors[exploration.LeaderId == 1 ? 2 : 1].SetPosition(new Vector2(3, -1));
            actors[4].SetPosition(new Vector2(7, 2));
            Physics.SyncTransforms();
            return StartEncounter(3, preemptive);
        }
        public bool DebugLoadFixture(BattleDemoFixture fixture)
        {
            if (!GameplayReady || Paused || session.IsPaused) return false;
            if (Mode == BattleDemoMode.Exploration || entryRecovery == null) entryRecovery = CaptureExplorationRecovery();
            if (!EntryObjectsReady()) { RollbackEntry("固定局面准备前必需表现对象缺失"); return false; }
            StopEntry(); playback.Cancel(); exploration.Stop(); SetBodies(false);
            RebindSession();
            var reply = session.Begin(BattleDemoDefinitions.CreateFixture(fixture));
            if (!reply.Accepted) { SetMessage(reply.Reason); return false; }
            SyncViews(false);
            Mode = BattleDemoMode.Entering; ClearDraft();
            AutomaticEnemyTurns = false; AutomaticPump = true; stoppedAiToken = -1;
            var positions = session.InitialSnapshot.Actors.ToDictionary(actor => actor.ActorId, actor => actor.Position);
            entryRoutine = StartCoroutine(AnimateEntry(positions));
            SetMessage("固定局面 " + fixture + " · 通过公共指令入口验证"); return true;
        }
        public void DebugFailNextExpansion() => failNextExpansion = true;
        public void DebugMissingNextEntryView() => missingNextEntryView = true;
        public void DebugSuppressNextPlaybackCompletion() { if (playback != null) playback.SuppressNextCompletion = true; }
        public bool DebugDeliverLateCallback() => playback != null && playback.DeliverOldCallback();
        public bool DebugDeliverLateCallback(long oldSessionId) => playback != null && playback.DeliverOldCallback(oldSessionId);
        public string DebugExportDiagnostics() => session?.ExportDiagnostics() ?? "Demo not prepared";
        public void DebugSetPaused(bool value) { focused = !value; planningClock.SetPaused(value); session?.SetPaused(bindingId, value); }
        public bool DebugSetPlayerResources(int actorId, int hp, int ep)
        {
            if (!GameplayReady || Mode != BattleDemoMode.Exploration || actorId < 1 || actorId > 2) return false;
            actors[actorId].SetResourceValues(hp, ep); actors[actorId].Play(hp <= 0 ? CharacterMotion.Down : CharacterMotion.Idle, true);
            panel.Refresh(); return true;
        }
        public bool DebugClearEp() => DebugSetPlayerResources(2, actors.TryGetValue(2, out var actor) ? actor.Hp : 0, 0);
        public bool DebugMoveExploration(Vector2 input, bool running, float deltaTime)
        {
            if (!GameplayReady || Mode != BattleDemoMode.Exploration || Paused) return false;
            exploration.Tick(input, running, deltaTime); return true;
        }
        public bool DebugBeginFieldAttack()
        {
            if (!GameplayReady || Mode != BattleDemoMode.Exploration || Paused || session.IsPaused) return false;
            if (!exploration.TryStartAttack()) return false;
            feedback?.ExplorationSwing(exploration.Leader); return true;
        }
        public bool DebugPlaceExplorationActor(int actorId, BattlePoint point)
        {
            if (!GameplayReady || Mode != BattleDemoMode.Exploration || !point.IsFinite || !actors.ContainsKey(actorId)) return false;
            actors[actorId].SetPosition(point); exploration.ResetTrail(); Physics.SyncTransforms(); return true;
        }
        public void DebugResetDemo()
        {
            if (!GameplayReady) return;
            // 先验证并捕获，坏配置不会先终止当前场；取消旧端口后统一更新所有调参消费者。
            var nextConfiguration = CaptureConfiguration();
            StopEntry(); session.End(session.SessionId); ResetConfirmation = false;
            playback.Cancel(); feedback?.Clear(); ClearDraft();
            var previousConfiguration = activeConfiguration;
            activeConfiguration = nextConfiguration;
            playback.UpdateSettings(activeConfiguration.PlaybackSpeed);
            CreateExploration(); RebindSession();
            if (previousConfiguration) Destroy(previousConfiguration);
            var definition = activeConfiguration.CaptureDefinition();
            foreach (var actor in actors.Values)
            {
                actor.Root.SetActive(true); var stats = definition.Actors.First(item => item.ActorId == actor.ActorId);
                actor.SetResources(stats, stats.MaxHp, stats.MaxEp); actor.SetFacing(actor.ActorId > 2); actor.Play(CharacterMotion.Idle, true);
            }
            SetSpawnPositions();
            if (investigationView) investigationView.position = new Vector3(activeConfiguration.InvestigationPoint.x, 0.45f, activeConfiguration.InvestigationPoint.y);
            SetBodies(true); exploration.Reset(); InvestigationRead = false; failNextExpansion = false;
            missingNextEntryView = false; entryRecovery = null; LastEntryFailure = "";
            Mode = BattleDemoMode.Exploration; cameraRig.enabled = true; cameraRig.Configure(actors[1].Root.transform);
            if (forestPresentation) forestPresentation.FollowFocus(viewCamera, actors[1].Root.transform);
            AutomaticEnemyTurns = AutomaticPump = AutomaticExploration = true; stoppedAiToken = -1;
            inputLockedUntil = Time.unscaledTime + 0.15f; DrawPreview(); SetMessage("Demo 已重置。"); panel.Refresh();
        }

        public bool RetryBattle()
        {
            if (!GameplayReady || Paused || session.IsPaused || Mode != BattleDemoMode.Result || Snapshot?.Result?.Outcome != BattleOutcome.Defeat) return false;
            Mode = BattleDemoMode.Entering;
            var reply = session.Retry(session.SessionId);
            if (!reply.Accepted) { Fault("无法恢复本场战斗，请重新开始 Demo。" + reply.Reason); return false; }
            SyncViews(false);
            ClearDraft(); SetBodies(false); stoppedAiToken = -1;
            entryRoutine = StartCoroutine(AnimateEntry(session.InitialSnapshot.Actors.ToDictionary(actor => actor.ActorId, actor => actor.Position)));
            return true;
        }

        public bool ContinueAfterVictory()
        {
            if (!GameplayReady || Paused || session.IsPaused || Mode != BattleDemoMode.Result || Snapshot?.Result?.Outcome != BattleOutcome.Victory) return false;
            SyncViews(true);
            var leader = Snapshot.Actors.Where(actor => actor.Team == BattleTeam.Player && actor.IsAlive).OrderBy(actor => actor.ActorId).FirstOrDefault();
            if (leader == null) { Fault("胜利结果中没有存活队员。"); return false; }
            session.End(session.SessionId); RebindSession(); exploration.EnemiesCleared = true; exploration.SetLeader(leader.ActorId);
            actors[3].Root.SetActive(false); actors[4].Root.SetActive(false); SetBodies(true);
            foreach (var actor in actors.Values) if (actor.ActorId <= 2) actor.Play(actor.IsAlive ? CharacterMotion.Idle : CharacterMotion.Down, true);
            Mode = BattleDemoMode.Exploration; ClearDraft(); cameraRig.enabled = true; cameraRig.Configure(actors[leader.ActorId].Root.transform);
            if (forestPresentation) forestPresentation.FollowFocus(viewCamera, actors[leader.ActorId].Root.transform);
            inputLockedUntil = Time.unscaledTime + 0.15f; SetMessage("胜利 · 保留 HP / EP，恢复探索。"); panel.Refresh(); return true;
        }

        public void CloseModal()
        {
            if (ResetConfirmation) { ResetConfirmation = false; session.SetPaused(bindingId, !focused); return; }
            if (Mode == BattleDemoMode.Investigation)
            { Mode = BattleDemoMode.Exploration; inputLockedUntil = Time.unscaledTime + 0.1f; }
        }
        private bool CanInvestigate() => exploration != null && Vector2.Distance(exploration.Leader.Point, activeConfiguration.InvestigationPoint) <= activeConfiguration.InvestigationRadius &&
            space.HasLineOfSight(Point(exploration.Leader.Point), Point(activeConfiguration.InvestigationPoint));
        public bool DebugInvestigate()
        {
            if (!GameplayReady || Mode != BattleDemoMode.Exploration || !CanInvestigate()) return false;
            InvestigationRead = true; Mode = BattleDemoMode.Investigation; exploration.Stop(); panel.Refresh(); return true;
        }

        private void SessionChanged() { DrawPreview(); }
        private void OnObservedEvent(BattleEvent item)
        {
            var text = "AT " + session.PendingBatch?.At + " #" + item.Sequence + " " + item.Kind + " A" + item.ActorId +
                (item.TargetActorId.HasValue ? " → " + item.TargetActorId : "") + (item.Amount != 0 ? " " + item.Amount : "");
            eventLog.Enqueue(text); while (eventLog.Count > 6) eventLog.Dequeue();
            Debug.Log("[ATBattle] sid=" + session.SessionId + " " + text, this);
            DrawPreview();
            panel?.Refresh();
        }
        private void SetMessage(string text) { message = text ?? ""; }
        private void Fault(string text)
        { message = text ?? "未知运行错误"; Mode = BattleDemoMode.Fault; if (GameplayReady) session?.SetPaused(bindingId, true); panel?.Refresh(); Debug.LogError("[ATBattle] " + message, this); }
        private void SyncViews(bool position)
        { if (Snapshot != null) foreach (var snapshot in Snapshot.Actors) actors[snapshot.ActorId].Apply(snapshot, position); }
        private void SetBodies(bool value)
        { foreach (var actor in actors.Values) actor.Body.enabled = value && actor.IsAlive && actor.Root.activeSelf; Physics.SyncTransforms(); }
        private void StopEntry() { if (entryRoutine != null) StopCoroutine(entryRoutine); entryRoutine = null; }
        private void RebindSession()
        { session.Bind(space, playback); bindingId = session.BindingId; session.SetPaused(bindingId, Paused); }

        private void LateUpdate()
        { if (GameplayReady && (Mode == BattleDemoMode.Entering || Mode == BattleDemoMode.Battle || Mode == BattleDemoMode.Result)) UpdateBattleCamera(); }
        private void UpdateBattleCamera()
        {
            if (!cameraRig || actors.Count == 0) return;
            if (actors.Values.Any(actor => !actor.Root)) return;
            cameraRig.enabled = false;
            var bounds = new Bounds(actors[1].Root.transform.position, Vector3.zero);
            foreach (var actor in actors.Values) bounds.Encapsulate(actor.Root.transform.position);
            var center = bounds.center + new Vector3(1.6f, 0.7f, -0.6f);
            battleFocus.position = center;
            // Preserve the current exploration observation direction and field of view.
            var tangent = Mathf.Tan(viewCamera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            var widthDistance = (bounds.extents.x + 3.2f) / (tangent * Mathf.Max(0.5f, viewCamera.aspect) * 0.72f);
            var depthDistance = (bounds.extents.z * Mathf.Sin(cameraRig.Pitch * Mathf.Deg2Rad) + 3.2f) / (tangent * 0.65f);
            var distance = Mathf.Max(18, widthDistance, depthDistance);
            viewCamera.transform.position = center - viewCamera.transform.forward * distance;
        }
        private void OnApplicationFocus(bool value)
        { focused = value; planningClock.SetPaused(!value); session?.SetPaused(bindingId, !value || ResetConfirmation); }
        private void OnDestroy()
        {
            destroyed = true; GameplayReady = false; StopEntry();
            if (session != null)
            { session.Changed -= SessionChanged; if (session.BindingId == bindingId) session.Unbind(); }
            playback?.Cancel();
            feedback?.Dispose();
            if (panel && panel.IsBoundTo(this)) UIKit.ClosePanel<BattleDemoPanel>();
            panelLoader?.Dispose(); space?.Dispose();
            if (uiRoot)
            {
                uiRoot.SetResolution((int)previousUiResolution.x, (int)previousUiResolution.y, previousUiMatch);
                uiRoot.Canvas.renderMode = previousUiRenderMode;
                if (uiRoot.UICamera) uiRoot.UICamera.gameObject.SetActive(previousUiCameraActive);
            }
            if (activeConfiguration) Destroy(activeConfiguration);
            if (markerMaterial) Destroy(markerMaterial); if (groundMaterial) Destroy(groundMaterial);
            if (wallMaterial) Destroy(wallMaterial); if (propMaterial) Destroy(propMaterial);
        }

        public string PartySummary
        {
            get
            {
                var text = new StringBuilder();
                foreach (var actor in actors.Values.Where(actor => actor.ActorId <= 2).OrderBy(actor => actor.ActorId))
                    text.Append(actor.ActorId == LeaderActorId ? "领队 " : "队员 ").Append(actor.DisplayName).Append("   HP ").Append(actor.Hp).Append('/').Append(actor.MaxHp)
                        .Append("   EP ").Append(actor.Ep).Append('/').Append(actor.MaxEp).Append(actor.IsAlive ? "" : " [倒下]").Append("     ");
                return text.ToString();
            }
        }
        public string HelpText => Mode == BattleDemoMode.Exploration ?
            (CanInvestigate() ? "E 调查石碑    " : "") + "WASD 移动 · Shift 跑步 · J 先制攻击 · F1 调试 · F5 重置" :
            Mode == BattleDemoMode.Battle ? "WASD 调整落点 · J 普攻 · G 火球 · Q 防御 · R 待机 · Tab 切目标 · Esc 返回 · Enter 执行" : message;
        public string SelectionSummary
        {
            get
            {
                if (Mode != BattleDemoMode.Battle) return message;
                if (!CanAcceptBattleInput) return session?.Phase == BattleSessionPhase.Playing ? "正在播放已确认行动；下一阶段等待表现结束。" : message;
                var current = Snapshot.GetActor(Snapshot.DecisionActorId.Value);
                var text = new StringBuilder(current.Definition.DisplayName + "  [" + SelectionLabel + "]  ");
                text.Append("移动 ").Append((preview?.PathLength ?? 0).ToString("0.00")).Append('/').Append(current.Definition.MovementBudget.ToString("0.0"));
                if (preview != null && Selection != BattleDemoSelection.Move) text.Append(" 米   EP ").Append(preview.EpCost).Append("   再次就绪 ").Append(preview.NextReadyAt?.ToString() ?? "—")
                    .Append(preview.ResolveAt.HasValue ? "   吟唱完成 " + preview.ResolveAt : "");
                if (targetActorId.HasValue)
                {
                    var target = Snapshot.GetActor(targetActorId.Value);
                    text.Append("\n目标 ").Append(target.Definition.DisplayName).Append(" HP ").Append(target.Hp)
                        .Append("   距离 ").Append((destination ?? current.Position).DistanceTo(target.Position).ToString("0.00"));
                }
                if (preview != null && preview.PredictedHits.Count > 0)
                    text.Append("   预计命中 ").Append(string.Join("、", preview.PredictedHits.Select(hit => Snapshot.GetActor(hit.TargetActorId).Definition.DisplayName + " -" + hit.Damage)));
                text.Append("\n").Append(message);
                if (Selection == BattleDemoSelection.Move) text.Append("  站位预览；选择指令后一起执行。");
                return text.ToString();
            }
        }
        private static double PathLength(IReadOnlyList<BattlePoint> points)
        { var length = 0d; for (var index = 1; index < points.Count; index++) length += points[index - 1].DistanceTo(points[index]); return length; }
        private static BattlePoint Point(Vector2 value) => new BattlePoint(value.x, value.y);
        private static Vector2 Vec(BattlePoint value) => new Vector2((float)value.X, (float)value.Z);
        private static Vector3 World(BattlePoint value, float y) => new Vector3((float)value.X, y, (float)value.Z);
        private sealed class PlanningClock : IBattlePlanningClock
        {
            private readonly System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();
            public double ElapsedMilliseconds => timer.Elapsed.TotalMilliseconds;
            public void SetPaused(bool value) { if (value) timer.Stop(); else timer.Start(); }
        }
    }
}
