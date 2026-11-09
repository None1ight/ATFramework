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
using UnityEngine.InputSystem;

namespace ATFramework.Unity.Battle.Demo
{
    public enum BattleDemoMode
    {
        Preparing,
        Exploration,
        Investigation,
        Entering,
        Battle,
        Result,
        Fault
    }

    public enum BattleDemoSelection
    {
        Move,
        Attack,
        Magic,
        Defend,
        Wait
    }

    /// <summary>独立可玩样例；应用层拥有会话，场景拥有输入、视图和探索恢复。</summary>
    public sealed partial class BattleDemoController : MonoBehaviour
    {
        public const string ReadyLog = "[ATFramework] Battle Demo gameplay ready.";
        [SerializeField]
        private BattleDemoConfiguration configuration;
        private BattleDemoConfiguration preparedConfiguration;
        private BattleDemoConfiguration activeConfiguration => encounter?.Configuration ?? preparedConfiguration;

        private BattleTurnInteraction interaction;
        private BattleEncounterFlow encounter;
        private readonly BattleDemoAutomation automation = new BattleDemoAutomation();
        private BattleDemoMode preparationMode = BattleDemoMode.Preparing;
        private Vector3 battleCameraVelocity;
        [SerializeField]
        private Camera viewCamera;
        private readonly Dictionary<int, BattleDemoActor> actors = new Dictionary<int, BattleDemoActor>();
        private readonly Queue<string> eventLog = new Queue<string>();
        private UnityBattleSpace space;
        private UnityBattleSpaceConfiguration spatialConfiguration;
        private BattleDemoExploration exploration => encounter?.Exploration;

        private BattleDemoPlayback playback;
        private BattleDemoFeedback feedback;
        private BattleDemoPanelLoader panelLoader;
        private BattleDemoPanel panel;
        private IBattleSessionSystem session;
        private BattleDemoCameraRig cameraRig;
        private Transform runtimeRoot;
        private Transform battleFocus;
        private Transform investigationView;
        private Material markerMaterial;
        private Material groundMaterial;
        private Material wallMaterial;
        private Material propMaterial;
        private ForestScenePresentation forestPresentation;
        private LineRenderer boundary;
        private LineRenderer pathLine;
        private LineRenderer destinationRing;
        private LineRenderer actionRange;
        private LineRenderer movementRange;
        private LineRenderer fireballCircle;
        private readonly Dictionary<int, LineRenderer> lockedCastCircles = new Dictionary<int, LineRenderer>();
        private long bindingId => encounter?.BindingId ?? 0;

        private bool destroyed;
        private bool focused = true;
        private bool gameplayReady;
        private UIRoot uiRoot;
        private Vector2 previousUiResolution;
        private float previousUiMatch;
        private RenderMode previousUiRenderMode;
        private bool previousUiCameraActive;
        private readonly PlanningClock planningClock = new PlanningClock();
        private long stoppedAiToken = -1;
        private string message = "正在准备地图、角色与战斗会话…";
        public bool GameplayReady
        {
            get => gameplayReady
            && session
            != null
            && encounter
            != null
            && session.BindingId
            == bindingId; private set => gameplayReady = value;
        }
        public BattleDemoMode Mode => encounter?.Mode ?? preparationMode;
        public BattleDemoSelection Selection => interaction?.Selection ?? BattleDemoSelection.Move;
        public bool InvestigationRead => encounter?.InvestigationRead ?? false;
        public bool ResetConfirmation
        {
            get; private set;
        }
        public bool DebugVisible
        {
            get; private set;
        }
        public bool AutomaticEnemyTurns
        {
            get => automation.EnemyTurns; set => automation.EnemyTurns = value;
        }
        public bool AutomaticPump
        {
            get => automation.Pump; set => automation.Pump = value;
        }
        public bool AutomaticExploration
        {
            get => automation.Exploration; set => automation.Exploration = value;
        }
        public bool Paused => !focused || ResetConfirmation;
        public string LastMessage => message;
        public string LastEntryFailure => encounter?.LastEntryFailure ?? "";
        public Camera ViewCamera => viewCamera;
        public IBattleSessionSystem Session => session;
        public BattleViewSnapshot Snapshot => session?.Snapshot;
        public BattleDemoPanel Panel => panel;
        public PartySnapshot PartySnapshot => encounter?.PartySnapshot;
        public BattlePreview Preview => interaction?.Preview;
        public BattlePoint? DraftDestination => interaction?.Destination;
        public BattlePoint? DraftGroundTarget => interaction?.GroundTarget;
        public int? DraftTargetActorId => interaction?.TargetActorId;
        public int LeaderActorId => exploration?.LeaderId ?? 1;
        public long OldPlaybackCallbackSessionId => playback?.OldCallbackSessionId ?? 0;
        public bool CanAcceptBattleInput => interaction?.CanAcceptBattleInput ?? false;
        public bool CanConfirm => interaction?.CanConfirm ?? false;
        public string EventLogText => "Session "
            + session?.SessionId
            + " / Binding "
            + bindingId
            + " / "
            + session?.Phase
            + "\n"
            + string.Join(
            "\n",
            actors.Values.OrderBy(
                actor => actor.ActorId
            ).Select(
                actor => actor.ActorId + " 逻辑脚底 " + actor.Point.ToString("F2")
            )
        ) + "\n" + string.Join(
            "\n",
            eventLog.ToArray()
        );
        public string ModeLabel => Mode
            == BattleDemoMode.Preparing
            ? "准备中"
            : Mode
            == BattleDemoMode.Exploration
            ? "探索"
            : Mode
            == BattleDemoMode.Investigation
            ? "调查"
            : Mode
            == BattleDemoMode.Entering
            ? "进入战斗"
            : Mode
            == BattleDemoMode.Result
            ? "战斗结算"
            : Mode
            == BattleDemoMode.Fault
            ? "运行异常"
            : session?.Phase
            == BattleSessionPhase.Playing
            ? "行动表现"
            : CanAcceptBattleInput
            ? "指令战斗 · 玩家决策"
            : "指令战斗 · 敌方 / AT 推进";

