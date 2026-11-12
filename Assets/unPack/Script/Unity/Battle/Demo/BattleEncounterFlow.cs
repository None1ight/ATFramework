using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Presentation;
using ATFramework.Unity.Battle.Content;
using ATFramework.Unity.Battle.Space;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>
    /// 保存样例自动运行开关，供控制器和遭遇流程共享读取与修改。
    /// 随场景存活；入场恢复快照捕获开关值，回滚时恢复，开关本身不参与核心规则。
    /// </summary>
    public sealed class BattleDemoAutomation
    {
        // 控制器是否自动规划敌方决策；正式入场置真，固定调试局面可关闭。
        public bool EnemyTurns = true;
        // 控制器是否在核心可推进阶段自动 Pump；回滚恢复入场前值。
        public bool Pump = true;
        // 控制器是否自动 Tick 探索移动；关闭时可由显式调试入口单步推进。
        public bool Exploration = true;
    }

    /// <summary>
    /// 由场景提供的表现能力集合，将协程调度、角色重建、镜头与刷新限制为明确端口。
    /// 遭遇流程借用这些委托；宿主仍拥有 Unity 对象和协程调度，流程退出时通过 StopRoutine 停止自身入场。
    /// </summary>
    public sealed class BattleEncounterPresentation
    {
        // 宿主启动入场枚举器并返回 Unity 协程句柄；启动过程可能同步执行首段并触发重入。
        public readonly Func<IEnumerator, Coroutine> StartRoutine;
        // 宿主停止已登记的 Unity 协程；流程会先撤销代际，防止停止期间旧执行继续写表现。
        public readonly Action<Coroutine> StopRoutine;
        // 按稳定 ActorId 创建替代角色表现；返回对象由流程重新登记到共享角色索引。
        public readonly Func<int, BattleDemoActor> RecreateActor;
        // 恢复探索相机跟随指定领队；不修改 Party 或战斗事实。
        public readonly Action<int> FollowLeader;
        // 入场插值更新角色位置后，要求宿主刷新战斗镜头。
        public readonly Action UpdateBattleCamera;
        // 完整重置时按新配置恢复场景出生点和调查物表现。
        public readonly Action ResetField;
        // 流程阶段或提示改变后请求宿主刷新辅助线和 HUD。
        public readonly Action Refresh;

        /// <summary>
        /// 由控制器一次性注入协程和场景表现操作，所有委托均须存在。
        /// 此对象只保存能力引用，不创建场景资源，也不接管宿主生命周期。
        /// </summary>
        public BattleEncounterPresentation(
            Func<IEnumerator, Coroutine> startRoutine,
            Action<Coroutine> stopRoutine,
            Func<int, BattleDemoActor> recreateActor,
            Action<int> followLeader,
            Action updateBattleCamera,
            Action resetField,
            Action refresh
        )
        {
            StartRoutine = startRoutine ?? throw new ArgumentNullException(nameof(startRoutine));
            StopRoutine = stopRoutine ?? throw new ArgumentNullException(nameof(stopRoutine));
            RecreateActor = recreateActor ?? throw new ArgumentNullException(nameof(recreateActor));
            FollowLeader = followLeader ?? throw new ArgumentNullException(nameof(followLeader));
            UpdateBattleCamera = updateBattleCamera ?? throw new ArgumentNullException(nameof(updateBattleCamera));
            ResetField = resetField ?? throw new ArgumentNullException(nameof(resetField));
            Refresh = refresh ?? throw new ArgumentNullException(nameof(refresh));
        }
    }

    /// <summary>
    /// 协调探索与战斗的交接，持有 Party 持久资源、当前配置副本引用和入场前恢复快照。
    /// 控制器创建后显式绑定会话；事实仍由会话写入，场景资源由传入表现端口操作。
    /// 每次入场以代际、会话编号和绑定编号隔离迟到执行；Dispose 仅解绑仍归本对象的会话端口。
    /// </summary>
    public sealed class BattleEncounterFlow : IDisposable
    {
        // 应用拥有的战斗会话端口；Begin、Retry、End 与播放门禁均经此端口处理。
        private readonly IBattleSessionSystem session;
        // 场景借用的导航与规则空间；本流程不销毁，由控制器管理其生命周期。
        private readonly IBattleSpace space;
        // 与场景和交互器共享的表现索引；恢复时按同一编号替换缺失角色，不作为持久资源来源。
        private readonly IDictionary<int, BattleDemoActor> actors;
        // 探索移动与观察使用的场景相机；只借用，不由本流程销毁。
        private readonly Camera viewCamera;
        // 场景固定地图规则配置，用于探索碰撞和入场部署；与 space 使用同一来源。
        private readonly UnityBattleSpaceConfiguration spatialConfiguration;
        // 会话借用的播放端；回滚或重置先使旧会话失效，再取消可能触发完成回调的播放。
        private readonly BattleDemoPlayback playback;
        // 可选的瞬时音效与特效表现；失败恢复时清空，实际资源释放由场景负责。
        private readonly BattleDemoFeedback feedback;
        // 场景的 Draft 和输入门禁所有者；重绑后显式接纳新 BindingId，阶段切换时清理或短锁输入。
        private readonly BattleTurnInteraction interaction;
        // 与控制器共用的可变自动运行开关；入场前捕获，回滚时恢复。
        private readonly BattleDemoAutomation automation;
        // 场景提供的有限表现与协程端口；流程借用，避免持有控制器任意状态写权限。
        private readonly BattleEncounterPresentation presentation;
        // 宿主的资源就绪查询；还须结合本流程仍拥有当前绑定才能放行操作。
        private readonly Func<bool> ready;
        // 宿主焦点与弹窗的暂停查询；入场插值暂停时不累计耗时。
        private readonly Func<bool> paused;
        // 向宿主发布用户提示的可选委托；Dispose 后不再调用。
        private readonly Action<string> report;
        // 向宿主显示并记录故障的可选委托；调用前由本流程设置 Fault 阶段。
        private readonly Action<string> fault;
        // 本场采用的配置副本引用；完整重置时替换，Retry 保留，副本的销毁责任在控制器。
        private BattleDemoConfiguration activeConfiguration;
        // 当前探索状态机；构造和完整重置时重建，战斗期间停止移动并保留恢复所需状态。
        private BattleDemoExploration exploration;
        // 本样例队伍持久 HP/EP 的唯一写入者；构造或完整重置时建立，仅胜利显式交接写回战斗终态。
        private PartyState party;
        // 导表路径的持久协调器；旧 C# 夹具路径为空，完整重置时显式替换。
        private RunState run;
        // 当前 Run 使用的目录遭遇 ID；随配置捕获，Retry 不读取 Inspector。
        private string runEncounterId;
        // 本流程持有的精确尝试；回滚、重置和释放只能 Abandon 这一份凭证。
        private RunEncounter runEncounter;
        // 当前遭遇捕获并成功绑定的 Party 修订；Retry 复用，阻止其他资源变更后的旧胜利交接。
        private long encounterPartyRevision;
        // 入场执行代际；每次 StopEntry 先递增，使旧枚举器即使仍被调度也不能继续改写场景。
        private long generation;
        // 宿主登记的当前入场协程句柄；StopEntry 清空并交给宿主停调度，正常结束时清空。
        private Coroutine entryRoutine;
        // 本代入场枚举器引用；启动前保存以覆盖同步首段，StopEntry 清除引用，调度停止由宿主负责。
        private IEnumerator entryExecution;
        // 下一次部署失败的一次性注入；TryDeploy 消费，完整重置清除。
        private bool failNextExpansion;
        // 下一次入场缺失视图的一次性注入；StartEncounter 消费后走正式回滚重建。
        private bool missingNextEntryView;
        // Dispose 开始时置位；门禁与通知据此拒绝后续调用及旧协程继续写入。
        private bool disposed;

        /// <summary>
        /// 保存入场前单个角色的探索表现与资源，用于部署或展开失败后的精确恢复。
        /// 玩家 HP/EP 从 Party 捕获，敌方从视图捕获；只随本次入场恢复快照保存。
        /// </summary>
        private sealed class RecoveryActor
        {
            // 入场前角色使用的冻结定义；恢复资源上限与角色配置时沿用。
            public ActorDefinition Definition;
            // 入场前角色逻辑脚底的 X/Z 平面值，以 Unity Vector2 表示，单位为米。
            public Vector2 Position;
            // 入场前生命值；玩家从 Party 读取，避免把仅存在于表现中的值写成持久资源。
            public int Hp;
            // 入场前技能资源点数；玩家从 Party 读取，敌方保留当时表现值。
            public int Ep;
            // 入场前角色表现朝向；回滚恢复，不从部署后的坐标重新推断。
            public bool FacingLeft;
            // 入场前角色根节点激活状态；缺失节点按可重建的激活状态记录。
            public bool Active;
        }

        /// <summary>
        /// 保存入场前的角色状态、领队、遭遇清理标志及自动运行设置。
        /// 入场开始时捕获，回滚时恢复探索；不替代用于失败重试的战斗初态。
        /// </summary>
        private sealed class ExplorationRecovery
        {
            // 本次入场前按角色编号捕获的恢复记录；回滚时允许先重建失效表现。
            public Dictionary<int, RecoveryActor> Actors;
            // 入场前探索领队编号；回滚后恢复跟随关系与相机目标。
            public int LeaderId;
            // 入场前原野敌人是否已清理；回滚不把失败入场当成遭遇完成。
            public bool EnemiesCleared;
            // 入场前自动探索开关；回滚按捕获值恢复。
            public bool AutomaticExploration;
            // 入场前敌方自动决策开关；回滚恢复，固定局面的临时关闭不覆盖它。
            public bool AutomaticEnemyTurns;
            // 入场前自动会话推进开关；回滚按捕获值恢复。
            public bool AutomaticPump;
        }

        // 最近一次入场前探索恢复快照；失败时读取，完整重置清空，不用它构造 Retry 初态。
        private ExplorationRecovery entryRecovery;

        /// <summary>
        /// 新战斗或重置准备完成时通知宿主复位局部决策状态；通知可重入，后续必须复核绑定所有权。
        /// </summary>
        public event Action BattlePrepared;

        /// <summary>
        /// 当前探索与战斗交接阶段，由本流程推进；结算阶段等待显式重试或继续。
        /// </summary>
        public BattleDemoMode Mode { get; private set; } = BattleDemoMode.Preparing;

        /// <summary>
        /// 本次完整重置以来是否已打开调查内容；入场与胜利继续不会重置。
        /// </summary>
        public bool InvestigationRead
        {
            get; private set;
        }

        /// <summary>
        /// 最近一次入场失败原因；成功准备入场或完整重置时清空。
        /// </summary>
        public string LastEntryFailure { get; private set; } = "";

        /// <summary>
        /// 本流程成功登记的会话端口绑定编号；与 SessionId 分开，重绑后旧流程失去所有权。
        /// </summary>
        public long BindingId
        {
            get; private set;
        }

        /// <summary>
        /// 当前采用的配置副本引用；完整重置可替换，其余遭遇和 Retry 沿用。
        /// </summary>
        public BattleDemoConfiguration Configuration => activeConfiguration;

        /// <summary>
        /// 当前探索状态机，供宿主 Tick 与查询；完整重置会替换实例。
        /// </summary>
        public BattleDemoExploration Exploration => exploration;

        /// <summary>
        /// Party 当前发布的只读持久资源快照，战斗临时伤害不会直接改写它。
        /// </summary>
        public PartySnapshot PartySnapshot => party.ReadSnapshot();

        /// <summary>导表路径的持久 Run；供宿主显式发起战斗外成长，旧路径为空。</summary>
        public RunState Run => run;

        internal PartyState Party => party;

        /// <summary>恢复地图记录并选择存活领队；Run 和 Party 继续由原有资源交接逻辑持有。</summary>
        internal void RestoreRegionProgress(bool enemiesCleared, bool investigationRead)
        {
            if (Mode != BattleDemoMode.Exploration)
            {
                throw new InvalidOperationException("地图进度只能在探索就绪后恢复。");
            }

            exploration.EnemiesCleared = enemiesCleared;
            InvestigationRead = investigationRead;
            SyncPartyViews();
            actors[3].Root.SetActive(!enemiesCleared);
            actors[4].Root.SetActive(!enemiesCleared);
            SetBodies(true);
            var leader = actors.Values.Where(actor => actor.ActorId <= 2 && actor.IsAlive)
                .OrderBy(actor => actor.ActorId).First();
            exploration.SetLeader(leader.ActorId);
            presentation.FollowLeader(leader.ActorId);
        }

        /// <summary>
        /// 从借用会话读取的当前战斗快照，是否可操作由绑定和阶段门禁另行判断。
        /// </summary>
        private BattleViewSnapshot Snapshot => session.Snapshot;

        /// <summary>
        /// 流程未释放且登记编号仍匹配应用当前绑定时为真；任何外部重绑立即使其为假。
        /// </summary>
        private bool OwnsBinding => !disposed && session.BindingId == BindingId;

        /// <summary>
        /// 本流程仍拥有当前会话绑定且宿主已完成场景准备时为真。
        /// </summary>
        private bool IsReady => OwnsBinding && ready();

        /// <summary>
        /// 宿主报告的焦点或弹窗暂停状态，不缓存，入场每帧重新读取。
        /// </summary>
        private bool IsPaused => paused();

        /// <summary>
        /// 转发共享自动决策开关，由正式入场、调试局面或恢复过程调整。
        /// </summary>
        private bool AutomaticEnemyTurns
        {
            get => automation.EnemyTurns; set => automation.EnemyTurns = value;
        }

        /// <summary>
        /// 转发共享会话自动推进开关，供重置与回滚保持宿主设置一致。
        /// </summary>
        private bool AutomaticPump
        {
            get => automation.Pump; set => automation.Pump = value;
        }

        /// <summary>
        /// 转发共享探索自动 Tick 开关，回滚时恢复入场前值。
        /// </summary>
        private bool AutomaticExploration
        {
            get => automation.Exploration; set => automation.Exploration = value;
        }

        /// <summary>
        /// 校验并借用会话、空间、共享角色与表现端口，接管传入 Party 的遭遇协调职责。
        /// 使用配置副本建立探索状态，调用方随后须显式 BindSession；Dispose 不销毁相机、配置或角色。
        /// </summary>
        public BattleEncounterFlow(
            IBattleSessionSystem session,
            IBattleSpace space,
            IDictionary<int, BattleDemoActor> actors,
            Camera viewCamera,
            BattleDemoConfiguration configuration,
            UnityBattleSpaceConfiguration spatialConfiguration,
            PartyState party,
            BattleDemoPlayback playback,
            BattleDemoFeedback feedback,
            BattleTurnInteraction interaction,
            BattleDemoAutomation automation,
            BattleEncounterPresentation presentation,
            Func<bool> ready,
            Func<bool> paused,
            Action<string> report,
            Action<string> fault,
            RunState run = null,
            string runEncounterId = null
        )
        {
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            this.space = space ?? throw new ArgumentNullException(nameof(space));
            this.actors = actors ?? throw new ArgumentNullException(nameof(actors));
            this.viewCamera = viewCamera ? viewCamera : throw new ArgumentNullException(nameof(viewCamera));
            activeConfiguration = configuration ? configuration : throw new ArgumentNullException(nameof(configuration));
            this.spatialConfiguration = spatialConfiguration ?? throw new ArgumentNullException(
                nameof(spatialConfiguration)
            );
            this.party = party ?? throw new ArgumentNullException(nameof(party));
            if (run != null && !ReferenceEquals(run.Party, party))
            {
                throw new ArgumentException("Run 与遭遇流程必须共享同一 Party", nameof(run));
            }

            this.run = run;
            this.runEncounterId = runEncounterId;
            this.playback = playback ?? throw new ArgumentNullException(nameof(playback));
            this.feedback = feedback;
            this.interaction = interaction ?? throw new ArgumentNullException(nameof(interaction));
            this.automation = automation ?? throw new ArgumentNullException(nameof(automation));
            this.presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
            this.ready = ready ?? throw new ArgumentNullException(nameof(ready));
            this.paused = paused ?? throw new ArgumentNullException(nameof(paused));
            this.report = report;
            this.fault = fault;
            BindingId = session.BindingId;
            CreateExploration();
        }

        /// <summary>
        /// 按当前配置与共享角色重建探索状态机，将碰撞遭遇统一转入 StartEncounter 并重置探索轨迹。
        /// </summary>
        private void CreateExploration()
        {
            exploration = new BattleDemoExploration(
                activeConfiguration,
                actors,
                viewCamera,
                space,
                (actor, preemptive) => StartEncounter(actor, preemptive),
                SetMessage,
                spatialConfiguration
            );
            exploration.Reset();
        }

        /// <summary>
        /// 将当前空间、播放端与决策规划器绑定到应用会话，并登记预期的新 BindingId。
        /// Bind 和暂停通知可同步重入，任一步被他人重绑即返回假；只有仍拥有绑定才让交互器接纳新代。
        /// </summary>
        public bool BindSession()
        {
            if (disposed)
            {
                return false;
            }

            var expectedBinding = checked(session.BindingId + 1);
            session.Bind(space, playback, new CatalogBattleDecisionPlanner());
            // Bind 的 Changed 观察者允许重新绑定，不能把别人换入的端口记成自己的所有权。
            if (disposed || session.BindingId != expectedBinding)
            {
                return false;
            }

            BindingId = expectedBinding;
            session.SetPaused(BindingId, IsPaused);
            if (!OwnsBinding)
            {
                return false;
            }

            interaction.BindCurrentSession();
            return OwnsBinding;
        }

        /// <summary>
        /// 沿用正式绑定流程重新取得会话端口所有权，并将结果返回调用方。
        /// </summary>
        private bool RebindSession()
        {
            return BindSession();
        }

        /// <summary>
        /// 仅在仍持有当前绑定时结束活动会话；会话 End 可能同步通知其他场景。
        /// 返回值要求通知后仍符合本次预期的绑定变化，防止后续清理覆盖别人接入的新端口。
        /// </summary>
        private bool EndOwnedSession()
        {
            if (!OwnsBinding)
            {
                return false;
            }

            var previousBindingId = BindingId;
            var ended = session.End(session.SessionId);
            // End 的通知可以同步换入下一位场景；只认自己预期的一次解绑。
            return !disposed && session.BindingId == (ended ? checked(previousBindingId + 1) : previousBindingId);
        }

        /// <summary>
        /// 宿主确认资源和面板就绪后切入探索；已 Dispose 时忽略。
        /// </summary>
        public void MarkReady()
        {
            if (!disposed)
            {
                Mode = BattleDemoMode.Exploration;
            }
        }

        /// <summary>
        /// 宿主战斗 Tick 前核对就绪与会话故障、终局状态；故障进入 Fault，终局进入 Result 并清理草稿。
        /// 仅活动会话且存在快照时返回真，允许宿主继续 Pump 或处理决策。
        /// </summary>
        public bool CheckBattlePhase()
        {
            if (!IsReady)
            {
                return false;
            }

            if (session.Phase == BattleSessionPhase.Faulted || Snapshot?.Phase == BattlePhase.Faulted)
            {
                Fault(session.Diagnostic + " " + Snapshot?.Fault);
                return false;
            }

            if (session.Phase == BattleSessionPhase.Ended && Snapshot?.Result != null)
            {
                if (run != null && Snapshot.Result.Outcome == BattleOutcome.Defeat
                    && run.EncounterPhase == RunEncounterPhase.Active)
                {
                    var expectedSessionId = session.SessionId;
                    var failed = run.ReportFailure(runEncounter, Snapshot.Result);
                    if (!OwnsBinding || session.SessionId != expectedSessionId)
                    {
                        return false;
                    }

                    if (!failed.Accepted)
                    {
                        Fault("Run 失败记录被拒绝：" + failed.Reason);
                        return false;
                    }
                }

                Mode = BattleDemoMode.Result;
                interaction.ClearDraft();
                return false;
            }

            return session.Phase == BattleSessionPhase.Active && Snapshot != null;
        }

        /// <summary>
        /// 按领队到调查点的米制距离与空间视线计算可调查性；场景阶段与就绪条件由入口补充。
        /// </summary>
        public bool CanInvestigate()
        {
            return !disposed && exploration != null && Vector2.Distance(
                exploration.Leader.Point,
                activeConfiguration.InvestigationPoint
            ) <= activeConfiguration.InvestigationRadius && space.HasLineOfSight(
                Point(exploration.Leader.Point),
                Point(activeConfiguration.InvestigationPoint)
            );
        }

        /// <summary>
        /// 在就绪的探索阶段打开可达调查内容，停止探索移动并刷新；条件不足返回假。
        /// </summary>
        public bool Investigate()
        {
            if (!IsReady || Mode != BattleDemoMode.Exploration || !CanInvestigate())
            {
                return false;
            }

            InvestigationRead = true;
            Mode = BattleDemoMode.Investigation;
            exploration.Stop();
            Refresh();
            return true;
        }

        /// <summary>
        /// 关闭调查回到探索，并施加 0.1 个非缩放秒的输入锁，避免关闭按键继续触发探索。
        /// </summary>
        public void CloseInvestigation()
        {
            if (disposed || Mode != BattleDemoMode.Investigation)
            {
                return;
            }

            Mode = BattleDemoMode.Exploration;
            interaction.LockInputFor(0.1f);
        }

        /// <summary>
        /// 登记一次部署失败注入，供下一次 TryDeploy 消费；已释放时忽略。
        /// </summary>
        public void FailNextExpansion()
        {
            if (!disposed)
            {
                failNextExpansion = true;
            }
        }

        /// <summary>
        /// 登记一次角色视图缺失注入，下一次正式入场走恢复链；已释放时忽略。
        /// </summary>
        public void MissNextEntryView()
        {
            if (!disposed)
            {
                missingNextEntryView = true;
            }
        }

        /// <summary>
        /// 在就绪且仍拥有绑定时停止旧入场、撤销 Party 资格并结束旧会话，再取消可能重入的播放。
        /// 接纳新的配置副本，重建探索与满资源 Party 后重新绑定；外部通知夺走绑定时立即返回假。
        /// 成功时复位自动运行、调查和错误状态，副本实际销毁由调用控制器负责。
        /// </summary>
        public bool Reset(BattleDemoConfiguration configuration, RunState nextRun = null, string nextEncounterId = null)
        {
            if (!IsReady)
            {
                return false;
            }

            if (configuration.UseLubanContent != (nextRun != null))
            {
                SetMessage("完整重置必须提供与内容来源一致的新 Run。");
                return false;
            }

            var definition = nextRun == null
                ? configuration.CaptureDefinition()
                : nextRun.Catalog.GetEncounter(nextEncounterId).Initial.Definition;
            StopEntry();
            AbandonRunAttempt();
            if (!OwnsBinding)
            {
                return false;
            }

            if (run == null)
            {
                party.CancelBattle(session.SessionId);
            }
            if (!EndOwnedSession())
            {
                return false;
            }

            var releasedBinding = session.BindingId;
            playback.Cancel();
            if (disposed || session.BindingId != releasedBinding)
            {
                return false;
            }

            feedback?.Clear();
            interaction.ClearDraft();
            if (disposed || session.BindingId != releasedBinding)
            {
                return false;
            }

            activeConfiguration = configuration;
            run = nextRun;
            runEncounterId = nextEncounterId;
            party = run?.Party ?? new PartyState(definition);
            playback.UpdateSettings(configuration.PlaybackSpeed);
            interaction.UpdateSettings(configuration.TacticalMoveSpeed);
            CreateExploration();
            if (!RebindSession())
            {
                return false;
            }

            foreach (var actor in actors.Values)
            {
                actor.Root.SetActive(true);
                var stats = definition.Actors.First(item => item.ActorId == actor.ActorId);
                actor.SetResources(stats, stats.MaxHp, stats.MaxEp);
                actor.SetFacing(actor.ActorId > 2);
                actor.Play(CharacterMotion.Idle, true);
            }

            SyncPartyViews();
            presentation.ResetField();
            if (!OwnsBinding)
            {
                return false;
            }

            SetBodies(true);
            exploration.Reset();
            InvestigationRead = false;
            failNextExpansion = missingNextEntryView = false;
            entryRecovery = null;
            LastEntryFailure = "";
            Mode = BattleDemoMode.Exploration;
            presentation.FollowLeader(1);
            AutomaticEnemyTurns = AutomaticPump = AutomaticExploration = true;
            BattlePrepared?.Invoke();
            if (!OwnsBinding)
            {
                return false;
            }

            interaction.LockInputFor(0.15f);
            SetMessage("Demo 已重置。");
            Refresh();
            return true;
        }

        /// <summary>
        /// 流程尚未释放时向宿主发布提示；报告委托为空则忽略。
        /// </summary>
        private void SetMessage(string text)
        {
            if (!disposed)
            {
                report?.Invoke(text);
            }
        }

        /// <summary>
        /// 切入故障阶段，仅暂停仍属于自己的就绪会话，再把错误交给宿主展示。
        /// </summary>
        public void Fault(string text)
        {
            if (disposed)
            {
                return;
            }

            Mode = BattleDemoMode.Fault;
            if (IsReady)
            {
                session.SetPaused(BindingId, true);
            }

            fault?.Invoke(text);
        }

        /// <summary>
        /// 流程存活时请求宿主刷新表现与 HUD，不推进核心。
        /// </summary>
        private void Refresh()
        {
            if (!disposed)
            {
                presentation.Refresh();
            }
        }

        /// <summary>
        /// 仅接纳未暂停探索中的新遭遇；先捕获探索恢复点，再验证视图和部署空间。
        /// 冻结战斗定义、站位和 Party 资源，Begin 成功后绑定捕获修订，再开始入场表现。
        /// 准备失败走回滚，通知后的绑定变化会中止后续写入；返回真表示入场已启动。
        /// </summary>
        public bool StartEncounter(int enemyId, bool preemptive)
        {
            if (!IsReady || Mode != BattleDemoMode.Exploration || exploration.EnemiesCleared || IsPaused || session.IsPaused)
            {
                return false;
            }

            entryRecovery = CaptureExplorationRecovery();
            Mode = BattleDemoMode.Entering;
            try
            {
                if (missingNextEntryView)
                {
                    missingNextEntryView = false;
                    if (actors[2].View)
                    {
                        UnityEngine.Object.Destroy(actors[2].View);
                    }

                    RollbackEntry("展开表现对象缺失：H02 View", 2);
                    return false;
                }

                if (!EntryObjectsReady())
                {
                    RollbackEntry("展开表现对象缺失");
                    return false;
                }

                exploration.Stop();
                if (!TryDeploy(enemyId, out var positions))
                {
                    RollbackEntry("附近没有足够的战斗站位，请调整位置后重试。");
                    return false;
                }

                var template = run?.Catalog.GetEncounter(runEncounterId).Initial;
                var definition = template?.Definition ?? activeConfiguration.CaptureDefinition();
                var partyResources = party.ReadSnapshot();
                var deployedActors = actors.Values.OrderBy(actor => actor.ActorId).Select(
                    actor => new ActorInitialState(
                        actor.ActorId,
                        positions[actor.ActorId],
                        actor.Definition.Team == BattleTeam.Player ? partyResources.GetActor(actor.ActorId).Hp : actor.Hp,
                        actor.Definition.Team == BattleTeam.Player ? partyResources.GetActor(actor.ActorId).Ep : actor.Ep,
                        readyAt: template?.Actors.First(item => item.ActorId == actor.ActorId).ReadyAt,
                        facing: new BattlePoint(actor.FacingLeft ? -1 : 1, 0)
                    )
                );
                var opening = preemptive ? BattleOpening.Preemptive : BattleOpening.Normal;
                var initial = run == null
                    ? party.CaptureInitial(new BattleInitialSnapshot(definition, deployedActors, opening,
                        exploration.LeaderId, snapshotId: "encounter-01"))
                    : BattleRunContentAdapter.CaptureDeployment(run, runEncounterId, deployedActors, opening,
                        exploration.LeaderId);
                if (!EntryObjectsReady())
                {
                    RollbackEntry("创建战斗前展开表现对象缺失");
                    return false;
                }

                var reply = run == null ? session.Begin(initial) : session.Begin(run, runEncounterId, initial);
                if (disposed || !OwnsBinding)
                {
                    return false;
                }

                if (!reply.Accepted)
                {
                    RollbackEntry("入场校验失败：" + reply.Reason);
                    return false;
                }

                runEncounter = session.RunEncounter;
                if (run == null && !BindPartyBattle(partyResources.Revision))
                {
                    return false;
                }

                SetBodies(false);
                interaction.ClearDraft();
                if (!OwnsBinding)
                {
                    return false;
                }

                AutomaticEnemyTurns = AutomaticPump = true;
                BattlePrepared?.Invoke();
                if (!OwnsBinding)
                {
                    return false;
                }

                LastEntryFailure = "";
                SetMessage(preemptive ? "先制成功 · 领队首先行动" : "进入战斗 · 正常开局");
                StartEntry(positions);
                return true;
            }
            catch (Exception error)
            {
                RollbackEntry("入场准备失败：" + error.Message);
                return false;
            }
        }

        /// <summary>
        /// 使用当前配置、地图和角色位置规划合法入场站位；一次性失败注入或无解时返回假及输出集合。
        /// </summary>
        private bool TryDeploy(int enemyId, out Dictionary<int, BattlePoint> positions)
        {
            positions = new Dictionary<int, BattlePoint>();
            if (failNextExpansion)
            {
                failNextExpansion = false;
                return false;
            }

            var currentPositions = actors.Values.ToDictionary(actor => actor.ActorId, actor => actor.Point);
            return new BattleDemoDeployment(activeConfiguration, spatialConfiguration, space).TryPlan(
                currentPositions,
                exploration.LeaderId,
                enemyId,
                out positions
            );
        }

        /// <summary>
        /// 以启动时捕获的入场代际、SessionId 和 BindingId 校验每次继续执行的资格。
        /// 按非缩放秒插值场景角色，暂停期间不累计时长；表现缺失或异常触发探索回滚。
        /// 结束时投影同一核心快照并切入 Battle，旧执行失效时直接退出，不能覆盖后续场景。
        /// </summary>
        private IEnumerator AnimateEntry(
            Dictionary<int, BattlePoint> positions,
            long version,
            long sessionId,
            long binding
        )
        {
            if (!IsEntryCurrent(version, sessionId, binding) || !RunEntryPresentation(() =>
            {
            }))
            {
                yield break;
            }

            var positionsBeforeEntry = actors.Values.ToDictionary(actor => actor.ActorId, actor => actor.Point);
            var durationSeconds = activeConfiguration.EntryDuration;
            var elapsedSeconds = 0f;
            if (!RunEntryPresentation(() =>
            {
                foreach (var actor in actors.Values)
                {
                    if (actor.IsAlive
                        && Vector2.Distance(positionsBeforeEntry[actor.ActorId], Vec(positions[actor.ActorId])) > 0.01f)
                    {
                        actor.Play(CharacterMotion.Walk, true);
                    }
                }
            }))
            {
                yield break;
            }

            while (elapsedSeconds < durationSeconds)
            {
                if (!IsEntryCurrent(version, sessionId, binding))
                {
                    yield break;
                }

                if (!IsPaused)
                {
                    elapsedSeconds += Mathf.Min(Time.unscaledDeltaTime, BattleDemoGeometry.MaximumTickSeconds);
                }

                if (!RunEntryPresentation(() =>
                {
                    foreach (var actor in actors.Values)
                    {
                        actor.SetPosition(
                            Vector2.Lerp(
                                positionsBeforeEntry[actor.ActorId],
                                Vec(positions[actor.ActorId]),
                                Mathf.Clamp01(elapsedSeconds / durationSeconds)
                            )
                        );
                    }

                    presentation.UpdateBattleCamera();
                }))
                {
                    yield break;
                }

                yield return null;
            }

            if (!IsEntryCurrent(version, sessionId, binding))
            {
                yield break;
            }

            if (!RunEntryPresentation(() =>
            {
                SyncViews(true);
                foreach (var actor in actors.Values)
                {
                    actor.Play(actor.IsAlive ? CharacterMotion.Idle : CharacterMotion.Down, true);
                }
            }))
            {
                yield break;
            }

            Mode = BattleDemoMode.Battle;
            entryRoutine = null;
            interaction.LockInputFor(0.1f);
            Refresh();
        }

        /// <summary>
        /// 要求流程存活、样例角色数完整且每个角色的必需表现资源均已就绪。
        /// </summary>
        public bool EntryObjectsReady()
        {
            return !disposed && actors.Count == BattleDemoGeometry.ActorCount && actors.Values.All(
                actor => actor.PresentationReady
            );
        }

        /// <summary>
        /// 在每段入场表现前验证必需角色对象，再调用所提供的表现操作。
        /// 对象缺失或操作抛错时统一回滚并返回假，调用协程据此退出；不把表现失败当作战斗事实。
        /// </summary>
        private bool RunEntryPresentation(Action presentation)
        {
            if (!EntryObjectsReady())
            {
                RollbackEntry("展开动画中必需表现对象缺失");
                return false;
            }

            try
            {
                presentation();
                return true;
            }
            catch (Exception error)
            {
                RollbackEntry("展开动画失败：" + error.Message);
                return false;
            }
        }

        /// <summary>
        /// 捕获入场前角色脚底、朝向、激活状态和探索开关；玩家资源从 Party 读取。
        /// 返回记录仅供失败回到探索，Retry 另用会话冻结的战斗初态。
        /// </summary>
        private ExplorationRecovery CaptureExplorationRecovery()
        {
            var resources = party.ReadSnapshot();
            return new ExplorationRecovery
            {
                Actors = actors.Values.ToDictionary(
                    actor => actor.ActorId,
                    actor => new RecoveryActor
                    {
                        Definition = actor.Definition,
                        Position = actor.Point,
                        Hp = actor.Definition.Team == BattleTeam.Player
                        ? resources.GetActor(actor.ActorId).Hp : actor.Hp,
                        Ep = actor.Definition.Team == BattleTeam.Player ? resources.GetActor(actor.ActorId).Ep : actor.Ep,
                        FacingLeft = actor.FacingLeft,
                        Active = !actor.Root || actor.Root.activeSelf
                    }
                ),
                LeaderId = exploration.LeaderId,
                EnemiesCleared = exploration.EnemiesCleared,
                AutomaticExploration = AutomaticExploration,
                AutomaticEnemyTurns = AutomaticEnemyTurns,
                AutomaticPump = AutomaticPump
            };
        }

        /// <summary>
        /// 仅在本流程仍拥有绑定时停止入场并结束旧会话，先让旧回调失效再取消播放。
        /// 按入场前快照重建缺失视图、恢复 Party 资源和探索设置，重新绑定后短锁输入。
        /// 缺恢复快照或恢复失败进入 Fault；执行期间被他人重绑则停止，避免覆盖新场景。
        /// </summary>
        public void RollbackEntry(string reason, int forceRebuildActorId = 0)
        {
            if (disposed || !OwnsBinding)
            {
                return;
            }

            StopEntry();
            // 先使旧会话失效，再重建视图或触发取消回调。
            AbandonRunAttempt();
            if (!OwnsBinding)
            {
                return;
            }

            if (run == null)
            {
                party.CancelBattle(session.SessionId);
            }
            if (!EndOwnedSession())
            {
                return;
            }

            var releasedBinding = session.BindingId;
            playback.Cancel();
            if (disposed || session.BindingId != releasedBinding)
            {
                return;
            }

            feedback?.Clear();
            LastEntryFailure = reason;
            try
            {
                if (entryRecovery == null)
                {
                    throw new InvalidOperationException("缺少入场前探索恢复快照");
                }

                foreach (var pair in entryRecovery.Actors)
                {
                    var actor = actors[pair.Key];
                    var saved = pair.Value;
                    if (pair.Key == forceRebuildActorId || !actor.PresentationReady)
                    {
                        actor = presentation.RecreateActor(pair.Key);
                        actors[pair.Key] = actor;
                    }

                    actor.SetResources(saved.Definition, saved.Hp, saved.Ep);
                    actor.SetPosition(saved.Position);
                    actor.SetFacing(saved.FacingLeft);
                    actor.Root.SetActive(saved.Active);
                    actor.Play(actor.IsAlive ? CharacterMotion.Idle : CharacterMotion.Down, true);
                }

                SyncPartyViews();
                Mode = BattleDemoMode.Exploration;
                if (!RebindSession())
                {
                    return;
                }

                interaction.ClearDraft();
                if (!OwnsBinding)
                {
                    return;
                }

                SetBodies(true);
                exploration.EnemiesCleared = entryRecovery.EnemiesCleared;
                exploration.SetLeader(entryRecovery.LeaderId);
                exploration.SuppressFailedEncounter();
                AutomaticExploration = entryRecovery.AutomaticExploration;
                AutomaticEnemyTurns = entryRecovery.AutomaticEnemyTurns;
                AutomaticPump = entryRecovery.AutomaticPump;
                presentation.FollowLeader(entryRecovery.LeaderId);
                interaction.LockInputFor(0.15f);
                SetMessage(reason + "；已恢复探索，请调整位置后重试。");
                Refresh();
            }
            catch (Exception error)
            {
                if (disposed || (session.BindingId != releasedBinding && !OwnsBinding) || !RebindSession())
                {
                    return;
                }

                Fault("入场回滚失败：" + error.Message);
            }
        }

        /// <summary>
        /// 先摆出样例可复现的接触站位，再调用正式遭遇入口；就绪、暂停或视图条件不满足时拒绝。
        /// </summary>
        public bool DebugStartBattle(bool preemptive = false)
        {
            if (!IsReady || Mode != BattleDemoMode.Exploration || IsPaused || session.IsPaused)
            {
                return false;
            }

            if (!EntryObjectsReady())
            {
                entryRecovery = CaptureExplorationRecovery();
                RollbackEntry("入场准备前必需表现对象缺失");
                return false;
            }

            // 调试入口先摆出可复现的合法遭遇，再走同一条正式入场链。
            actors[exploration.LeaderId].SetPosition(new Vector2(4.2f, -1));
            actors[3].SetPosition(new Vector2(5, -1));
            actors[exploration.LeaderId == 1 ? 2 : 1].SetPosition(new Vector2(3, -1));
            actors[4].SetPosition(new Vector2(7, 2));
            Physics.SyncTransforms();
            return StartEncounter(3, preemptive);
        }

        /// <summary>
        /// 胜利交接后恢复下一组样例敌人与探索站位，沿用同一冻结 Run、目录和持久 Party。
        /// 仅已清敌且没有活动尝试的探索阶段允许准备，不能用此入口绕过结算或失败重试。
        /// </summary>
        public bool DebugPrepareNextEncounter()
        {
            if (!IsReady || Mode != BattleDemoMode.Exploration || IsPaused || session.IsPaused
                || !exploration.EnemiesCleared || run == null || run.EncounterPhase != RunEncounterPhase.None)
            {
                return false;
            }

            return Reset(activeConfiguration, run, runEncounterId);
        }

        /// <summary>
        /// 保存探索恢复点后停止旧入场与播放，重新绑定并使用固定定义 Begin 战斗。
        /// 绑定当时 Party 修订后通过同一入场表现进入战斗，关闭敌方自动决策以保留调试局面。
        /// </summary>
        public bool DebugLoadFixture(BattleDemoFixture fixture)
        {
            return DebugLoadFixture(BattleDemoDefinitions.CreateFixture(fixture));
        }

        /// <summary>
        /// 为独立验证接纳显式冻结初态，仍走正式重绑、Party 资格和入场播放。
        /// 仅 C# 内容路径开放此调试入口，不能将任意夹具写入生产 Run。
        /// </summary>
        public bool DebugLoadFixture(BattleInitialSnapshot initial)
        {
            if (initial == null || !IsReady || IsPaused || session.IsPaused)
            {
                return false;
            }

            if (run != null)
            {
                SetMessage("固定夹具使用 C# 内容路径；当前 Run 请从探索正式入场。");
                return false;
            }

            if (Mode == BattleDemoMode.Exploration || entryRecovery == null)
            {
                entryRecovery = CaptureExplorationRecovery();
            }

            if (!EntryObjectsReady())
            {
                RollbackEntry("固定局面准备前必需表现对象缺失");
                return false;
            }

            StopEntry();
            playback.Cancel();
            if (!OwnsBinding)
            {
                return false;
            }

            exploration.Stop();
            SetBodies(false);
            if (!RebindSession())
            {
                return false;
            }

            var partyRevision = party.ReadSnapshot().Revision;
            var reply = session.Begin(initial);
            if (disposed || !OwnsBinding)
            {
                return false;
            }

            if (!reply.Accepted)
            {
                SetMessage(reply.Reason);
                return false;
            }

            if (!BindPartyBattle(partyRevision))
            {
                return false;
            }

            SyncViews(false);
            Mode = BattleDemoMode.Entering;
            interaction.ClearDraft();
            if (!OwnsBinding)
            {
                return false;
            }

            AutomaticEnemyTurns = false;
            AutomaticPump = true;
            BattlePrepared?.Invoke();
            if (!OwnsBinding)
            {
                return false;
            }

            var positions = session.InitialSnapshot.Actors.ToDictionary(actor => actor.ActorId, actor => actor.Position);
            StartEntry(positions);
            SetMessage("固定局面 " + initial.Definition.Version + " · 通过公共指令入口验证");
            return true;
        }

        /// <summary>
        /// 只在探索阶段经 Party 校验并修改一至二号队员资源，再同步角色资源与倒地表现；拒绝不投影。
        /// </summary>
        public bool DebugSetPlayerResources(int actorId, int hp, int ep)
        {
            if (!IsReady || Mode != BattleDemoMode.Exploration || actorId < 1 || actorId > 2)
            {
                return false;
            }

            var resources = party.ReadSnapshot();
            var changed = run == null
                ? party.SetResources(actorId, hp, ep)
                : party.SetResources(resources.GetActor(actorId).PersistentActorId, hp, ep, resources.Revision);
            if (!changed.Accepted)
            {
                SetMessage(changed.Reason);
                return false;
            }

            SyncPartyViews();
            actors[actorId].Play(hp <= 0 ? CharacterMotion.Down : CharacterMotion.Idle, true);
            Refresh();
            return true;
        }

        /// <summary>
        /// 仅在未暂停的失败结算阶段接纳 Retry；会话复用本场冻结初态、定义和站位创建新实例。
        /// 沿用遭遇捕获的 Party 修订重绑资源资格，复位显示后重走入场；不读取当前 Inspector 调参。
        /// </summary>
        public bool RetryBattle()
        {
            if (!IsReady || IsPaused || session.IsPaused || Mode != BattleDemoMode.Result
                || Snapshot?.Result?.Outcome != BattleOutcome.Defeat)
            {
                return false;
            }

            Mode = BattleDemoMode.Entering;
            // Retry 从会话冻结初态创建新实例，不从当前配置或失败末态重新采样。
            var reply = session.Retry(session.SessionId);
            if (disposed || !OwnsBinding)
            {
                return false;
            }

            if (!reply.Accepted)
            {
                Fault("无法恢复本场战斗，请重新开始 Demo。" + reply.Reason);
                return false;
            }

            runEncounter = session.RunEncounter;
            if (run == null && !BindPartyBattle(encounterPartyRevision))
            {
                return false;
            }

            SyncViews(false);
            interaction.ClearDraft();
            if (!OwnsBinding)
            {
                return false;
            }

            SetBodies(false);
            BattlePrepared?.Invoke();
            if (!OwnsBinding)
            {
                return false;
            }

            StartEntry(session.InitialSnapshot.Actors.ToDictionary(actor => actor.ActorId, actor => actor.Position));
            return true;
        }

        /// <summary>
        /// 仅在未暂停的胜利结算阶段，要求 Party 按本会话与捕获修订一次接纳完整终态。
        /// 先投影终态与持久 HP/EP，再结束并重绑会话，选择存活队员为领队恢复探索。
        /// 重复或过期写回由 Party 拒绝；通知中失去绑定时停止后续场景操作。
        /// </summary>
        public bool ContinueAfterVictory()
        {
            if (!IsReady || IsPaused || session.IsPaused || Mode != BattleDemoMode.Result
                || Snapshot?.Result?.Outcome != BattleOutcome.Victory)
            {
                return false;
            }

            var completedSessionId = session.SessionId;
            var completed = Snapshot;
            var handoffReason = "";
            if (run == null)
            {
                var handoff = party.ApplyVictory(completedSessionId, completed.Result);
                handoffReason = handoff.Accepted ? "" : handoff.Reason;
            }
            else
            {
                var preparation = run.PrepareVictory(runEncounter, completed.Result);
                if (!preparation.Accepted)
                {
                    handoffReason = preparation.Reason;
                }
                else
                {
                    var handoff = run.AdoptVictory(preparation);
                    handoffReason = handoff.Accepted ? "" : handoff.Reason;
                }
            }

            if (!OwnsBinding || session.SessionId != completedSessionId)
            {
                return false;
            }

            if (handoffReason.Length != 0)
            {
                Fault("队伍结算交接失败：" + handoffReason);
                return false;
            }

            runEncounter = null;
            // 先投影同一终态，再释放会话；探索永远从 Party 读取保留资源。
            SyncViews(true);
            SyncPartyViews();
            var leader = completed.Actors.Where(actor => actor.Team == BattleTeam.Player && actor.IsAlive).OrderBy(
                actor => actor.ActorId
            ).FirstOrDefault();
            if (leader == null)
            {
                Fault("胜利结果中没有存活队员。");
                return false;
            }

            if (!EndOwnedSession() || !RebindSession())
            {
                return false;
            }

            exploration.EnemiesCleared = true;
            exploration.SetLeader(leader.ActorId);
            actors[3].Root.SetActive(false);
            actors[4].Root.SetActive(false);
            SetBodies(true);
            foreach (var actor in actors.Values)
            {
                if (actor.ActorId <= 2)
                {
                    actor.Play(actor.IsAlive ? CharacterMotion.Idle : CharacterMotion.Down, true);
                }
            }

            Mode = BattleDemoMode.Exploration;
            interaction.ClearDraft();
            if (!OwnsBinding)
            {
                return false;
            }

            presentation.FollowLeader(leader.ActorId);
            interaction.LockInputFor(0.15f);
            SetMessage("胜利 · 保留 HP / EP，恢复探索。");
            Refresh();
            return true;
        }

        /// <summary>
        /// 将当前快照的资源与状态投影到共享角色表现，按 position 决定是否同步坐标。
        /// 有效 Draft 仍拥有其角色显示位置时跳过该坐标，避免试走被快照回拉。
        /// </summary>
        private void SyncViews(bool position)
        {
            if (disposed || Snapshot == null)
            {
                return;
            }

            foreach (var snapshot in Snapshot.Actors)
            {
                actors[snapshot.ActorId].Apply(
                    snapshot,
                    position && !(interaction.IsTurnDraftCurrent && interaction.TurnDraft.ActorId == snapshot.ActorId)
                );
            }
        }

        /// <summary>
        /// 将 Party 发布的持久资源投影到已有队员视图；不把视图值反写 Party。
        /// </summary>
        private void SyncPartyViews()
        {
            foreach (var member in party.ReadSnapshot().Actors)
            {
                if (actors.TryGetValue(member.ActorId, out var view))
                {
                    view.ApplyPersistentResources(member);
                }
            }
        }

        /// <summary>
        /// 在 Begin 或 Retry 接纳后登记当前会话和预先捕获的 Party 修订，作为胜利交接资格。
        /// 成功才记下遭遇修订；修订过期等绑定失败会结束该会话并进入 Fault。
        /// </summary>
        private bool BindPartyBattle(long partyRevision)
        {
            var bound = party.BindBattle(session.SessionId, partyRevision);
            if (!bound.Accepted)
            {
                session.End(session.SessionId);
                Fault("队伍战斗资源绑定失败：" + bound.Reason);
                return false;
            }

            encounterPartyRevision = partyRevision;
            return true;
        }

        /// <summary>显式废弃本流程的精确尝试；清除旧重试资格后，才允许恢复探索、重置或释放。</summary>
        private void AbandonRunAttempt()
        {
            var attempt = runEncounter;
            runEncounter = null;
            if (attempt == null || run == null || !ReferenceEquals(run.CurrentEncounter, attempt))
            {
                return;
            }

            try
            {
                run.Abandon(attempt);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
            }
        }

        /// <summary>
        /// 根据请求、角色存活和根节点激活状态开关探索碰撞体，并同步 Unity 物理变换。
        /// </summary>
        private void SetBodies(bool value)
        {
            foreach (var actor in actors.Values)
            {
                actor.Body.enabled = value && actor.IsAlive && actor.Root.activeSelf;
            }

            Physics.SyncTransforms();
        }

        /// <summary>
        /// 撤销上一代入场后捕获代际、会话和绑定编号，先保存枚举器再交给宿主启动。
        /// 启动可能同步运行首段并重入；返回后须复核身份，已失效则停止新句柄，不登记为当前协程。
        /// </summary>
        private void StartEntry(Dictionary<int, BattlePoint> positions)
        {
            if (!OwnsBinding)
            {
                return;
            }

            StopEntry();
            var entryGeneration = generation;
            var sessionId = session.SessionId;
            var entryBindingId = BindingId;
            // 先保存枚举器：宿主启动可同步跑到首个 yield，期间可能回滚并撤销本代。
            entryExecution = AnimateEntry(positions, entryGeneration, sessionId, entryBindingId);
            var startedRoutine = presentation.StartRoutine(entryExecution);
            if (!IsEntryCurrent(entryGeneration, sessionId, entryBindingId))
            {
                if (startedRoutine != null)
                {
                    presentation.StopRoutine(startedRoutine);
                }

                return;
            }

            entryRoutine = startedRoutine;
        }

        /// <summary>
        /// 同时检查流程存活、入场代际、会话编号、绑定所有权和 Entering 阶段，阻止旧枚举器继续写表现。
        /// </summary>
        private bool IsEntryCurrent(long version, long sessionId, long binding)
        {
            return !disposed && version == generation && OwnsBinding && BindingId == binding
                && session.SessionId == sessionId
                && Mode == BattleDemoMode.Entering;
        }

        /// <summary>
        /// 先递增入场代际并清空句柄、枚举器引用，再通知宿主停止旧协程。
        /// 此处通过宿主端口停止调度，不直接调用枚举器 Dispose；同步停止回调也只能看到已失效代际。
        /// </summary>
        private void StopEntry()
        {
            // 先撤销代际再调用宿主，StopRoutine 内同步触发的旧回调不能改变新场景。
            generation++;
            var previousRoutine = entryRoutine;
            entryRoutine = null;
            entryExecution = null;
            if (previousRoutine != null)
            {
                presentation.StopRoutine(previousRoutine);
            }
        }

        /// <summary>
        /// 幂等撤销本流程的事件和入场执行，先置释放标志使任何重入立即失效。
        /// 只在释放前拥有且停止回调后仍匹配的绑定上撤销 Party 资格并 Unbind，不影响别人后接入的会话。
        /// </summary>
        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            var ownsBinding = OwnsBinding;
            var ownedBindingId = BindingId;
            var ownedSessionId = session.SessionId;
            disposed = true;
            BattlePrepared = null;
            StopEntry();
            AbandonRunAttempt();
            if (ownsBinding && session.BindingId == ownedBindingId)
            {
                if (run == null)
                {
                    party.CancelBattle(ownedSessionId);
                }
                session.Unbind();
            }
        }

        /// <summary>
        /// 把 Unity 二维探索平面值转换为核心 X/Z 米制坐标。
        /// </summary>
        private static BattlePoint Point(Vector2 value)
        {
            return new BattlePoint(value.x, value.y);
        }

        /// <summary>
        /// 把核心 X/Z 米制坐标转换为 Unity 二维表现值，供入场插值使用。
        /// </summary>
        private static Vector2 Vec(BattlePoint value)
        {
            return new Vector2((float)value.X, (float)value.Z);
        }
    }
}
