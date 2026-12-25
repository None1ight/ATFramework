using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Battle.Content;
using ATFramework.Actors;
using ATFramework.Presentation;
using ATFramework.Unity.Actors;
using ATFramework.Unity.Battle.Content;
using ATFramework.Unity.Battle.Space;
using ATFramework.Unity.Battle.UI;
using QFramework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>
    /// 标识样例场景从准备、探索、入场到结算的交互阶段，供控制器和面板选择输入入口。
    /// 阶段由入场协调器推进；此枚举不替代核心战斗阶段或会话播放门禁。
    /// </summary>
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

    /// <summary>
    /// 保留样例菜单和程序化入口使用的指令分类；具体技能规则仍由能力定义提供。
    /// Move 是兼容选择值，自由走位中的终结行为由交互器按普攻处理。
    /// </summary>
    public enum BattleDemoSelection
    {
        Move,
        Attack,
        Magic,
        Defend,
        Wait
    }

    /// <summary>
    /// 可玩样例的 Unity 场景入口，组装输入交互、遭遇流程、播放、镜头和 UI。
    /// 应用层会话持有战斗事实；本组件持有场景资源，遭遇流程持有探索和队伍交接。
    /// Start 等待应用就绪后准备一次；OnDestroy 按绑定所有权撤销协作并释放本组件创建的资源。
    /// </summary>
    public sealed partial class BattleDemoController : MonoBehaviour
    {
        /// <summary>
        /// 供外部观察者识别可交互准备完成的固定日志文本，资源与面板就绪后发布。
        /// </summary>
        public const string ReadyLog = "[ATFramework] Battle Demo gameplay ready.";
        // Inspector 或 Configure 提供的源配置；只在准备或完整重置时捕获，运行中不直接作为本场规则。
        [SerializeField]
        private BattleDemoConfiguration configuration;
        // 运行期通过 F6 或调试接口临时切换的遭遇 ID 覆盖值；不回写源配置资产，完整重置时按此选择模式。
        private string timelineEncounterOverride;

        /// <summary>当前生效的时间线模式标识（如 "AT" 或 "Round"）。</summary>
        public string ActiveTimelineMode
        {
            get
            {
                var activeRun = Run;
                if (activeRun != null && activeConfiguration != null)
                {
                    return activeRun.Catalog.GetEncounter(activeConfiguration.ContentEncounterId).Initial.Definition.Rules.TimelineMode;
                }

                return BattleSchedulePolicyRegistry.AtModeId;
            }
        }

        // 准备阶段创建的配置副本；遭遇协调器建立前提供冻结值，实际采用的副本由控制器销毁。
        private BattleDemoConfiguration preparedConfiguration;
        // 新 Run 显式捕获的根种子；Inspector 后续修改只影响完整重置，不影响当前遭遇与 Retry。
        [SerializeField]
        private long runSeed;

        /// <summary>生产导表路径的当前持久 Run；旧 C# 夹具路径为空。</summary>
        public RunState Run => encounter?.Run;

        /// <summary>
        /// 当前遭遇使用的配置副本；协调器创建前回退到准备副本，源配置修改不直接流入本场。
        /// </summary>
        private BattleDemoConfiguration activeConfiguration => encounter?.Configuration ?? preparedConfiguration;

        // 当前场景独占的回合输入与试走所有者；Prepare 建立，OnDestroy 解除通知并 Dispose。
        private BattleTurnInteraction interaction;
        // 当前场景的探索、Party 和战斗交接协调器；Prepare 建立，销毁时仅释放仍归本场景的绑定。
        private BattleEncounterFlow encounter;
        // 控制器与遭遇流程共享的自动运行开关；完整重置恢复默认，入场回滚恢复捕获值。
        private readonly BattleDemoAutomation automation = new BattleDemoAutomation();
        // 遭遇流程尚未建立时的准备或故障阶段；建立后 Mode 改为读取协调器。
        private BattleDemoMode preparationMode = BattleDemoMode.Preparing;
        // 战斗镜头 SmoothDamp 的世界空间速度，单位为米每秒；跨帧保留以维持平滑。
        private Vector3 battleCameraVelocity;
        // 场景观察、拾取和移动方向投影共用的相机；准备后 Configure 不允许更换。
        [SerializeField]
        private Camera viewCamera;
        // 场景角色表现索引；规则只从快照读取，入场恢复可按同一 ActorId 替换失效视图。
        private readonly Dictionary<int, BattleDemoActor> actors = new Dictionary<int, BattleDemoActor>();
        // 本场冻结内容与统一宿主；宿主拥有注册和角色克隆，目录资源句柄最后释放。
        private BattleFrozenContent actorContent;
        // 本场统一注册与克隆的所有者，退出时先于资源句柄释放。
        private ActorUnityHost actorHost;
        // 源目录与 Prefab 依赖的借用句柄，最后归还。
        private ActorPresentationResources actorResources;
        // 接收玩家当前决策输入时捕获；切换控制或清理决策后不能沿用旧租约。
        private ActorControlLease? playerControlLease;
        // 旧非导表夹具的显式控制路由，保留四槽样例行为，禁止用阵营推断自动控制。
        private readonly Dictionary<int, ActorControlMode> fixtureControlModes = new Dictionary<int, ActorControlMode>
        {
            { 1, ActorControlMode.Player },
            { 2, ActorControlMode.Follow },
            { 3, ActorControlMode.AI },
            { 4, ActorControlMode.AI }
        };

        /// <summary>借用本场统一 Actor 注册表；非导表夹具没有通用模板时为空。</summary>
        public ActorRegistry ActorRegistry => actorHost?.Registry;
        // 本控制器最近六条已观察战斗事件，供调试面板读取；事件本身不在这里结算。
        private readonly Queue<string> eventLog = new Queue<string>();
        // 本场景创建的导航与规则空间端口；会话借用，场景销毁时由控制器 Dispose。
        private UnityBattleSpace space;
        // 准备时创建的地图规则配置；用于校验调参与构造导航空间，生命周期覆盖整个样例场景。
        private UnityBattleSpaceConfiguration spatialConfiguration;

        /// <summary>
        /// 借用遭遇协调器当前的探索对象；完整重置可能替换，不应跨重置缓存。
        /// </summary>
        private BattleDemoExploration exploration => encounter?.Exploration;

        // 向会话提供的事件表现端口；播放批次完成由会话校验，控制器销毁时取消尚未完成的播放。
        private BattleDemoPlayback playback;
        // 角色反馈与音效的场景资源所有者；Update 推进非缩放时间，销毁时 Dispose。
        private BattleDemoFeedback feedback;
        // 当前面板 Prefab 的 UIKit 加载器注册；OnDestroy 关闭本场面板后释放。
        private BattleDemoPanelLoader panelLoader;
        // 绑定本控制器的 HUD 实例；准备成功后刷新，销毁时仅关闭仍绑定本组件的实例。
        private BattleDemoPanel panel;
        // 从应用架构借用的会话端口；本组件不销毁系统，写操作受遭遇绑定编号隔离。
        private IBattleSessionSystem session;
        // 探索跟随镜头组件；战斗期间暂停其跟随，由本控制器根据全体角色范围接管位置。
        private BattleDemoCameraRig cameraRig;
        // 本组件创建的运行时对象根节点；地图、角色和标记归入此层级，随场景对象释放。
        private Transform runtimeRoot;
        // 战斗中按角色包围盒更新的世界空间观察焦点；仅作表现定位。
        private Transform battleFocus;
        // 调查石碑的场景表现节点；完整重置时按当前冻结配置恢复位置。
        private Transform investigationView;
        // 从配置复制的标记材质，供角色脚圈和辅助线共享；由控制器销毁，避免修改源资产。
        private Material markerMaterial;
        // 本场景复制的地表表现材质；准备时创建，销毁时释放。
        private Material groundMaterial;
        // 本场景复制的规则墙表现材质；物理与导航规则由空间端口提供。
        private Material wallMaterial;
        // 本场景复制的调查物表现材质；准备时创建，销毁时释放。
        private Material propMaterial;
        // 可选的森林外观适配器；为角色和场景装饰提供表现，不持有战斗事实。
        private ForestScenePresentation forestPresentation;
        // 战斗区域边界线；入场、战斗与结算阶段显示，范围来自地图规则。
        private LineRenderer boundary;
        // 当前有效 Draft 从固定回合起点到试走位置的路径线；不表示已提交移动。
        private LineRenderer pathLine;
        // 当前回合固定起点标记；沿用既有字段名，实际绘制在 TurnOrigin。
        private LineRenderer destinationRing;
        // 以试走显示位置为中心的当前技能射程光圈；命中合法性仍由会话预演判断。
        private BattleDemoRangeIndicator actionRange;
        // 保留的移动圆形辅助线；实际可达区使用导航网格填色，因此此线保持隐藏。
        private LineRenderer movementRange;
        // 地面瞄准技能的作用光圈；圆心与半径来自当前选择和能力定义。
        private BattleDemoRangeIndicator fireballCircle;
        // 按施法者编号保存已锁定吟唱落点圈；只投影角色表现中记录的地面目标。
        private readonly Dictionary<int, BattleDemoRangeIndicator> lockedCastCircles = new Dictionary<int, BattleDemoRangeIndicator>();

        /// <summary>
        /// 本场景登记的会话端口绑定编号；每次重绑变化，用于暂停和销毁时隔离其他场景。
        /// </summary>
        private long bindingId => encounter?.BindingId ?? 0;

        // OnDestroy 开始时置位；阻止准备协程在组件销毁后继续组装场景。
        private bool destroyed;
        // 最近一次应用焦点状态；失焦会暂停本绑定会话和规划时钟。
        private bool focused = true;
        // 本组件完成资源和面板准备的本地标志；公开就绪状态还要求当前会话绑定未被替换。
        private bool gameplayReady;
        // 借用的全局 UIKit 根；本组件临时改分辨率与渲染模式，销毁时恢复捕获值。
        private UIRoot uiRoot;
        // 打开 Demo 面板前的 UI 参考分辨率，单位为像素；OnDestroy 恢复。
        private Vector2 previousUiResolution;
        // 打开面板前 UIKit 的宽高匹配比例；与原参考分辨率一起恢复。
        private float previousUiMatch;
        // 进入 Demo 前全局 Canvas 的渲染模式；退出时恢复，避免影响后续场景。
        private RenderMode previousUiRenderMode;
        // 进入 Demo 前 UI 相机的激活状态；退出时恢复，允许原场景使用相机模式。
        private bool previousUiCameraActive;
        // 敌方规划耗时端口；焦点和调试暂停共同控制，生命周期与本组件一致。
        private readonly PlanningClock planningClock = new PlanningClock();
        // 本次已规划失败或提交被拒的敌方决策令牌；阻止每帧重试，准备新战斗后清为 -1。
        private long stoppedAiToken = -1;
        // HUD 最近一次流程或拒绝提示；由场景与交互回调更新，不保存规则状态。
        private string message = "正在准备地图、角色与战斗会话…";

        /// <summary>
        /// 资源准备完成且本场景仍拥有当前会话绑定时为真；重绑给其他场景后立即失效。
        /// </summary>
        public bool GameplayReady
        {
            get => gameplayReady
                && session != null
                && encounter != null
                && session.BindingId == bindingId; private set => gameplayReady = value;
        }

        /// <summary>
        /// 面板与输入分派使用的场景阶段；遭遇流程建立前显示本地准备阶段。
        /// </summary>
        public BattleDemoMode Mode => encounter?.Mode ?? preparationMode;

        /// <summary>
        /// 当前菜单指令分类；交互器尚未建立时返回兼容的移动分类。
        /// </summary>
        public BattleDemoSelection Selection => interaction?.Selection ?? BattleDemoSelection.Move;

        /// <summary>
        /// 本次完整重置以来是否已读调查内容，由遭遇流程维护。
        /// </summary>
        public bool InvestigationRead => encounter?.InvestigationRead ?? false;

        /// <summary>
        /// 是否正在等待完整重置确认；为真时冻结输入和会话推进，关闭弹窗后按焦点状态恢复。
        /// </summary>
        public bool ResetConfirmation
        {
            get; private set;
        }

        /// <summary>
        /// 调试面板显隐状态，由 F1 输入切换；不改变战斗规则。
        /// </summary>
        public bool DebugVisible
        {
            get; private set;
        }

        /// <summary>
        /// 是否允许 Update 对敌方决策自动规划和提交；入场与调试局面会设置此开关。
        /// </summary>
        public bool AutomaticEnemyTurns
        {
            get => automation.EnemyTurns; set => automation.EnemyTurns = value;
        }

        /// <summary>
        /// 是否在核心可推进时自动 Pump 会话；关闭后保留当前事实供调试。
        /// </summary>
        public bool AutomaticPump
        {
            get => automation.Pump; set => automation.Pump = value;
        }

        /// <summary>
        /// 是否自动执行探索移动 Tick；手动调试入口仍可按条件单步推进。
        /// </summary>
        public bool AutomaticExploration
        {
            get => automation.Exploration; set => automation.Exploration = value;
        }

        /// <summary>
        /// 失焦或重置弹窗使场景暂停；调用会话时仍使用当前绑定编号。
        /// </summary>
        public bool Paused => !focused || ResetConfirmation;

        /// <summary>
        /// 最近一次用户提示，供 HUD 和调试入口读取。
        /// </summary>
        public string LastMessage => message;

        /// <summary>
        /// 遭遇协调器记录的最近入场失败原因，成功入场或完整重置后清除。
        /// </summary>
        public string LastEntryFailure => encounter?.LastEntryFailure ?? "";

        /// <summary>
        /// 提供给场景 UI 与调试工具的当前观察相机。
        /// </summary>
        public Camera ViewCamera => viewCamera;

        /// <summary>
        /// 应用持有的会话端口；调用方须遵守会话编号、绑定编号和阶段门禁。
        /// </summary>
        public IBattleSessionSystem Session => session;

        /// <summary>
        /// 会话当前发布的只读战斗快照；准备阶段可能为空。
        /// </summary>
        public BattleViewSnapshot Snapshot => session?.Snapshot;

        /// <summary>
        /// 由本控制器打开并绑定的样例 HUD，准备前为空。
        /// </summary>
        public BattleDemoPanel Panel => panel;

        /// <summary>
        /// 遭遇流程发布的队伍持久资源快照；战斗中的临时资源以战斗快照为准。
        /// </summary>
        public PartySnapshot PartySnapshot => encounter?.PartySnapshot;

        /// <summary>
        /// 交互器最近一次会话预演结果；确认指令时会同步重算。
        /// </summary>
        public BattlePreview Preview => interaction?.Preview;

        /// <summary>
        /// 当前试走显示终点，坐标对应战斗平面 X/Z；清理 Draft 后为空。
        /// </summary>
        public BattlePoint? DraftDestination => interaction?.Destination;

        /// <summary>
        /// 地面技能的当前瞄准圆心；不代表角色试走终点。
        /// </summary>
        public BattlePoint? DraftGroundTarget => interaction?.GroundTarget;

        /// <summary>
        /// 本回合选中的候选目标编号；选中本身不保证射程和视线合法。
        /// </summary>
        public int? DraftTargetActorId => interaction?.TargetActorId;

        /// <summary>
        /// 当前探索领队编号；准备完成前沿用样例的一号角色。
        /// </summary>
        public int LeaderActorId => exploration?.LeaderId ?? 1;

        /// <summary>
        /// 播放端保存的旧完成回调所属会话编号，用于检查迟到回调隔离。
        /// </summary>
        public long OldPlaybackCallbackSessionId => playback?.OldCallbackSessionId ?? 0;

        /// <summary>
        /// 当前场景、会话绑定与玩家决策阶段共同允许战斗输入时为真。
        /// </summary>
        public bool CanAcceptBattleInput => interaction?.CanAcceptBattleInput ?? false;

        /// <summary>
        /// 当前 Draft、交互阶段、占位和预演均允许提交时为真；实际提交仍会同步重验。
        /// </summary>
        public bool CanConfirm => interaction?.CanConfirm ?? false;

        /// <summary>
        /// 组合会话编号、绑定编号、角色逻辑脚底和近期事件，供调试面板定位事实与表现。
        /// </summary>
        public string EventLogText => "Session " + session?.SessionId + " / Binding " + bindingId + " / "
            + session?.Phase
            + "\n"
            + string.Join(
            "\n",
            actors.Values.OrderBy(actor => actor.ActorId).Select(
                actor => actor.ActorId + " 逻辑脚底 " + actor.Point.ToString("F2")
            )
        ) + "\n" + string.Join("\n", eventLog.ToArray());

        /// <summary>
        /// 按场景阶段及会话播放门禁生成 HUD 阶段标题。
        /// </summary>
        public string ModeLabel
        {
            get
            {
                if (Mode == BattleDemoMode.Preparing)
                {
                    return "准备中";
                }
                else if (Mode == BattleDemoMode.Exploration)
                {
                    return "探索";
                }
                else if (Mode == BattleDemoMode.Investigation)
                {
                    return "调查";
                }
                else if (Mode == BattleDemoMode.Entering)
                {
                    return "进入战斗";
                }
                else if (Mode == BattleDemoMode.Result)
                {
                    return "战斗结算";
                }
                else if (Mode == BattleDemoMode.Fault)
                {
                    return "运行异常";
                }
                else if (session?.Phase == BattleSessionPhase.Playing)
                {
                    return "行动表现";
                }
                else if (CanAcceptBattleInput)
                {
                    return "指令战斗 · 玩家决策";
                }
                else
                {
                    return "指令战斗 · 敌方 / AT 推进";
                }
            }
        }

        /// <summary>
        /// 准备前登记源配置和相机；准备后保持公共资源引用不变，内容来源随下一次完整重置切换。
        /// 探索或结算阶段立即重置，其余阶段保留到显式重置；本场 Retry 继续使用原冻结初态。
        /// </summary>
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
            if (camera != viewCamera || value.PanelPrefab != activeConfiguration.PanelPrefab
                || value.MarkerMaterial != activeConfiguration.MarkerMaterial
                || value.SurfaceMaterial != activeConfiguration.SurfaceMaterial
                || value.ActorPresentations != activeConfiguration.ActorPresentations
                || !value.UseLubanContent && !value.ActorPrefabs.SequenceEqual(activeConfiguration.ActorPrefabs))
            {
                throw new InvalidOperationException("GameplayReady 后只支持替换调参；资源或相机变化需要重新加载场景。");
            }

            var previousSource = configuration;
            configuration = value;
            try
            {
                if (Mode == BattleDemoMode.Exploration || Mode == BattleDemoMode.Result)
                {
                    DebugResetDemo();
                }
            }
            catch
            {
                configuration = previousSource;
                throw;
            }
        }

        /// <summary>
        /// 准备或完整重置前校验源配置，并复制 Unity 序列化调参与运行时定义。
        /// 返回的副本由控制器负责销毁，隔离调用方和 Inspector 后续修改；缺引用或非法配置直接抛错。
        /// </summary>
        private BattleDemoConfiguration CaptureConfiguration()
        {
            if (!configuration)
            {
                throw new BattlePreparationException("Configuration: 缺少配置引用");
            }

            configuration.ValidateResources(viewCamera);
            // Unity 复制序列化数组及嵌套调参，隔离 Inspector 或调用方随后对源资产的修改。
            var capturedConfiguration = Instantiate(configuration);
            capturedConfiguration.CopyRuntimeDefinitionsFrom(configuration);
            if (region)
            {
                region.ApplyTo(capturedConfiguration);
            }

            if (!string.IsNullOrWhiteSpace(timelineEncounterOverride))
            {
                capturedConfiguration.ContentEncounterId = timelineEncounterOverride;
            }

            try
            {
                capturedConfiguration.ValidateTuning(spatialConfiguration);
            }
            catch
            {
                Destroy(capturedConfiguration);
                throw;
            }

            return capturedConfiguration;
        }

        /// <summary>只在准备和完整重置时读取 Resources；当前 Run 和 Retry 均持有同一冻结目录。</summary>
        private RunState CaptureRun(BattleDemoConfiguration capturedConfiguration)
        {
            if (!capturedConfiguration.UseLubanContent)
            {
                actorContent = null;
                return null;
            }

            if (runSeed < 0)
            {
                throw new BattlePreparationException("RunSeed 必须为非负整数");
            }

            actorContent = BattleContentResources.Load();
            return BattleRunContentAdapter.CreateRun(actorContent,
                capturedConfiguration.ContentEncounterId, Guid.NewGuid().ToString("N"), (ulong)runSeed);
        }

        /// <summary>
        /// 暂存一次完整的导表角色装配；接纳前不发布到场景索引，失败时释放整组对象。
        /// 资源句柄晚于宿主释放，避免 Prefab 依赖先于克隆卸载。
        /// </summary>
        private sealed class DemoActorAssembly : IDisposable
        {
            /// <summary>导表组独占的注册与克隆所有者；旧夹具组为空，由暂存组直接拥有视图。</summary>
            public ActorUnityHost Host;
            /// <summary>本组借用的表现目录资源。</summary>
            public ActorPresentationResources Resources;
            /// <summary>尚未发布的 Demo 包装视图；不持有新的战斗可写状态。</summary>
            public readonly Dictionary<int, BattleDemoActor> Views = new Dictionary<int, BattleDemoActor>();

            /// <summary>完整撤销未接纳的装配；重复调用保持幂等。</summary>
            public void Dispose()
            {
                if (Host != null)
                {
                    Host.Dispose();
                }
                else
                {
                    ReleaseFixtureViews(Views.Values);
                }

                Resources?.Dispose();
                Views.Clear();
            }
        }

        /// <summary>
        /// 在发布前完整暂存导表或旧夹具的角色组；任何创建失败均回收本组而保留当前组。
        /// 导表来源校验显式 Profile 与遭遇身份，旧夹具按调参槽位使用原有 Prefab。
        /// </summary>
        private DemoActorAssembly BuildActorAssembly(
            BattleDemoConfiguration source, BattleFrozenContent content, BattleDefinition definition, PartyState party)
        {
            var assembly = new DemoActorAssembly();
            try
            {
                if (!source.UseLubanContent)
                {
                    foreach (var stats in definition.Actors)
                    {
                        var slot = Array.FindIndex(source.Actors, item => item.ActorId == stats.ActorId);
                        if (slot < 0 || slot >= source.ActorPrefabs.Length)
                        {
                            throw new BattlePreparationException("旧夹具缺少表现出生槽位：" + stats.ActorId);
                        }

                        var actor = new BattleDemoActor(stats.ActorId, source.ActorPrefabs[slot], runtimeRoot,
                            viewCamera, markerMaterial, stats.Team);
                        assembly.Views.Add(stats.ActorId, actor);
                        actor.Root.SetActive(false);
                        InitializeActorView(actor, stats, party);
                    }

                    return assembly;
                }

                assembly.Resources = new ActorPresentationResources(source.ActorPresentations);
                var registry = new ActorRegistry(content.Actors);
                assembly.Host = new ActorUnityHost(content.Actors, registry, assembly.Resources.Catalog, runtimeRoot);
                var identities = content.ActorIdentities[source.ContentEncounterId];
                foreach (var stats in definition.Actors)
                {
                    var profileId = source.ResolveActorProfile(stats.ActorId);
                    var template = content.Actors.Get(profileId);
                    if (!identities.TryGetValue(stats.ActorId, out var identity)
                        || template.BattleTemplateId != identity.TemplateId
                        || !template.HasCapability(ActorCapability.Combat))
                    {
                        throw new BattlePreparationException("Actor Profile 与遭遇战斗模板不匹配：" + profileId);
                    }

                    var member = stats.Team == BattleTeam.Player ? party.ReadSnapshot().GetActor(stats.ActorId) : null;
                    assembly.Host.Spawn(profileId, stats.ActorId, member?.PersistentActorId ?? "", "local", binding =>
                    {
                        // 桥接验证冻结目录和战斗能力；本场成长与资源仍采用 Run 已经冻结的定义和 Party。
                        var combat = content.CreateBattleActor(binding.Instance, stats.ActorId, stats.Team);
                        var actor = new BattleDemoActor(stats.ActorId, binding.Root, viewCamera, markerMaterial, combat.Team);
                        actor.ConfigureControl(assembly.Host);
                        InitializeActorView(actor, stats, party);
                        binding.Root.SetActive(false);
                        assembly.Views.Add(stats.ActorId, actor);
                    });
                }

                return assembly;
            }
            catch
            {
                assembly.Dispose();
                throw;
            }
        }

        /// <summary>从 Party 或冻结定义投影资源并绑定森林表现；不反写核心 HP/Buff。</summary>
        private void InitializeActorView(BattleDemoActor actor, ActorDefinition stats, PartyState party)
        {
            if (forestPresentation)
            {
                forestPresentation.BindCharacter(actor.View);
            }

            var member = stats.Team == BattleTeam.Player ? party.ReadSnapshot().GetActor(stats.ActorId) : null;
            actor.SetResources(stats, member?.Hp ?? stats.MaxHp, member?.Ep ?? stats.MaxEp);
        }

        /// <summary>接管已准备完成的视图组，再释放旧组；共享字典保持不变，播放与探索继续读取同一索引。</summary>
        private void AdoptActorAssembly(DemoActorAssembly assembly)
        {
            var previousHost = actorHost;
            var previousResources = actorResources;
            var previousViews = actors.Values.ToArray();
            actors.Clear();
            foreach (var pair in assembly.Views)
            {
                actors.Add(pair.Key, pair.Value);
            }

            actorHost = assembly.Host;
            actorResources = assembly.Resources;
            playerControlLease = null;
            previousHost?.Dispose();
            if (previousHost == null)
            {
                ReleaseFixtureViews(previousViews);
            }

            previousResources?.Dispose();
            foreach (var actor in actors.Values)
            {
                actor.Root.SetActive(true);
            }
        }

        /// <summary>旧夹具没有 Host，显式停用并释放控制器或未接纳组拥有的根节点；源 Prefab 不受影响。</summary>
        private static void ReleaseFixtureViews(IEnumerable<BattleDemoActor> views)
        {
            foreach (var actor in views)
            {
                if (!actor.Root)
                {
                    continue;
                }

                actor.Root.SetActive(false);
                if (UnityEngine.Application.isPlaying)
                {
                    Destroy(actor.Root);
                }
                else
                {
                    DestroyImmediate(actor.Root);
                }
            }
        }

        /// <summary>自动规划只读取明确控制路由；阵营仅用于战斗目标关系与旧 UI 的适配限制。</summary>
        private ActorControlMode ResolveActorControl(int actorId)
        {
            if (actorHost != null)
            {
                return actorHost.Registry.Get(actorId).ControlMode;
            }

            return fixtureControlModes.TryGetValue(actorId, out var mode) ? mode : ActorControlMode.None;
        }

        /// <summary>
        /// 在手动队员的决策开始时交接本地控制；AI 队员始终由 AI 路由消费，不因 Player 阵营打开输入。
        /// 获取的租约覆盖本次同步输入，控制切换命令会清理旧草稿并使旧租约失效。
        /// </summary>
        private bool CanAcceptControlledDecision()
        {
            if (Snapshot == null || Snapshot.Phase != BattlePhase.AwaitDecision || !Snapshot.DecisionActorId.HasValue)
            {
                return false;
            }

            var actorId = Snapshot.DecisionActorId.Value;
            if (Snapshot.GetActor(actorId).Team != BattleTeam.Player)
            {
                return false;
            }

            var mode = ResolveActorControl(actorId);
            if (mode != ActorControlMode.Player && mode != ActorControlMode.Follow)
            {
                return false;
            }

            if (actorHost == null)
            {
                return true;
            }

            var instance = actorHost.Registry.Get(actorId);
            if (mode == ActorControlMode.Follow)
            {
                actorHost.Registry.TransferPlayerControl(actorId, "local", ActorControlMode.Follow);
            }

            if (instance.ControllerId != "local")
            {
                return false;
            }

            if (!playerControlLease.HasValue || playerControlLease.Value.InstanceId != actorId
                || playerControlLease.Value.Revision != instance.ControlRevision)
            {
                playerControlLease = actorHost.Registry.AcquireControl(actorId);
            }

            return actorHost.TryAuthorize(playerControlLease.Value, ActorCapability.Combat);
        }

        /// <summary>内部手动输入使用接收决策时捕获的租约，拒绝失效控制来源后才调用战斗提交命令。</summary>
        private BattleSessionReply SubmitControlledPlayerAction(
            long expectedSessionId, BattleActionIntent intent, BattlePresentedMovement movement)
        {
            if (actorHost == null)
            {
                return GameArchitecture.Interface.SendCommand(
                    new SubmitBattleActionCommand(expectedSessionId, intent, movement));
            }

            if (!playerControlLease.HasValue)
            {
                return new BattleSessionReply(false, "MissingActorControlLease");
            }

            return SubmitActorAction(playerControlLease.Value, expectedSessionId, intent, movement);
        }

        /// <summary>
        /// 程序化手动输入必须携带原始租约；旧版本、其他 Registry、已释放角色和非当前角色均被拒绝。
        /// 此门禁不替代 BattleSession 对会话、决策令牌、HP 和 Buff 的权威校验。
        /// </summary>
        public BattleSessionReply SubmitActorAction(
            ActorControlLease lease, long expectedSessionId, BattleActionIntent intent,
            BattlePresentedMovement movement = null)
        {
            if (!GameplayReady || Paused || Mode != BattleDemoMode.Battle || intent == null
                || actorHost == null || lease.Mode != ActorControlMode.Player || lease.ControllerId != "local"
                || lease.InstanceId != intent.ActorId || !actorHost.TryAuthorize(lease, ActorCapability.Combat))
            {
                return new BattleSessionReply(false, "InvalidActorControlLease");
            }

            return GameArchitecture.Interface.SendCommand(
                new SubmitBattleActionCommand(expectedSessionId, intent, movement));
        }

        /// <summary>
        /// 在可交互的探索或决策边界切换玩家队员 Player/AI；不重建 Actor，也不调用战斗资源修改接口。
        /// 旧玩家来源原子释放为 AI，旧草稿与租约立即撤销；探索领队同步使用现有跟随流程。
        /// </summary>
        public bool TrySetActorControl(int actorId, ActorControlMode mode)
        {
            if (!GameplayReady || Paused || actorHost == null || !actors.TryGetValue(actorId, out var view)
                || !view.IsAlive || view.Team != BattleTeam.Player
                || mode != ActorControlMode.Player && mode != ActorControlMode.AI
                || Mode != BattleDemoMode.Exploration && Mode != BattleDemoMode.Battle
                || Mode == BattleDemoMode.Exploration && exploration.IsAttacking
                || Mode == BattleDemoMode.Battle && Snapshot.Phase != BattlePhase.AwaitDecision)
            {
                return false;
            }

            if (mode == ActorControlMode.Player)
            {
                actorHost.Registry.TransferPlayerControl(actorId, "local", ActorControlMode.AI);
                if (Mode == BattleDemoMode.Exploration)
                {
                    exploration.SetLeader(actorId);
                    FollowLeader(actorId);
                }
            }
            else
            {
                actorHost.Registry.SetControl(actorId, mode, "local");
            }

            playerControlLease = null;
            stoppedAiToken = -1;
            ClearDraft();
            InvalidateInputLatch();
            return true;
        }

        /// <summary>按稳定角色编号查询场景表现，未创建或编号不存在时返回空；调用方不取得资源所有权。</summary>
        public BattleDemoActor GetActor(int actorId)
        {
            return actors.TryGetValue(actorId, out var actor) ? actor : null;
        }

        /// <summary>
        /// 等待应用架构和会话注册，最多等待二十个实时秒，再组装样例场景。
        /// 准备后额外等待一帧让 Spine 与 UIKit 初始化，确认面板绑定和会话 Ready 才发布 GameplayReady。
        /// 超时或准备异常进入 Fault；组件销毁后不继续准备。
        /// </summary>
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

            // 等 Spine 初始化和 UIKit OnOpen 至少推进一帧，再发布可交互就绪信号。
            yield return null;
            if (!panel || !panel.IsBound || session.Phase != BattleSessionPhase.Ready)
            {
                Fault("地图或界面绑定未完成。");
                yield break;
            }

            GameplayReady = true;
            encounter.MarkReady();
            RestoreRegionProgress();
            SetMessage("WASD 移动 · Shift 跑步 · E 调查 · J 原野先制攻击");
            Debug.Log(ReadyLog, this);
            panel.Refresh();
        }

        /// <summary>
        /// 在会话已注册的前提下捕获配置，建立地图、角色、Party、交互与遭遇协作。
        /// 绑定会话后保存并调整 UIKit 根设置；创建的空间、材质、面板加载器由 OnDestroy 释放或恢复。
        /// </summary>
        private void Prepare()
        {
            if (region)
            {
                region.ValidateOrThrow();
            }

            journey = BattleDemoJourney.Consume(region);
            spatialConfiguration = region ? region.CreateSpace() : UnityBattleSpaceConfiguration.CreateDemo();
            preparedConfiguration = CaptureConfiguration();
            if (journey != null)
            {
                preparedConfiguration.LeaderSpawn = journey.ArrivalLeader;
                preparedConfiguration.FollowerSpawn = journey.ArrivalFollower;
                preparedConfiguration.ValidateTuning(spatialConfiguration);
            }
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
            var run = journey != null ? journey.Run : CaptureRun(activeConfiguration);
            var definition = run == null
                ? activeConfiguration.CaptureDefinition()
                : run.Catalog.GetEncounter(activeConfiguration.ContentEncounterId).Initial.Definition;
            var party = journey?.Party ?? run?.Party ?? new PartyState(definition);
            journey = journey ?? new BattleDemoJourney(run, party);
            if (activeConfiguration.UseLubanContent)
            {
                actorContent = actorContent ?? BattleContentResources.Load();
                if (run.Catalog.ContentId != actorContent.ContentHash)
                {
                    throw new BattlePreparationException("跨地图 Actor 内容与当前 Run 版本不同，请重新开始旅程。");
                }

            }

            AdoptActorAssembly(BuildActorAssembly(activeConfiguration, actorContent, definition, party));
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
                () => GameplayReady && Mode == BattleDemoMode.Battle && !Paused && CanAcceptControlledDecision(),
                runtimeRoot,
                markerMaterial,
                (id, intent) => GameArchitecture.Interface.SendQuery(new EvaluateBattleActionQuery(id, intent)),
                (
                    id,
                    intent,
                    movement
                ) => SubmitControlledPlayerAction(id, intent, movement),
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
                ReportEncounterFault,
                run,
                activeConfiguration.ContentEncounterId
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
            panel = UIKit.OpenPanel<BattleDemoPanel>(UILevel.Common, new BattleDemoPanelData
            {
                Controller = this
            });
            DrawPreview();
        }

        /// <summary>
        /// 根据地图规则创建地面、规则墙、调查物和战斗辅助线，全部归入运行时根节点。
        /// 森林适配器只替换可见外观；空间端口仍提供导航、视线和战斗区域规则。
        /// </summary>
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
                new[]
                {
                    new Vector3(battle.xMin, 0.03f, battle.yMin),
                    new Vector3(battle.xMax, 0.03f, battle.yMin),
                    new Vector3(battle.xMax, 0.03f, battle.yMax),
                    new Vector3(battle.xMin, 0.03f, battle.yMax)
                }
            );
            pathLine = Line("PreviewPath", new Color(0.3f, 0.85f, 1), 0.06f);
            destinationRing = Line("PreviewDestination", Color.white, 0.06f);
            actionRange = new BattleDemoRangeIndicator("CommandRange", runtimeRoot, markerMaterial,
                new Color(0.38f, 0.82f, 1f), false);
            movementRange = Line("MovementMaximum_ActualPathValidated", new Color(0.3f, 0.7f, 0.85f), 0.025f);
            fireballCircle = new BattleDemoRangeIndicator("FireballArea", runtimeRoot, markerMaterial,
                new Color(1f, 0.5f, 0.25f), true);
            for (var id = 1; id <= 4; id++)
            {
                lockedCastCircles.Add(id, new BattleDemoRangeIndicator("LockedCastGround_" + id,
                    runtimeRoot, markerMaterial, new Color(1f, 0.72f, 0.3f), true));
            }
        }

        /// <summary>
        /// 在运行时根下创建指定宽度（米）的标记线，共用本场景复制的材质。
        /// </summary>
        private LineRenderer Line(string name, Color color, float width)
        {
            var line = BattleDemoDrawing.CreateLine(name, runtimeRoot, markerMaterial, width);
            line.startColor = line.endColor = color;
            return line;
        }

        /// <summary>
        /// 创建并配置场景基础形体；position 是世界坐标，scale 是本地缩放，按请求保留或移除碰撞体。
        /// </summary>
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

        /// <summary>
        /// 校验模板含有效 Shader 后复制材质并设置名称与颜色；返回实例由控制器销毁。
        /// </summary>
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

        /// <summary>
        /// 按当前冻结配置恢复样例四名角色的探索出生点，仅写表现位置。
        /// </summary>
        private void SetSpawnPositions()
        {
            actors[1].SetPosition(activeConfiguration.LeaderSpawn);
            actors[2].SetPosition(activeConfiguration.FollowerSpawn);
            actors[3].SetPosition(activeConfiguration.EnemyOneSpawn);
            actors[4].SetPosition(activeConfiguration.EnemyTwoSpawn);
        }

        /// <summary>
        /// 仅在场景就绪且绑定有效时运行；暂停时跳过阶段输入和会话推进，仍处理反馈、调试快捷键与 HUD。
        /// 入场对象缺失立即回滚；战斗逻辑先推进会话门禁，再将可用的玩家输入交给交互器。
        /// </summary>
        private void Update()
        {
            if (!GameplayReady || travelling)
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

            if (keys != null && keys.f6Key.wasPressedThisFrame)
            {
                DebugToggleTimelineMode();
                return;
            }

            if (keys != null && keys.fKey.wasPressedThisFrame && TryTravelToExit())
            {
                return;
            }

            if (Mode == BattleDemoMode.Investigation)
            {
                if (keys != null
                    && (keys.eKey.wasPressedThisFrame || keys.enterKey.wasPressedThisFrame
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
                    Vector2 input;
                    if (keys == null)
                    {
                        input = Vector2.zero;
                    }
                    else
                    {
                        input = new Vector2(
                            (keys.dKey.isPressed ? 1 : 0) - (keys.aKey.isPressed ? 1 : 0),
                            (keys.wKey.isPressed ? 1 : 0) - (keys.sKey.isPressed ? 1 : 0)
                        );
                    }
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

        /// <summary>
        /// 先处理故障或终局，再在可推进阶段 Pump；等待决策时区分敌方自动规划和玩家 Draft。
        /// 敌方同一令牌规划或提交失败后停止逐帧重试，直到 BattlePrepared 复位。
        /// </summary>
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

            var decisionActorId = Snapshot.DecisionActorId.Value;
            var controlMode = ResolveActorControl(decisionActorId);
            if (controlMode == ActorControlMode.AI)
            {
                if (!AutomaticEnemyTurns)
                {
                    return;
                }

                if (stoppedAiToken == Snapshot.DecisionToken)
                {
                    return;
                }

                var lease = actorHost?.Registry.AcquireControl(decisionActorId);
                if (lease.HasValue && !actorHost.TryAuthorize(lease.Value, ActorCapability.Combat))
                {
                    return;
                }

                var plannedDecision = session.PlanAi(session.SessionId, planningClock);
                if (plannedDecision.Accepted && plannedDecision.Intent != null)
                {
                    if (lease.HasValue && !actorHost.TryAuthorize(lease.Value, ActorCapability.Combat))
                    {
                        return;
                    }

                    var reply = GameArchitecture.Interface.SendCommand(
                        new SubmitBattleActionCommand(session.SessionId, plannedDecision.Intent)
                    );
                    if (reply.Accepted)
                    {
                        return;
                    }

                    SetMessage("AI 行动拒绝：" + reply.Reason);
                }
                else
                {
                    SetMessage("AI 规划失败：" + plannedDecision.Reason);
                }

                stoppedAiToken = Snapshot.DecisionToken ?? -1;
                return;
            }

            if (!CanAcceptControlledDecision())
            {
                ClearDraft();
                return;
            }

            EnsureTurnDraft();
            MaintainTargetAndPreview();
        }

        /// <summary>
        /// 根据当前快照和有效 Draft 投影路径、起点、射程、占位与吟唱落点；只更新辅助表现。
        /// 移动区域使用实际导航填色，选中圈和预演圈均不能替代核心的路径与命中校验。
        /// </summary>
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
                actionRange.SetCircle(
                    World(TurnDraft.Position, 0.055f),
                    (float)ability.Targeting.RangeFor(current)
                );
                if (DraftGroundTarget.HasValue)
                {
                    fireballCircle.SetCircle(
                        World(DraftGroundTarget.Value, 0.065f),
                        (float)ability.Targeting.Radius
                    );
                }

                var color = Preview != null && Preview.IsValid
                    ? new Color(0.35f, 0.95f, 0.75f) : new Color(1f, 0.36f, 0.28f);
                fireballCircle.SetColor(color);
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
                    pair.Value.SetCircle(
                        World(current.CastGroundTarget.Value, 0.08f),
                        (float)Snapshot.Definition.GetAbility(current.CastAbilityId).Targeting.Radius
                    );
                }
            }
        }

        /// <summary>
        /// 将调试开战请求交给遭遇流程，使用正式入场链；拒绝或尚未准备时返回假。
        /// </summary>
        public bool DebugStartBattle(bool preemptive = false)
        {
            return encounter?.DebugStartBattle(preemptive) ?? false;
        }

        /// <summary>
        /// 请求遭遇流程载入可复现局面并走正式会话与入场门禁，返回是否接纳。
        /// </summary>
        public bool DebugLoadFixture(BattleDemoFixture fixture)
        {
            return encounter?.DebugLoadFixture(fixture) ?? false;
        }

        /// <summary>独立验证的冻结夹具沿用遭遇流程重绑与入场；生产 Run 不接纳自定义夹具。</summary>
        public bool DebugLoadFixture(BattleInitialSnapshot initial)
        {
            return encounter?.DebugLoadFixture(initial) ?? false;
        }

        /// <summary>胜利交接后恢复下一组样例敌人，保留当前 Run 的目录、遗物与持久资源。</summary>
        public bool DebugPrepareNextEncounter()
        {
            return encounter?.DebugPrepareNextEncounter() ?? false;
        }

        /// <summary>
        /// 为下一次部署请求登记一次失败注入，供入场恢复流程使用。
        /// </summary>
        public void DebugFailNextExpansion()
        {
            encounter?.FailNextExpansion();
        }

        /// <summary>
        /// 为下一次入场登记表现对象缺失注入，使同一恢复链重建角色视图。
        /// </summary>
        public void DebugMissingNextEntryView()
        {
            encounter?.MissNextEntryView();
        }

        /// <summary>
        /// 让播放端下一次结束时暂扣完成通知，用于触发会话的表现等待或超时门禁。
        /// </summary>
        public void DebugSuppressNextPlaybackCompletion()
        {
            if (playback != null)
            {
                playback.SuppressNextCompletion = true;
            }
        }

        /// <summary>
        /// 尝试投递播放端保存的旧完成回调，返回是否存在可投递回调；会话负责拒绝过期编号。
        /// </summary>
        public bool DebugDeliverLateCallback()
        {
            return playback != null && playback.DeliverOldCallback();
        }

        /// <summary>
        /// 按指定旧会话编号尝试投递其完成回调；存在并已投递不代表会话接纳。
        /// </summary>
        public bool DebugDeliverLateCallback(long oldSessionId)
        {
            return playback != null && playback.DeliverOldCallback(oldSessionId);
        }

        /// <summary>
        /// 导出会话诊断文本；系统尚未准备时返回明确占位提示。
        /// </summary>
        public string DebugExportDiagnostics()
        {
            return session?.ExportDiagnostics() ?? "Demo not prepared";
        }

        /// <summary>
        /// 同步切换场景焦点门禁、规划时钟和本绑定会话暂停状态，并撤销按键连带确认。
        /// </summary>
        public void DebugSetPaused(bool value)
        {
            InvalidateInputLatch();
            StopTrialAnimation();
            focused = !value;
            planningClock.SetPaused(value);
            session?.SetPaused(bindingId, value);
        }

        /// <summary>
        /// 在探索阶段经 Party 正式入口修改队员 HP/EP，返回是否接纳并投影资源。
        /// </summary>
        public bool DebugSetPlayerResources(int actorId, int hp, int ep)
        {
            return encounter?.DebugSetPlayerResources(actorId, hp, ep) ?? false;
        }

        /// <summary>
        /// 保留二号队员当前持久 HP，将其 EP 设为零；仍经过探索阶段和资源区间校验。
        /// </summary>
        public bool DebugClearEp()
        {
            return DebugSetPlayerResources(2, PartySnapshot?.GetActor(2).Hp ?? 0, 0);
        }

        /// <summary>
        /// 在就绪、探索且未暂停时按输入与秒制步长推进一次探索 Tick，返回是否执行。
        /// </summary>
        public bool DebugMoveExploration(Vector2 input, bool running, float deltaTime)
        {
            if (!GameplayReady || Mode != BattleDemoMode.Exploration || Paused)
            {
                return false;
            }

            exploration.Tick(input, running, deltaTime);
            return true;
        }

        /// <summary>
        /// 在场景和会话均未暂停的探索阶段尝试原野攻击；接纳后才播放挥击反馈。
        /// </summary>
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

        /// <summary>
        /// 仅在探索阶段把已存在角色放到有限 X/Z 坐标，并重建跟随轨迹及同步物理变换。
        /// </summary>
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

        /// <summary>
        /// 在 AT 跑条制（demo.2v2）与大回合制（demo.2v2.round）之间一键切换演示模式。
        /// 仅覆盖运行期遭遇 ID 并走正式事务重置，不修改硬盘上的配置资产。
        /// </summary>
        public bool DebugToggleTimelineMode()
        {
            var nextMode = string.Equals(ActiveTimelineMode, BattleSchedulePolicyRegistry.RoundModeId, StringComparison.Ordinal)
                ? BattleSchedulePolicyRegistry.AtModeId
                : BattleSchedulePolicyRegistry.RoundModeId;
            return DebugSwitchTimelineMode(nextMode);
        }

        /// <summary>
        /// 按内置时间线模式标识（"AT" 或 "Round"）切换当前 Demo 的配置遭遇并立即重置生效。
        /// </summary>
        public bool DebugSwitchTimelineMode(string timelineMode)
        {
            if (!GameplayReady || !configuration || !configuration.UseLubanContent)
            {
                return false;
            }

            if (!BattleSchedulePolicyRegistry.IsBuiltInMode(timelineMode))
            {
                return false;
            }

            var targetEncounterId = string.Equals(timelineMode, BattleSchedulePolicyRegistry.RoundModeId, StringComparison.Ordinal)
                ? configuration.RoundContentEncounterId
                : configuration.ContentEncounterId;
            if (string.IsNullOrWhiteSpace(targetEncounterId))
            {
                return false;
            }

            var previousOverride = timelineEncounterOverride;
            timelineEncounterOverride = targetEncounterId;
            try
            {
                DebugResetDemo();
            }
            catch
            {
                timelineEncounterOverride = previousOverride;
                throw;
            }

            if (activeConfiguration == null
                || !string.Equals(activeConfiguration.ContentEncounterId, targetEncounterId, StringComparison.Ordinal))
            {
                timelineEncounterOverride = previousOverride;
                return false;
            }

            var modeLabel = string.Equals(ActiveTimelineMode, BattleSchedulePolicyRegistry.RoundModeId, StringComparison.Ordinal)
                ? "Round 大回合制"
                : "AT 跑条制";
            SetMessage("已切换时间线模式：" + modeLabel + "（" + targetEncounterId + "，按 F6 随时切换）");
            return true;
        }

        /// <summary>
        /// 完整重置前捕获配置并暂存整组新视图，允许导表与旧夹具来源互换。
        /// 遭遇交接成功后才替换角色并撤销旧注册；准备或交接失败只释放未接纳组。
        /// </summary>
        public void DebugResetDemo()
        {
            if (!GameplayReady)
            {
                return;
            }

            // 先捕获并校验；对象交接成功后才释放上一份配置，Retry 继续使用本场冻结值。
            var nextConfiguration = CaptureConfiguration();
            var previousContent = actorContent;
            DemoActorAssembly nextAssembly = null;
            RunState nextRun;
            try
            {
                nextRun = CaptureRun(nextConfiguration);
                var definition = nextRun == null
                    ? nextConfiguration.CaptureDefinition()
                    : nextRun.Catalog.GetEncounter(nextConfiguration.ContentEncounterId).Initial.Definition;
                var nextParty = nextRun?.Party ?? new PartyState(definition);
                nextAssembly = BuildActorAssembly(nextConfiguration, actorContent, definition, nextParty);
            }
            catch
            {
                nextAssembly?.Dispose();
                actorContent = previousContent;
                Destroy(nextConfiguration);
                throw;
            }

            var previousConfiguration = activeConfiguration;
            ResetConfirmation = false;
            if (encounter.Reset(nextConfiguration, nextRun, nextConfiguration.ContentEncounterId))
            {
                AdoptActorAssembly(nextAssembly);
                SetSpawnPositions();
                Physics.SyncTransforms();
                exploration.SetLeader(1);
                FollowLeader(1);

                journey = new BattleDemoJourney(nextRun, encounter.Party);
                BattleDemoJourney.ClearPending();
                if (previousConfiguration)
                {
                    Destroy(previousConfiguration);
                }
            }
            else
            {
                nextAssembly?.Dispose();
                actorContent = previousContent;
                Destroy(nextConfiguration);
            }
        }

        /// <summary>
        /// 请求以失败战斗保存的初态重试，返回遭遇流程是否接纳；不重新捕获源配置。
        /// </summary>
        public bool RetryBattle()
        {
            return encounter?.RetryBattle() ?? false;
        }

        /// <summary>
        /// 请求将本场胜利资源写回 Party 并恢复探索，返回交接是否完成。
        /// </summary>
        public bool ContinueAfterVictory()
        {
            return encounter?.ContinueAfterVictory() ?? false;
        }

        /// <summary>
        /// 关闭重置确认并按焦点恢复会话；没有重置弹窗时关闭调查，保留其短输入锁。
        /// </summary>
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

        /// <summary>
        /// 询问当前领队是否满足调查距离与视线条件，供提示文案和调查入口共用。
        /// </summary>
        private bool CanInvestigate()
        {
            return encounter?.CanInvestigate() ?? false;
        }

        /// <summary>
        /// 通过遭遇流程请求打开调查；就绪、探索与可交互条件不足时返回假。
        /// </summary>
        public bool DebugInvestigate()
        {
            return encounter?.Investigate() ?? false;
        }

        /// <summary>
        /// 交互状态改变后重绘空间提示并刷新 HUD，不推进会话。
        /// </summary>
        private void RefreshInteractionView()
        {
            if (destroyed)
            {
                return;
            }

            DrawPreview();
            if (panel)
            {
                panel.Refresh();
            }
        }

        /// <summary>
        /// 新战斗准备通知到达时撤销旧敌方失败令牌，使新决策允许再次规划。
        /// </summary>
        private void ResetEnemyDecision()
        {
            stoppedAiToken = -1;
            playerControlLease = null;
        }

        /// <summary>
        /// 接收播放端已经观察到的事实，记录当前批次 AT 与事件序号，并投影调试输出和 HUD。
        /// 批次完成、伤害和胜负由会话及核心决定，此观察回调不提交新的战斗事实。
        /// </summary>
        private void OnObservedEvent(BattleEvent item)
        {
            var eventText = "AT " + session.PendingBatch?.At + " #" + item.Sequence + " " + item.Kind + " A"
                + item.ActorId
                + (item.TargetActorId.HasValue ? " → " + item.TargetActorId : "")
                + (item.Amount != 0 ? " " + item.Amount : "");
            eventLog.Enqueue(eventText);
            while (eventLog.Count > 6)
            {
                eventLog.Dequeue();
            }

            Debug.Log("[ATBattle] sid=" + session.SessionId + " " + eventText, this);
            DrawPreview();
            panel?.Refresh();
        }

        /// <summary>
        /// 更新最近用户提示，空文本归一为空串；具体刷新时机由调用流程控制。
        /// </summary>
        private void SetMessage(string text)
        {
            message = text ?? "";
        }

        /// <summary>
        /// 将故障交给已建立的遭遇流程；准备尚未完成时记录本地 Fault 并报告。
        /// </summary>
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

        /// <summary>
        /// 显示故障原因并写 Unity Error 日志，供场景准备和运行阶段共用。
        /// </summary>
        private void ReportEncounterFault(string text)
        {
            message = text ?? "未知运行错误";
            panel?.Refresh();
            Debug.LogError("[ATBattle] " + message, this);
        }

        /// <summary>
        /// 按实例持有的表现身份重建视图；成功后才释放旧对象，核心身份和控制租约保持不变。
        /// </summary>
        private BattleDemoActor RecreateActor(int actorId)
        {
            var previous = GetActor(actorId);
            if (previous == null)
            {
                throw new BattlePreparationException("缺少待恢复角色：" + actorId);
            }

            BattleDemoActor actor = null;
            if (actorHost != null)
            {
                actorHost.RecreateView(actorId, binding =>
                {
                    actor = new BattleDemoActor(actorId, binding.Root, viewCamera, markerMaterial, previous.Team);
                    actor.ConfigureControl(actorHost);
                    if (forestPresentation)
                    {
                        forestPresentation.BindCharacter(actor.View);
                    }
                });
                return actor;
            }

            var slot = Array.FindIndex(activeConfiguration.Actors, item => item.ActorId == actorId);
            if (slot < 0 || slot >= activeConfiguration.ActorPrefabs.Length)
            {
                throw new BattlePreparationException("旧夹具缺少表现出生槽位：" + actorId);
            }

            actor = new BattleDemoActor(actorId, activeConfiguration.ActorPrefabs[slot], runtimeRoot,
                viewCamera, markerMaterial, previous.Team);
            if (forestPresentation)
            {
                forestPresentation.BindCharacter(actor.View);
            }

            if (previous.Root)
            {
                previous.Root.SetActive(false);
                Destroy(previous.Root);
            }

            return actor;
        }

        /// <summary>
        /// 恢复探索相机跟随并将可选森林焦点绑定到指定领队，不改变队伍状态。
        /// </summary>
        private void FollowLeader(int actorId)
        {
            cameraRig.enabled = true;
            cameraRig.Configure(actors[actorId].Root.transform);
            if (forestPresentation)
            {
                forestPresentation.FollowFocus(viewCamera, actors[actorId].Root.transform);
            }
        }

        /// <summary>
        /// 完整重置时恢复四名角色出生点和调查物位置，读取本次接纳的配置副本。
        /// </summary>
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

        /// <summary>
        /// 入场、战斗和结算阶段在角色位置更新后调整战斗镜头。
        /// </summary>
        private void LateUpdate()
        {
            if (GameplayReady && (Mode == BattleDemoMode.Entering || Mode == BattleDemoMode.Battle || Mode == BattleDemoMode.Result))
            {
                UpdateBattleCamera();
            }
        }

        /// <summary>
        /// 在角色对象齐全且场景与会话均未暂停时，按全体角色包围盒平滑移动镜头。
        /// 保留探索时的观察方向和视角，关闭探索跟随组件；只修改镜头与表现焦点。
        /// </summary>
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
            // 沿用探索观察方向与视角，只调整距离容纳全体角色，避免入场时突然翻转镜头。
            var tangent = Mathf.Tan(viewCamera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            var widthDistance = (bounds.extents.x + 3.2f) / (tangent * Mathf.Max(0.5f, viewCamera.aspect) * 0.72f);
            var depthDistance = (bounds.extents.z * Mathf.Sin(cameraRig.Pitch * Mathf.Deg2Rad) + 3.2f) / (tangent * 0.65f);
            var distance = Mathf.Max(18, widthDistance, depthDistance);
            var desiredCameraPosition = center - viewCamera.transform.forward * distance;
            viewCamera.transform.position = Vector3.SmoothDamp(
                viewCamera.transform.position,
                desiredCameraPosition,
                ref battleCameraVelocity,
                cameraRig.FollowSmoothTimeSeconds,
                Mathf.Infinity,
                Mathf.Min(Time.unscaledDeltaTime, BattleDemoGeometry.MaximumTickSeconds)
            );
        }

        /// <summary>
        /// 焦点变化时撤销当前输入锁存并停止试走动画，同时暂停或恢复规划计时与本绑定会话。
        /// </summary>
        private void OnApplicationFocus(bool value)
        {
            focused = value;
            InvalidateInputLatch();
            StopTrialAnimation();
            planningClock.SetPaused(!value);
            session?.SetPaused(bindingId, !value || ResetConfirmation);
        }

        /// <summary>
        /// 先标记销毁并解除交互通知，再撤销 Draft，避免同步清理通知访问已销毁的 UI 子对象。
        /// 随后解除遭遇通知，停止仍归本场景的会话协作。
        /// 随后取消播放、释放面板加载器与空间，恢复 UIKit 设置并销毁创建的配置副本和材质。
        /// </summary>
        private void OnDestroy()
        {
            destroyed = true;
            GameplayReady = false;
            if (interaction != null)
            {
                interaction.Changed -= RefreshInteractionView;
                ClearDraft();
                interaction.Dispose();
            }

            if (encounter != null)
            {
                encounter.BattlePrepared -= ResetEnemyDecision;
                encounter.Dispose();
            }

            playback?.Cancel();
            actorHost?.Dispose();
            actorResources?.Dispose();
            feedback?.Dispose();
            actionRange?.Dispose();
            fireballCircle?.Dispose();
            foreach (var indicator in lockedCastCircles.Values)
            {
                indicator.Dispose();
            }

            lockedCastCircles.Clear();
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

        /// <summary>
        /// 从角色表现资源生成队伍 HUD 摘要；探索时由 Party 投影，战斗时由会话事件投影。
        /// </summary>
        public string PartySummary
        {
            get
            {
                var text = new StringBuilder();
                foreach (var actor in actors.Values.Where(actor => actor.Team == BattleTeam.Player).OrderBy(actor => actor.ActorId))
                {
                    text.Append(actor.ActorId == LeaderActorId ? "领队 " : "队员 ").Append(actor.DisplayName).Append(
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

        /// <summary>
        /// 累计相邻战斗平面点之间的欧氏距离，返回路径总米数；零或一个点时为零。
        /// </summary>
        private static double PathLength(IReadOnlyList<BattlePoint> points)
        {
            var length = 0d;
            for (var index = 1; index < points.Count; index++)
            {
                length += points[index - 1].DistanceTo(points[index]);
            }

            return length;
        }

        /// <summary>
        /// 把 Unity 二维 X/Y 平面表示转换为核心 X/Z 坐标，数值单位保持米。
        /// </summary>
        private static BattlePoint Point(Vector2 value)
        {
            return new BattlePoint(value.x, value.y);
        }

        /// <summary>
        /// 把核心 X/Z 米制坐标转换为 Unity 二维平面值，供探索和插值表现使用。
        /// </summary>
        private static Vector2 Vec(BattlePoint value)
        {
            return new Vector2((float)value.X, (float)value.Z);
        }

        /// <summary>
        /// 把核心 X/Z 点放到指定世界高度 y（米），供场景辅助线绘制。
        /// </summary>
        private static Vector3 World(BattlePoint value, float y)
        {
            return new Vector3((float)value.X, y, (float)value.Z);
        }

        /// <summary>
        /// 为敌方规划提供以毫秒计的耗时读数，随控制器存活，不参与战斗 AT 计算。
        /// 失焦或调试暂停时停止秒表，恢复后继续累计，避免把暂停时间算入规划耗时。
        /// </summary>
        private sealed class PlanningClock : IBattlePlanningClock
        {
            // 从规划时钟创建时启动的单调秒表；暂停时停止累计，读数转换为毫秒。
            private readonly System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();

            /// <summary>
            /// 提供给规划器的累计活动毫秒数；不包含秒表停止期间的时间。
            /// </summary>
            public double ElapsedMilliseconds => timer.Elapsed.TotalMilliseconds;

            /// <summary>
            /// 暂停时停止累计规划毫秒，恢复时从原读数继续；不重置秒表。
            /// </summary>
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