        /// <summary>准备前设置资源；准备后仅替换调参。探索/结算立即新开局，其余阶段暂存到重置；本场重试不变。</summary>
        public void Configure(BattleDemoConfiguration value, Camera camera)
        {
            if (!GameplayReady)
            {
                configuration = value;
                viewCamera = camera;
                return;
            }

            if (!value)
            {
                throw new ArgumentNullException(nameof(value));
            }

            value.ValidateTuning(spatialConfiguration);
            value.ValidateResources(camera);
            if (camera
                != viewCamera
                || value.PanelPrefab
                != activeConfiguration.PanelPrefab
                || value.MarkerMaterial
                != activeConfiguration.MarkerMaterial
                || value.SurfaceMaterial
                != activeConfiguration.SurfaceMaterial
                || !value.ActorPrefabs.SequenceEqual(
                activeConfiguration.ActorPrefabs
            ))
            {
                throw new InvalidOperationException("GameplayReady 后只支持替换调参；资源或相机变化需要重新加载场景。");
            }

            configuration = value;
            if (Mode == BattleDemoMode.Exploration || Mode == BattleDemoMode.Result)
            {
                DebugResetDemo();
            }
        }

        private BattleDemoConfiguration CaptureConfiguration()
        {
            if (!configuration)
            {
                throw new BattlePreparationException("Configuration: 缺少配置引用");
            }

            configuration.ValidateTuning(spatialConfiguration);
            configuration.ValidateResources(viewCamera);
            // Unity 复制序列化数组及嵌套调参，隔离 Inspector 或调用方随后对源资产的修改。
            var captured = Instantiate(configuration);
            captured.CopyRuntimeDefinitionsFrom(configuration);
            return captured;
        }

        public BattleDemoActor GetActor(int actorId)
        {
            return actors.TryGetValue(actorId, out var actor) ? actor : null;
        }

        private IEnumerator Start()
        {
            var deadline = Time.realtimeSinceStartup + 20;
            while (!destroyed)
            {
                if (GameArchitecture.IsInitialized)
                {
                    session = GameArchitecture.Interface.GetSystem<IBattleSessionSystem>();
                    if (session != null && GameArchitecture.Interface.SendQuery(new IsApplicationReadyQuery()))
                    {
                        break;
                    }
                }

                if (Time.realtimeSinceStartup >= deadline)
                {
                    Fault("战斗系统未注册，请检查 GameEntry 和 ApplicationReady。");
                    yield break;
                }

                yield return null;
            }

            if (destroyed)
            {
                yield break;
            }

            try
            {
                Prepare();
            }
            catch (Exception error)
            {
                Fault("Demo 准备失败：" + error.Message);
                Debug.LogException(error, this);
                yield break;
            }

            // Required Spine initialization and UIKit OnOpen must have reached their first frame.
            yield return null;
            if (!panel || !panel.IsBound || session.Phase != BattleSessionPhase.Ready)
            {
                Fault("地图或界面绑定未完成。");
                yield break;
            }

            GameplayReady = true;
            encounter.MarkReady();
            SetMessage("WASD 移动 · Shift 跑步 · E 调查 · J 原野先制攻击");
            Debug.Log(ReadyLog, this);
            panel.Refresh();
        }

        private void Prepare()
        {
            spatialConfiguration = UnityBattleSpaceConfiguration.CreateDemo();
            preparedConfiguration = CaptureConfiguration();
            runtimeRoot = new GameObject("ATBattleDemo.Runtime").transform;
            runtimeRoot.SetParent(transform, false);
            forestPresentation = GetComponent<ForestScenePresentation>();
            space = new UnityBattleSpace(spatialConfiguration, runtimeRoot);
            markerMaterial = CloneMaterial(activeConfiguration.MarkerMaterial, "BattleMarkers", Color.white);
            groundMaterial = CloneMaterial(
                activeConfiguration.SurfaceMaterial,
                "BattleGround",
                new Color(0.25f, 0.29f, 0.29f)
            );
            wallMaterial = CloneMaterial(
                activeConfiguration.SurfaceMaterial,
                "RuleWalls",
                new Color(0.27f, 0.3f, 0.36f)
            );
            propMaterial = CloneMaterial(
                activeConfiguration.SurfaceMaterial,
                "Investigation",
                new Color(0.52f, 0.56f, 0.6f)
            );
            CreateMapViews();
            var definition = activeConfiguration.CaptureDefinition();
            var party = new PartyState(definition);
            for (var index = 0; index < BattleDemoGeometry.ActorCount; index++)
            {
                var actor = new BattleDemoActor(
                    index + 1,
                    activeConfiguration.ActorPrefabs[index],
                    runtimeRoot,
                    viewCamera,
                    markerMaterial
                );
                if (forestPresentation)
                {
                    forestPresentation.BindCharacter(actor.View);
                }

                var stats = definition.Actors.First(item => item.ActorId == actor.ActorId);
                var member = stats.Team == BattleTeam.Player ? party.ReadSnapshot().GetActor(stats.ActorId) : null;
                actor.SetResources(stats, member?.Hp ?? stats.MaxHp, member?.Ep ?? stats.MaxEp);
                actors.Add(actor.ActorId, actor);
            }

            SetSpawnPositions();
            Physics.SyncTransforms();
            feedback = new BattleDemoFeedback(runtimeRoot, markerMaterial, actors, () => panel);
            playback = new BattleDemoPlayback(
                this,
                actors,
                activeConfiguration.PlaybackSpeed,
                OnObservedEvent,
                feedback,
                authoritativeSnapshot: () => Snapshot
            );
            interaction = new BattleTurnInteraction(
                session,
                space,
                actors,
                viewCamera,
                () => GameplayReady && Mode == BattleDemoMode.Battle && !Paused,
                runtimeRoot,
                markerMaterial,
                (id, intent) => GameArchitecture.Interface.SendQuery(new EvaluateBattleActionQuery(id, intent)),
                (
                    id,
                    intent,
                    movement
                ) => GameArchitecture.Interface.SendCommand(
                    new SubmitBattleActionCommand(id, intent, movement)
                ),
                sound => feedback?.Sound(sound),
                SetMessage,
                () => message,
                activeConfiguration.TacticalMoveSpeed
            );
            interaction.Changed += RefreshInteractionView;
            encounter = new BattleEncounterFlow(
                session,
                space,
                actors,
                viewCamera,
                activeConfiguration,
                spatialConfiguration,
                party,
                playback,
                feedback,
                interaction,
                automation,
                new BattleEncounterPresentation(
                    StartCoroutine,
                    StopCoroutine,
                    RecreateActor,
                    FollowLeader,
                    UpdateBattleCamera,
                    ResetFieldViews,
                    RefreshInteractionView
                ),
                () => GameplayReady,
                () => Paused,
                SetMessage,
                ReportEncounterFault
            );
            encounter.BattlePrepared += ResetEnemyDecision;
            encounter.BindSession();
            cameraRig = viewCamera.GetComponent<BattleDemoCameraRig>();
            if (!cameraRig)
            {
                cameraRig = viewCamera.gameObject.AddComponent<BattleDemoCameraRig>();
            }

            cameraRig.Configure(actors[1].Root.transform);
            if (forestPresentation)
            {
                forestPresentation.FollowFocus(viewCamera, actors[1].Root.transform);
            }

            battleFocus = new GameObject("BattleFocus").transform;
            battleFocus.SetParent(runtimeRoot, false);
            panelLoader = new BattleDemoPanelLoader(activeConfiguration.PanelPrefab);
            uiRoot = UIKit.Root;
            previousUiResolution = uiRoot.GetResolution();
            previousUiMatch = uiRoot.GetMatchOrWidthOrHeight();
            previousUiRenderMode = uiRoot.Canvas.renderMode;
            previousUiCameraActive = uiRoot.UICamera && uiRoot.UICamera.gameObject.activeSelf;
            uiRoot.SetResolution(1920, 1080, 0.5f);
            uiRoot.ScreenSpaceOverlayRenderMode();
            panel = UIKit.OpenPanel<BattleDemoPanel>(UILevel.Common, new BattleDemoPanelData { Controller = this });
            DrawPreview();
        }

        private void CreateMapViews()
        {
            foreach (var area in spatialConfiguration.GroundAreas)
            {
                Primitive(
                    "WalkableGround",
                    PrimitiveType.Cube,
                    new Vector3(area.center.x, -0.12f, area.center.y),
                    new Vector3(area.width, 0.24f, area.height),
                    groundMaterial,
                    true
                );
            }

            foreach (var wall in spatialConfiguration.Walls)
            {
                Primitive("RuleWallVisual", PrimitiveType.Cube, wall.center, wall.size, wallMaterial, false);
            }

            investigationView = Primitive(
                "InvestigationStone",
                PrimitiveType.Cube,
                new Vector3(activeConfiguration.InvestigationPoint.x, 0.45f, activeConfiguration.InvestigationPoint.y),
                new Vector3(0.6f, 0.9f, 0.4f),
                propMaterial,
                false
            ).transform;
            Primitive(
                "ForegroundOcclusionTrunk_VisualOnly",
                PrimitiveType.Cylinder,
                new Vector3(-3, 0.6f, 3.6f),
                new Vector3(0.25f, 0.6f, 0.25f),
                wallMaterial,
                false
            );
            Primitive(
                "ForegroundOcclusionCanopy_VisualOnly",
                PrimitiveType.Sphere,
                new Vector3(-3, 1.8f, 3.6f),
                new Vector3(2.1f, 1.3f, 1.4f),
                groundMaterial,
                false
            );
            if (forestPresentation)
            {
                forestPresentation.CreateScenery(runtimeRoot);
                foreach (Transform child in runtimeRoot)
                {
                    if (child.name == "WalkableGround" || child.name.StartsWith(
                        "ForegroundOcclusion",
                        StringComparison.Ordinal
                    ))
                    {
                        child.GetComponent<Renderer>().enabled = false;
                    }
                    else if (child.name == "RuleWallVisual")
                    {
                        forestPresentation.DressObstacle(child.gameObject);
                    }
                }

                forestPresentation.DressInvestigation(investigationView.gameObject);
            }

            boundary = Line("BattleArea", new Color(0.65f, 0.7f, 0.8f), 0.04f);
            var battle = spatialConfiguration.BattleArea;
            boundary.loop = true;
            boundary.positionCount = 4;
            boundary.SetPositions(
                new[] { new Vector3(
                    battle.xMin,
                    0.03f,
                    battle.yMin
                ), new Vector3(
                    battle.xMax,
                    0.03f,
                    battle.yMin
                ), new Vector3(
                    battle.xMax,
                    0.03f,
                    battle.yMax
                ), new Vector3(
                    battle.xMin,
                    0.03f,
                    battle.yMax
                ) }
            );
            pathLine = Line("PreviewPath", new Color(0.3f, 0.85f, 1), 0.06f);
            destinationRing = Line("PreviewDestination", Color.white, 0.06f);
            actionRange = Line("CommandRange", new Color(1, 0.75f, 0.3f), 0.035f);
            movementRange = Line("MovementMaximum_ActualPathValidated", new Color(0.3f, 0.7f, 0.85f), 0.025f);
            fireballCircle = Line("FireballArea", new Color(1, 0.4f, 0.2f), 0.06f);
            for (var id = 1; id <= 4; id++)
            {
                lockedCastCircles.Add(id, Line("LockedCastGround_" + id, new Color(1, 0.65f, 0.15f), 0.055f));
            }
        }

        private LineRenderer Line(string name, Color color, float width)
        {
            var line = BattleDemoDrawing.CreateLine(name, runtimeRoot, markerMaterial, width);
            line.startColor = line.endColor = color;
            return line;
        }

        private GameObject Primitive(
            string name,
            PrimitiveType kind,
            Vector3 position,
            Vector3 scale,
            Material material,
            bool collider
        )
        {
            var item = GameObject.CreatePrimitive(kind);
            item.name = name;
            item.transform.SetParent(runtimeRoot, false);
            item.transform.position = position;
            item.transform.localScale = scale;
            item.GetComponent<Renderer>().sharedMaterial = material;
            if (!collider)
            {
                Destroy(item.GetComponent<Collider>());
            }

            return item;
        }

        private static Material CloneMaterial(Material template, string name, Color color)
        {
            if (!template || !template.shader)
            {
                throw new InvalidOperationException("Demo 序列化材质引用缺失，请重新运行 writer。");
            }

            return new Material(template)
            {
                name = name,
                color = color
            };
        }

        private void SetSpawnPositions()
        {
            actors[1].SetPosition(activeConfiguration.LeaderSpawn);
            actors[2].SetPosition(activeConfiguration.FollowerSpawn);
            actors[3].SetPosition(activeConfiguration.EnemyOneSpawn);
            actors[4].SetPosition(activeConfiguration.EnemyTwoSpawn);
        }

        private void Update()
        {
            if (!GameplayReady)
            {
                return;
            }

            if (Mode == BattleDemoMode.Entering && !encounter.EntryObjectsReady())
            {
                encounter.RollbackEntry("展开动画中必需表现对象缺失");
                return;
            }

            feedback?.Tick(Time.unscaledDeltaTime);
            var keys = Keyboard.current;
            if (keys != null && keys.f1Key.wasPressedThisFrame)
            {
                DebugVisible = !DebugVisible;
            }

            if (keys != null && keys.f5Key.wasPressedThisFrame)
            {
                ResetConfirmation = true;
                InvalidateInputLatch();
                StopTrialAnimation();
                session.SetPaused(bindingId, true);
                if (Mode == BattleDemoMode.Exploration)
                {
                    exploration.Stop();
                }
            }

            if (!focused || ResetConfirmation)
            {
                panel.Refresh();
                return;
            }

            if (Mode == BattleDemoMode.Investigation)
            {
                if (keys
                    != null
                    && (keys.eKey.wasPressedThisFrame
                    || keys.enterKey.wasPressedThisFrame
                    || keys.escapeKey.wasPressedThisFrame))
                {
                    CloseModal();
                }
            }
            else if (Mode == BattleDemoMode.Exploration && (interaction?.IsInputUnlocked ?? false))
            {
                if (keys != null && keys.eKey.wasPressedThisFrame && CanInvestigate())
                {
                    encounter.Investigate();
                }
                else
                {
                    if (keys != null && keys.jKey.wasPressedThisFrame)
                    {
                        DebugBeginFieldAttack();
                    }

                    var input = keys == null ? Vector2.zero : new Vector2(
                        (keys.dKey.isPressed ? 1 : 0) - (keys.aKey.isPressed ? 1 : 0),
                        (keys.wKey.isPressed ? 1 : 0) - (keys.sKey.isPressed ? 1 : 0)
                    );
                    if (AutomaticExploration)
                    {
                        exploration.Tick(
                            input,
                            keys != null && (keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed),
                            Time.unscaledDeltaTime
                        );
                    }
                }
            }
            else if (Mode == BattleDemoMode.Battle)
            {
                UpdateBattle();
                if (CanAcceptBattleInput && (interaction?.IsInputUnlocked ?? false))
                {
                    ReadBattleInput(keys);
                }
            }

            panel.Refresh();
        }

        private void UpdateBattle()
        {
            if (encounter == null || !encounter.CheckBattlePhase())
            {
                return;
            }

            if (Snapshot.Phase == BattlePhase.CanAdvance)
            {
                if (AutomaticPump)
                {
                    session.Pump(session.SessionId);
                }

                return;
            }

            if (Snapshot.Phase != BattlePhase.AwaitDecision || !Snapshot.DecisionActorId.HasValue)
            {
                return;
            }

            if (Snapshot.GetActor(Snapshot.DecisionActorId.Value).Team == BattleTeam.Enemy)
            {
                if (!AutomaticEnemyTurns)
                {
                    return;
                }

                if (stoppedAiToken == Snapshot.DecisionToken)
                {
                    return;
                }

                var planned = session.PlanAi(session.SessionId, planningClock);
                if (planned.Accepted && planned.Intent != null)
                {
                    var reply = GameArchitecture.Interface.SendCommand(
                        new SubmitBattleActionCommand(session.SessionId, planned.Intent)
                    );
                    if (reply.Accepted)
                    {
                        return;
                    }

                    SetMessage("敌方行动拒绝：" + reply.Reason);
                }
                else
                {
                    SetMessage("敌方规划失败：" + planned.Reason);
                }

                stoppedAiToken = Snapshot.DecisionToken ?? -1;
                return;
            }

            EnsureTurnDraft();
            MaintainTargetAndPreview();
        }

        private void DrawPreview()
        {
            if (!boundary)
            {
                return;
            }

            var inBattle = Mode == BattleDemoMode.Entering || Mode == BattleDemoMode.Battle || Mode == BattleDemoMode.Result;
            boundary.gameObject.SetActive(inBattle);
            var show = CanAcceptBattleInput;
            interaction?.SetReachableAreaVisible(show && IsTurnDraftCurrent);
            pathLine.gameObject.SetActive(show && IsTurnDraftCurrent && TurnDraft.Path.Count > 1);
            if (IsTurnDraftCurrent)
            {
                BattleDemoDrawing.SetPath(pathLine, TurnDraft.Path);
            }

            destinationRing.gameObject.SetActive(show && IsTurnDraftCurrent);
            if (IsTurnDraftCurrent)
            {
                BattleDemoDrawing.SetCircle(destinationRing, World(TurnDraft.TurnOrigin, 0.07f), 0.15f);
            }

            movementRange.gameObject.SetActive(false); // 实际导航可达区由缓存网格填色，不能用完整圆冒充。
            actionRange.gameObject.SetActive(show && InteractionState != BattleDemoInteractionState.MagicList);
            fireballCircle.gameObject.SetActive(
                show && InteractionState == BattleDemoInteractionState.GroundAim && DraftGroundTarget.HasValue
            );
            if (show && IsTurnDraftCurrent)
            {
                var current = Snapshot.GetActor(TurnDraft.ActorId);
                var ability = SelectedAbility;
                BattleDemoDrawing.SetCircle(
                    actionRange,
                    World(TurnDraft.Position, 0.055f),
                    (float)ability.Targeting.RangeFor(current.Definition)
                );
                if (DraftGroundTarget.HasValue)
                {
                    BattleDemoDrawing.SetCircle(
                        fireballCircle,
                        World(DraftGroundTarget.Value, 0.065f),
                        (float)ability.Targeting.Radius
                    );
                }

                var color = Preview != null && Preview.IsValid ? new Color(0.4f, 1, 0.6f) : new Color(1, 0.4f, 0.2f);
                fireballCircle.startColor = fireballCircle.endColor = color;
            }

            foreach (var actor in actors.Values)
            {
                actor.Highlight(
                    show && Snapshot.DecisionActorId == actor.ActorId,
                    show && DraftTargetActorId == actor.ActorId
                );
                if (show && IsTurnDraftCurrent && actor.ActorId == TurnDraft.ActorId && TurnDraft.PositionOccupied)
                {
                    actor.FootRing.startColor = actor.FootRing.endColor = Color.red;
                }
            }

            foreach (var pair in lockedCastCircles)
            {
                var current = inBattle && Snapshot != null ? actors[pair.Key] : null;
                var visible = current != null && current.IsAlive && current.CastGroundTarget.HasValue;
                pair.Value.gameObject.SetActive(visible);
                if (visible)
                {
                    BattleDemoDrawing.SetCircle(
                        pair.Value,
                        World(current.CastGroundTarget.Value, 0.08f),
                        (float)Snapshot.Definition.GetAbility(current.CastAbilityId).Targeting.Radius
                    );
                }
            }
        }

        public bool DebugStartBattle(bool preemptive = false)
        {
            return encounter?.DebugStartBattle(preemptive) ?? false;
        }

        public bool DebugLoadFixture(BattleDemoFixture fixture)
        {
            return encounter?.DebugLoadFixture(fixture) ?? false;
        }

        public void DebugFailNextExpansion()
        {
            encounter?.FailNextExpansion();
        }

        public void DebugMissingNextEntryView()
        {
            encounter?.MissNextEntryView();
        }

        public void DebugSuppressNextPlaybackCompletion()
        {
            if (playback != null)
            {
                playback.SuppressNextCompletion = true;
            }
        }

        public bool DebugDeliverLateCallback()
        {
            return playback != null && playback.DeliverOldCallback();
        }

        public bool DebugDeliverLateCallback(long oldSessionId)
        {
            return playback != null && playback.DeliverOldCallback(oldSessionId);
        }

        public string DebugExportDiagnostics()
        {
            return session?.ExportDiagnostics() ?? "Demo not prepared";
        }

        public void DebugSetPaused(bool value)
        {
            InvalidateInputLatch();
            StopTrialAnimation();
            focused = !value;
            planningClock.SetPaused(value);
            session?.SetPaused(bindingId, value);
        }

        public bool DebugSetPlayerResources(int actorId, int hp, int ep)
        {
            return encounter?.DebugSetPlayerResources(actorId, hp, ep) ?? false;
        }

        public bool DebugClearEp()
        {
            return DebugSetPlayerResources(2, PartySnapshot?.GetActor(2).Hp ?? 0, 0);
        }

        public bool DebugMoveExploration(Vector2 input, bool running, float deltaTime)
        {
            if (!GameplayReady || Mode != BattleDemoMode.Exploration || Paused)
            {
                return false;
            }

            exploration.Tick(input, running, deltaTime);
            return true;
        }

        public bool DebugBeginFieldAttack()
        {
            if (!GameplayReady || Mode != BattleDemoMode.Exploration || Paused || session.IsPaused)
            {
                return false;
            }

            if (!exploration.TryStartAttack())
            {
                return false;
            }

            feedback?.ExplorationSwing(exploration.Leader);
            return true;
        }

        public bool DebugPlaceExplorationActor(int actorId, BattlePoint point)
        {
            if (!GameplayReady || Mode != BattleDemoMode.Exploration || !point.IsFinite || !actors.ContainsKey(actorId))
            {
                return false;
            }

            actors[actorId].SetPosition(point);
            exploration.ResetTrail();
            Physics.SyncTransforms();
            return true;
        }

        public void DebugResetDemo()
        {
            if (!GameplayReady)
            {
                return;
            }

            // 先捕获并校验；对象交接成功后才释放上一份配置，Retry 继续使用本场冻结值。
            var nextConfiguration = CaptureConfiguration();
            var previousConfiguration = activeConfiguration;
            ResetConfirmation = false;
            if (encounter.Reset(nextConfiguration))
            {
                if (previousConfiguration)
                {
                    Destroy(previousConfiguration);
                }
            }
            else
            {
                Destroy(nextConfiguration);
            }
        }

        public bool RetryBattle()
        {
            return encounter?.RetryBattle() ?? false;
        }

        public bool ContinueAfterVictory()
        {
            return encounter?.ContinueAfterVictory() ?? false;
        }

        public void CloseModal()
        {
            if (ResetConfirmation)
            {
                ResetConfirmation = false;
                InvalidateInputLatch();
                session.SetPaused(bindingId, !focused);
                return;
            }

            encounter?.CloseInvestigation();
        }

        private bool CanInvestigate()
        {
            return encounter?.CanInvestigate() ?? false;
        }

        public bool DebugInvestigate()
        {
            return encounter?.Investigate() ?? false;
        }

        private void RefreshInteractionView()
        {
            DrawPreview();
            panel?.Refresh();
        }

        private void ResetEnemyDecision()
        {
            stoppedAiToken = -1;
        }

        private void OnObservedEvent(BattleEvent item)
        {
            var text = "AT "
                + session.PendingBatch?.At
                + " #"
                + item.Sequence
                + " "
                + item.Kind
                + " A"
                + item.ActorId
                + (item.TargetActorId.HasValue
                ? " → "
                + item.TargetActorId
                : "")
                + (item.Amount
                != 0
                ? " "
                + item.Amount
                : "");
            eventLog.Enqueue(text);
            while (eventLog.Count > 6)
            {
                eventLog.Dequeue();
            }

            Debug.Log("[ATBattle] sid=" + session.SessionId + " " + text, this);
            DrawPreview();
            panel?.Refresh();
        }

        private void SetMessage(string text)
        {
            message = text ?? "";
        }

        private void Fault(string text)
        {
            if (encounter != null)
            {
                encounter.Fault(text);
            }
            else
            {
                preparationMode = BattleDemoMode.Fault;
                ReportEncounterFault(text);
            }
        }

        private void ReportEncounterFault(string text)
        {
            message = text ?? "未知运行错误";
            panel?.Refresh();
            Debug.LogError("[ATBattle] " + message, this);
        }

        private BattleDemoActor RecreateActor(int actorId)
        {
            var previous = GetActor(actorId);
            if (previous?.Root)
            {
                previous.Root.SetActive(false);
                Destroy(previous.Root);
            }

            var actor = new BattleDemoActor(
                actorId,
                activeConfiguration.ActorPrefabs[actorId - 1],
                runtimeRoot,
                viewCamera,
                markerMaterial
            );
            if (forestPresentation)
            {
                forestPresentation.BindCharacter(actor.View);
            }

            return actor;
        }

        private void FollowLeader(int actorId)
        {
            cameraRig.enabled = true;
            cameraRig.Configure(actors[actorId].Root.transform);
            if (forestPresentation)
            {
                forestPresentation.FollowFocus(viewCamera, actors[actorId].Root.transform);
            }
        }

        private void ResetFieldViews()
        {
            SetSpawnPositions();
            if (investigationView)
            {
                investigationView.position = new Vector3(
                    activeConfiguration.InvestigationPoint.x,
                    0.45f,
                    activeConfiguration.InvestigationPoint.y
                );
            }
        }

        private void LateUpdate()
        {
            if (GameplayReady && (Mode == BattleDemoMode.Entering || Mode == BattleDemoMode.Battle || Mode == BattleDemoMode.Result))
            {
                UpdateBattleCamera();
            }
        }

        private void UpdateBattleCamera()
        {
            if (!cameraRig || actors.Count == 0 || Paused || session.IsPaused)
            {
                return;
            }

            if (actors.Values.Any(actor => !actor.Root))
            {
                return;
            }

            cameraRig.enabled = false;
            var bounds = new Bounds(actors[1].Root.transform.position, Vector3.zero);
            foreach (var actor in actors.Values)
            {
                bounds.Encapsulate(actor.Root.transform.position);
            }

            var center = bounds.center + new Vector3(1.6f, 0.7f, -0.6f);
            battleFocus.position = center;
            // Preserve the current exploration observation direction and field of view.
            var tangent = Mathf.Tan(viewCamera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            var widthDistance = (bounds.extents.x + 3.2f) / (tangent * Mathf.Max(0.5f, viewCamera.aspect) * 0.72f);
            var depthDistance = (bounds.extents.z * Mathf.Sin(
                cameraRig.Pitch * Mathf.Deg2Rad
            ) + 3.2f) / (tangent * 0.65f);
            var distance = Mathf.Max(18, widthDistance, depthDistance);
            var desired = center - viewCamera.transform.forward * distance;
            viewCamera.transform.position = Vector3.SmoothDamp(
                viewCamera.transform.position,
                desired,
                ref battleCameraVelocity,
                cameraRig.FollowSmoothTimeSeconds,
                Mathf.Infinity,
                Mathf.Min(Time.unscaledDeltaTime, BattleDemoGeometry.MaximumTickSeconds)
            );
        }

        private void OnApplicationFocus(bool value)
        {
            focused = value;
            InvalidateInputLatch();
            StopTrialAnimation();
            planningClock.SetPaused(!value);
            session?.SetPaused(bindingId, !value || ResetConfirmation);
        }

        private void OnDestroy()
        {
            destroyed = true;
            GameplayReady = false;
            ClearDraft();
            if (interaction != null)
            {
                interaction.Changed -= RefreshInteractionView;
                interaction.Dispose();
            }

            if (encounter != null)
            {
                encounter.BattlePrepared -= ResetEnemyDecision;
                encounter.Dispose();
            }

            playback?.Cancel();
            feedback?.Dispose();
            if (panel && panel.IsBoundTo(this))
            {
                UIKit.ClosePanel<BattleDemoPanel>();
            }

            panelLoader?.Dispose();
            space?.Dispose();
            if (uiRoot)
            {
                uiRoot.SetResolution((int)previousUiResolution.x, (int)previousUiResolution.y, previousUiMatch);
                uiRoot.Canvas.renderMode = previousUiRenderMode;
                if (uiRoot.UICamera)
                {
                    uiRoot.UICamera.gameObject.SetActive(previousUiCameraActive);
                }
            }

            if (activeConfiguration)
            {
                Destroy(activeConfiguration);
            }

            if (markerMaterial)
            {
                Destroy(markerMaterial);
            }

            if (groundMaterial)
            {
                Destroy(groundMaterial);
            }

            if (wallMaterial)
            {
                Destroy(wallMaterial);
            }

            if (propMaterial)
            {
                Destroy(propMaterial);
            }
        }

        public string PartySummary
        {
            get
            {
                var text = new StringBuilder();
                foreach (var actor in actors.Values.Where(actor => actor.ActorId <= 2).OrderBy(actor => actor.ActorId))
                {
                    text.Append(
                        actor.ActorId == LeaderActorId ? "领队 " : "队员 "
                    ).Append(
                        actor.DisplayName
                    ).Append(
                        "   HP "
                    ).Append(
                        actor.Hp
                    ).Append(
                        '/'
                    ).Append(
                        actor.MaxHp
                    ).Append(
                        "   EP "
                    ).Append(
                        actor.Ep
                    ).Append(
                        '/'
                    ).Append(
                        actor.MaxEp
                    ).Append(
                        actor.IsAlive ? "" : " [倒下]"
                    ).Append(
                        "     "
                    );
                }

                return text.ToString();
            }
        }

        private static double PathLength(IReadOnlyList<BattlePoint> points)
        {
            var length = 0d;
            for (var index = 1; index < points.Count; index++)
            {
                length += points[index - 1].DistanceTo(points[index]);
            }

            return length;
        }

        private static BattlePoint Point(Vector2 value)
        {
            return new BattlePoint(value.x, value.y);
        }

        private static Vector2 Vec(BattlePoint value)
        {
            return new Vector2((float)value.X, (float)value.Z);
        }

        private static Vector3 World(BattlePoint value, float y)
        {
            return new Vector3((float)value.X, y, (float)value.Z);
        }

        private sealed class PlanningClock : IBattlePlanningClock
        {
            private readonly System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();
            public double ElapsedMilliseconds => timer.Elapsed.TotalMilliseconds;

            public void SetPaused(bool value)
            {
                if (value)
                {
                    timer.Stop();
                }
                else
                {
                    timer.Start();
                }
            }
        }
    }
}
