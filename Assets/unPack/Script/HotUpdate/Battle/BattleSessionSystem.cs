using System;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text;
using System.Globalization;
using ATFramework.Application;
using ATFramework.Battle;
using QFramework;

namespace ATFramework.HotUpdate.Battle
{
    /// <summary>持有一场战斗及表现门禁；只有显式 Pump 能推进核心时间。</summary>
    public sealed class BattleSessionSystem : AbstractSystem, IBattleSessionSystem
    {
        /// <summary>进程内单调分配尝试编号；多个会话实例共用，避免迟到回调碰撞。</summary>
        private static long nextSessionId;
        /// <summary>当前绑定的空间查询端口，解绑后清空。</summary>
        private IBattleSpace space;
        /// <summary>当前绑定的表现端口，仅观察已结算事件。</summary>
        private IBattlePlayback playback;
        /// <summary>本场唯一战斗事实来源；Run 模式直接借用当前尝试的 Runtime。</summary>
        private BattleRuntime runtime;
        /// <summary>当前绑定的决策规划器，通过失效上下文限制可用期。</summary>
        private IBattleDecisionPlanner decisionPlanner;
        /// <summary>本绑定使用的效果注册表，创建与重试时传入核心。</summary>
        private BattleEffectRegistry effects;
        /// <summary>本绑定显式指定的排程策略；为空时按每场 Rules.TimelineMode 自动解析（默认 AT）。</summary>
        private IBattleSchedulePolicy schedulePolicy;
        /// <summary>同步请求执行门禁，阻止外部端口回调递归推进。</summary>
        private bool accepting;
        /// <summary>同步通知深度，通知期间拒绝新的战斗输入。</summary>
        private int notificationDepth;
        /// <summary>已发布到表现端的最大批次编号，避免终局重复播放。</summary>
        private long lastPresentedBatchId;
        private const int MaxTraceEntries = 2048;
        /// <summary>按发生顺序保存的有界诊断轨迹。</summary>
        private readonly Queue<string> trace = new Queue<string>();
        /// <summary>诊断容量耗尽后丢弃的旧条目数量。</summary>
        private long droppedTraceEntries;
        /// <summary>核心最近发布的不可变快照，同修订读取复用该对象。</summary>
        private BattleViewSnapshot cachedSnapshot;
        /// <summary>当前窗口尚未提交的 AI 计划；提交或解绑即消费。</summary>
        private BattleAiPlan pendingAiPlan;
        /// <summary>当前 Run 的借用引用；解绑时只废弃本会话持有的精确尝试。</summary>
        private RunState activeRun;
        /// <summary>与会话 Runtime 相同的 Run 尝试；旧独立战斗保持为空。</summary>
        public RunEncounter RunEncounter { get; private set; }
        /// <summary>当前尝试的唯一编号，解绑也会使旧编号失效。</summary>
        public long SessionId { get; private set; }
        /// <summary>当前端口绑定代次，用于阻止同步重绑后旧调用继续发布。</summary>
        public long BindingId { get; private set; }
        /// <summary>核心状态与表现门禁合成的会话阶段。</summary>
        public BattleSessionPhase Phase { get; private set; } = BattleSessionPhase.Unbound;
        /// <summary>暂停时保留核心和待播批次，拒绝推进。</summary>
        public bool IsPaused { get; private set; }
        /// <summary>最近故障或表现降级的诊断说明。</summary>
        public string Diagnostic { get; private set; } = "";
        /// <summary>当前 Runtime 最近发布的不可变快照。</summary>
        public BattleViewSnapshot Snapshot => cachedSnapshot;
        /// <summary>唯一等待确认的表现批次；旧尝试回调不能清空新批次。</summary>
        public BattleEventBatch PendingBatch { get; private set; }
        /// <summary>首次入场冻结的初态；失败重试保持同一输入引用。</summary>
        public BattleInitialSnapshot InitialSnapshot { get; private set; }

        public event Action Changed;

        /// <summary>架构初始化时暂不创建战斗，等待宿主显式绑定端口。</summary>
        protected override void OnInit()
        {
        }

        /// <summary>架构释放时废弃本会话尝试并移除观察者。</summary>
        protected override void OnDeinit()
        {
            Unbind();
            Changed = null;
        }

        /// <summary>释放旧绑定后接纳空间、表现和规划器，重入夺走绑定时停止接管。</summary>
        public void Bind(IBattleSpace value, IBattlePlayback player, IBattleDecisionPlanner decisionPlanner = null,
            BattleEffectRegistry effects = null, IBattleSchedulePolicy schedulePolicy = null)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            if (player == null)
            {
                throw new ArgumentNullException(nameof(player));
            }

            var previousBinding = BindingId;
            Unbind();
            if (BindingId != checked(previousBinding + 1))
            {
                return;
            }

            space = value;
            playback = player;
            this.decisionPlanner = decisionPlanner ?? new DefaultBattleDecisionPlanner();
            this.effects = effects;
            this.schedulePolicy = schedulePolicy;
            Phase = BattleSessionPhase.Ready;
            Diagnostic = "";
            var binding = BindingId;
            try
            {
                // 复用播放器的 Cancel 可能保留暂停标记，绑定时必须主动同步。
                playback.SetPaused(false);
            }
            catch (Exception error)
            {
                if (binding == BindingId)
                {
                    Fail("Bind pause synchronization failed: " + error.Message);
                }

                return;
            }

            if (binding != BindingId)
            {
                return;
            }

            Notify();
        }

        /// <summary>兼容独立战斗入口；准备成功且绑定未改变后才发布 Runtime。</summary>
        public BattleSessionReply Begin(BattleInitialSnapshot initial)
        {
            if (accepting || notificationDepth > 0)
            {
                return Reject("Busy");
            }

            if (space == null || playback == null)
            {
                return Reject("NotReady");
            }

            if (IsPaused)
            {
                return Reject("Paused");
            }

            if (Phase == BattleSessionPhase.Faulted)
            {
                return Reject("Faulted");
            }

            if (runtime != null)
            {
                return Reject("BattleAlreadyActive");
            }

            accepting = true;
            var preparingBinding = BindingId;
            var preparingSpace = space;
            var preparingPlayback = playback;
            try
            {
                BattleRuntime created;
                try
                {
                    created = BattleRuntime.Create(initial, preparingSpace, effects, schedulePolicy);
                }
                catch (Exception error)
                {
                    if (preparingBinding != BindingId)
                    {
                        return Reject("StaleBinding");
                    }

                    Diagnostic = error.Message;
                    Record("PreparationFailed " + error.Message);
                    Notify();
                    return Reject("PreparationFailed: " + error.Message);
                }

                // 空间准备端口允许同步回调；旧准备不能发布到回调中新绑定的会话。
                if (preparingBinding != BindingId || !ReferenceEquals(preparingSpace, space)
                    || !ReferenceEquals(preparingPlayback, playback))
                {
                    return Reject("StaleBinding");
                }

                SessionId = NextSessionId();
                InitialSnapshot = initial;
                runtime = created;
                cachedSnapshot = created.ReadSnapshot();
                lastPresentedBatchId = 0;
                PendingBatch = null;
                Diagnostic = "";
                trace.Clear();
                droppedTraceEntries = 0;
                Record("Begin " + initial.SnapshotId + " " + initial.Opening);
                RefreshPhase();
                Notify();
                return new BattleSessionReply(true);
            }
            finally
            {
                accepting = false;
            }
        }

        /// <summary>由会话分配 ID，再接纳 Run 建立的 Runtime；现场部署只能来自同一冻结目录。</summary>
        public BattleSessionReply Begin(RunState run, string encounterId, BattleInitialSnapshot deployment = null)
        {
            if (accepting || notificationDepth > 0)
            {
                return Reject("Busy");
            }

            if (space == null || playback == null)
            {
                return Reject("NotReady");
            }

            if (IsPaused)
            {
                return Reject("Paused");
            }

            if (runtime != null)
            {
                return Reject("BattleAlreadyActive");
            }

            if (run == null)
            {
                return Reject("RunRequired");
            }

            if (Phase == BattleSessionPhase.Faulted)
            {
                return Reject("Faulted");
            }

            var binding = BindingId;
            var preparingSpace = space;
            var preparingPlayback = playback;
            var sessionId = NextSessionId();
            accepting = true;
            try
            {
                var opened = deployment == null
                    ? run.BeginEncounter(sessionId, encounterId, preparingSpace, effects)
                    : run.BeginEncounter(sessionId, encounterId, deployment, preparingSpace, effects);
                if (binding != BindingId || !ReferenceEquals(preparingSpace, space) || !ReferenceEquals(preparingPlayback, playback))
                {
                    AbandonAttempt(run, opened.Encounter);
                    return Reject("StaleBinding");
                }

                if (!opened.Accepted)
                {
                    return Reject(opened.Reason);
                }

                if (!ReferenceEquals(run.CurrentEncounter, opened.Encounter))
                {
                    return Reject("StaleRunEncounter");
                }

                AdoptRunAttempt(run, opened.Encounter);
                return new BattleSessionReply(true);
            }
            catch (Exception error)
            {
                var prepared = run.CurrentEncounter;
                if (prepared != null && prepared.SessionId == sessionId)
                {
                    AbandonAttempt(run, prepared);
                }

                if (binding != BindingId)
                {
                    return Reject("StaleBinding");
                }

                Diagnostic = error.Message;
                Record("PreparationFailed " + error.Message);
                return Reject("PreparationFailed: " + error.Message);
            }
            finally
            {
                accepting = false;
            }
        }

        /// <summary>发布同一尝试的初态和 Runtime；不再次装配永久来源，也不创建平行战斗。</summary>
        private void AdoptRunAttempt(RunState run, RunEncounter attempt)
        {
            activeRun = run;
            RunEncounter = attempt;
            SessionId = attempt.SessionId;
            InitialSnapshot = attempt.Initial;
            runtime = attempt.Runtime;
            cachedSnapshot = runtime.ReadSnapshot();
            lastPresentedBatchId = 0;
            PendingBatch = null;
            pendingAiPlan = null;
            Diagnostic = "";
            trace.Clear();
            droppedTraceEntries = 0;
            Record("BeginRun " + attempt.RunId + " encounter=" + attempt.EncounterId + " ordinal=" + attempt.EncounterOrdinal);
            RefreshPhase();
            Notify();
        }

        /// <summary>只撤销仍是当前凭证的尝试；通知异常不能阻断会话解绑后的资源释放。</summary>
        private void AbandonAttempt(RunState run, RunEncounter attempt)
        {
            if (run == null || attempt == null || !ReferenceEquals(run.CurrentEncounter, attempt))
            {
                return;
            }

            try
            {
                run.Abandon(attempt);
            }
            catch (Exception error)
            {
                Record("RunAbandon notification: " + error.Message);
            }
        }

        /// <summary>评估同一 Runtime 的意图；核心故障仍需发布唯一诊断批次。</summary>
        public BattleSessionReply Evaluate(long expectedSessionId, BattleActionIntent intent)
        {
            var guard = Guard(expectedSessionId);
            if (guard != null)
            {
                return Reject(guard);
            }

            accepting = true;
            var binding = BindingId;
            var active = runtime;
            try
            {
                var preview = active.Evaluate(intent);
                if (!IsCurrent(expectedSessionId, binding, active))
                {
                    return Reject("StaleSession");
                }

                var fault = active.TakeFaultStep();
                if (fault != null)
                {
                    Present(fault);
                }
                // 普通预览不改状态；即便计数耗尽而没有可发布批次，故障快照也必须更新。
                else if (cachedSnapshot.StateRevision != preview.StateRevision
                    || (preview.RejectCode == BattleRejectCode.BattleFaulted && cachedSnapshot.Phase != BattlePhase.Faulted))
                {
                    CacheSnapshot(active.ReadSnapshot());
                    RefreshPhase();
                    Notify();
                }

                return new BattleSessionReply(preview.IsValid, preview.Message, preview: preview);
            }
            catch (Exception error)
            {
                if (!IsCurrent(expectedSessionId, binding, active))
                {
                    return Reject("StaleSession");
                }

                Fail("Evaluate failed: " + error.Message);
                return Reject(Diagnostic);
            }
            finally
            {
                accepting = false;
            }
        }

        /// <summary>向当前 Runtime 提交意图，再把已发生事实交给表现端；回调不参与数值裁决。</summary>
        public BattleSessionReply Submit(long expectedSessionId, BattleActionIntent intent,
            BattlePresentedMovement presentedMovement = null)
        {
            var guard = Guard(expectedSessionId);
            if (guard != null)
            {
                return Reject(guard);
            }

            accepting = true;
            var binding = BindingId;
            var active = runtime;
            try
            {
                var presented = presentedMovement != null && presentedMovement.Matches(SessionId, cachedSnapshot, intent)
                    ? presentedMovement
                    : null;
                if (presentedMovement != null && presented == null)
                {
                    Record("PresentedMovementMismatch: stale or inconsistent request; normal playback retained");
                }

                var aiPlan = pendingAiPlan;
                pendingAiPlan = null;
                var result = aiPlan != null && ReferenceEquals(aiPlan.Intent, intent)
                    ? DefaultBattleDecisionPlanner.Submit(active, aiPlan)
                    : active.Submit(intent);
                if (!IsCurrent(expectedSessionId, binding, active))
                {
                    return Reject("StaleSession");
                }

                if (result.Accepted)
                {
                    Record("Submit actor=" + intent.ActorId + " token=" + intent.DecisionToken + " command=" + intent.Command
                        + " destination=" + intent.Destination + " target=" + intent.TargetActorId + " ground=" + intent.GroundTarget);
                    Record("Path " + string.Join(" -> ", result.Preview.Path) + " length=" + result.Preview.PathLength
                        + " ep=" + result.Preview.EpCost + " resolve=" + result.Preview.ResolveAt + " ready=" + result.Preview.NextReadyAt);
                    Present(result.Step, presented);
                }
                else
                {
                    Record("SubmitRejected " + result.RejectCode + " " + result.Message);
                    // 拒绝可携带唯一一次 Faulted 诊断事实；不能只更新缓存而丢掉批次。
                    if (result.Step.Batch != null)
                    {
                        Present(result.Step);
                    }
                    else
                    {
                        CacheSnapshot(result.Step.Snapshot);
                        RefreshPhase();
                        Diagnostic = result.Message;
                        Notify();
                    }
                }

                return new BattleSessionReply(result.Accepted, result.Message, result);
            }
            catch (Exception error)
            {
                if (!IsCurrent(expectedSessionId, binding, active))
                {
                    return Reject("StaleSession");
                }

                Fail("Submit failed: " + error.Message);
                return Reject(Diagnostic);
            }
            finally
            {
                accepting = false;
            }
        }

        /// <summary>在无门禁时显式推进核心一次，终局末批次也必须发布后再进入 Ended。</summary>
        public bool Pump(long expectedSessionId)
        {
            if (Guard(expectedSessionId) != null)
            {
                return false;
            }

            var state = cachedSnapshot;
            if (state.Phase != BattlePhase.CanAdvance && !(state.Phase == BattlePhase.Ended && state.LastBatchId > lastPresentedBatchId))
            {
                return false;
            }

            accepting = true;
            var binding = BindingId;
            var active = runtime;
            try
            {
                var step = active.Advance();
                if (!IsCurrent(expectedSessionId, binding, active))
                {
                    return false;
                }

                Present(step);
                return true;
            }
            catch (Exception error)
            {
                if (IsCurrent(expectedSessionId, binding, active))
                {
                    Fail("Advance failed: " + error.Message);
                }

                return false;
            }
            finally
            {
                accepting = false;
            }
        }

        /// <summary>为敌方当前令牌规划一次；上下文仅在规划调用期间有效。</summary>
        public BattleSessionReply PlanAi(long expectedSessionId, IBattlePlanningClock clock = null)
        {
            var guard = Guard(expectedSessionId);
            if (guard != null)
            {
                return Reject(guard);
            }

            var snapshot = cachedSnapshot;
            if (snapshot.Phase != BattlePhase.AwaitDecision || !snapshot.DecisionActorId.HasValue
                || snapshot.GetActor(snapshot.DecisionActorId.Value).Team != BattleTeam.Enemy)
            {
                return Reject("NotEnemyDecision");
            }

            accepting = true;
            var binding = BindingId;
            var active = runtime;
            try
            {
                BattleAiPlan plan;
                var context = new RuntimeBattleDecisionContext(active);
                try
                {
                    plan = decisionPlanner.Plan(context, clock ?? new PlanningClock());
                }
                finally
                {
                    context.Invalidate();
                }

                if (!IsCurrent(expectedSessionId, binding, active))
                {
                    return Reject("StaleSession");
                }

                var fault = active.TakeFaultStep();
                if (fault != null)
                {
                    Present(fault);
                    return Reject(cachedSnapshot.Fault);
                }

                if (plan == null)
                {
                    Fail("AI did not produce a plan");
                    return Reject(Diagnostic);
                }

                Record("AiPlan IsFallback=" + plan.IsFallback + " CandidateCount=" + plan.CandidateCount
                    + " QueryCount=" + plan.QueryCount + " ElapsedMilliseconds="
                    + plan.ElapsedMilliseconds.ToString("R", CultureInfo.InvariantCulture) + " Diagnostic=" + plan.Diagnostic);
                if (plan.Intent == null && plan.Diagnostic != null && plan.Diagnostic.StartsWith("NoLegalAction", StringComparison.Ordinal))
                {
                    Fail(plan.Diagnostic);
                    return Reject(Diagnostic);
                }

                if (plan.Intent == null || plan.Intent.ActorId != snapshot.DecisionActorId
                    || plan.Intent.DecisionToken != snapshot.DecisionToken)
                {
                    Fail("AI did not produce an intent for the current decision: " + plan.Diagnostic);
                    return Reject(Diagnostic);
                }

                pendingAiPlan = plan;
                Diagnostic = plan.Diagnostic;
                return new BattleSessionReply(true, plan.Diagnostic, intent: plan.Intent);
            }
            catch (Exception error)
            {
                if (!IsCurrent(expectedSessionId, binding, active))
                {
                    return Reject("StaleSession");
                }

                var fault = active.TakeFaultStep();
                if (fault != null)
                {
                    Record("AiFailed after core fault: " + error.Message);
                    Present(fault);
                }
                else
                {
                    Fail("AI failed: " + error.Message);
                }

                return Reject(Diagnostic);
            }
            finally
            {
                accepting = false;
            }
        }

        /// <summary>只接受失败终局；独立路径重建初态，Run 路径交由原 Run 重试并接纳同一 Runtime。</summary>
        public BattleSessionReply Retry(long expectedSessionId)
        {
            if (expectedSessionId != SessionId || runtime == null)
            {
                return Reject("StaleSession");
            }

            if (IsPaused || accepting || notificationDepth > 0 || PendingBatch != null)
            {
                return Reject("Busy");
            }

            var state = cachedSnapshot;
            if (state.Phase != BattlePhase.Ended || state.Result == null || state.Result.Outcome != BattleOutcome.Defeat)
            {
                return Reject("RetryRequiresDefeat");
            }

            if (activeRun != null)
            {
                return RetryRun(expectedSessionId);
            }

            var original = InitialSnapshot;
            // 先使会话失效，防止同步或延迟完成回调消费下一场批次。
            SessionId = NextSessionId();
            PendingBatch = null;
            runtime = null;
            cachedSnapshot = null;
            pendingAiPlan = null;
            Record("PlaybackCancel reason=Retry");
            var binding = BindingId;
            accepting = true;
            try
            {
                playback.Cancel();
            }
            catch (Exception error)
            {
                if (binding != BindingId)
                {
                    return Reject("StaleBinding");
                }

                Fail("Cancel failed: " + error.Message);
                return Reject(Diagnostic);
            }
            finally
            {
                accepting = false;
            }

            if (binding != BindingId)
            {
                return Reject("StaleBinding");
            }

            Phase = BattleSessionPhase.Ready;
            return Begin(original);
        }

        /// <summary>失败后保留原冻结输入；取消旧播放，再接纳 Run.Retry 返回的新凭证和同一 Runtime。</summary>
        private BattleSessionReply RetryRun(long expectedSessionId)
        {
            var run = activeRun;
            var previous = RunEncounter;
            var binding = BindingId;
            var retrySessionId = 0L;
            accepting = true;
            try
            {
                if (run.EncounterPhase == RunEncounterPhase.Active)
                {
                    var failed = run.ReportFailure(previous, cachedSnapshot.Result);
                    if (!failed.Accepted)
                    {
                        return Reject(failed.Reason);
                    }
                }

                if (!IsRunAttemptCurrent(expectedSessionId, binding, run, previous))
                {
                    return Reject("StaleSession");
                }

                playback.Cancel();
                if (!IsRunAttemptCurrent(expectedSessionId, binding, run, previous))
                {
                    return Reject("StaleSession");
                }

                retrySessionId = NextSessionId();
                var retry = run.Retry(previous, retrySessionId);
                if (!IsRunAttemptCurrent(expectedSessionId, binding, run, previous))
                {
                    AbandonAttempt(run, retry.Encounter);
                    return Reject("StaleSession");
                }

                if (!retry.Accepted)
                {
                    return Reject(retry.Reason);
                }

                if (!ReferenceEquals(run.CurrentEncounter, retry.Encounter))
                {
                    return Reject("StaleRunEncounter");
                }

                AdoptRunAttempt(run, retry.Encounter);
                return new BattleSessionReply(true);
            }
            catch (Exception error)
            {
                var prepared = run.CurrentEncounter;
                if (prepared != null && prepared.SessionId == retrySessionId)
                {
                    AbandonAttempt(run, prepared);
                }

                if (binding != BindingId)
                {
                    return Reject("StaleBinding");
                }

                Fail("Run retry failed: " + error.Message);
                return Reject(Diagnostic);
            }
            finally
            {
                accepting = false;
            }
        }

        /// <summary>空间、取消与 Run 通知均可同步重入，返回后必须仍持有原会话和尝试。</summary>
        private bool IsRunAttemptCurrent(long sessionId, long binding, RunState run, RunEncounter attempt)
        {
            return sessionId == SessionId && binding == BindingId && ReferenceEquals(activeRun, run)
                && ReferenceEquals(RunEncounter, attempt);
        }

        /// <summary>只结束精确当前会话，不把已观察到的胜利自动写入 Party 或 Run。</summary>
        public bool End(long expectedSessionId)
        {
            if (expectedSessionId != SessionId || runtime == null || accepting || notificationDepth > 0)
            {
                return false;
            }

            Unbind();
            return true;
        }

        /// <summary>先使旧身份失效，再废弃精确 Run 尝试并取消播放，重绑通知优先保留新绑定。</summary>
        public void Unbind()
        {
            SessionId = NextSessionId();
            BindingId = checked(BindingId + 1);
            var binding = BindingId;
            var previous = playback;
            var previousRun = activeRun;
            var previousEncounter = RunEncounter;
            activeRun = null;
            RunEncounter = null;
            space = null;
            playback = null;
            runtime = null;
            decisionPlanner = null;
            effects = null;
            schedulePolicy = null;
            cachedSnapshot = null;
            InitialSnapshot = null;
            pendingAiPlan = null;
            PendingBatch = null;
            accepting = false;
            IsPaused = false;
            Phase = BattleSessionPhase.Unbound;
            AbandonAttempt(previousRun, previousEncounter);
            if (binding != BindingId)
            {
                return;
            }

            if (previous != null)
            {
                Record("PlaybackCancel reason=Unbind");
            }

            try
            {
                previous?.Cancel();
            }
            catch (Exception error)
            {
                if (binding != BindingId)
                {
                    return;
                }

                Diagnostic = "Unbind cancellation: " + error.Message;
                Record("Fault " + Diagnostic);
            }

            if (binding == BindingId)
            {
                Notify();
            }
        }

        /// <summary>把暂停状态同步到精确当前绑定，表现回调重绑后停止旧状态发布。</summary>
        public bool SetPaused(long expectedBindingId, bool paused)
        {
            if (expectedBindingId != BindingId || playback == null)
            {
                return false;
            }

            if (IsPaused == paused)
            {
                return true;
            }

            try
            {
                playback.SetPaused(paused);
            }
            catch (Exception error)
            {
                if (expectedBindingId == BindingId)
                {
                    Fail("Pause synchronization failed: " + error.Message);
                }

                return false;
            }

            if (expectedBindingId != BindingId)
            {
                return false;
            }

            IsPaused = paused;
            Notify();
            return true;
        }

        /// <summary>按原兼容顺序拒绝过期、未就绪、暂停、故障或门禁中的输入。</summary>
        private string Guard(long expectedSessionId)
        {
            if (expectedSessionId != SessionId)
            {
                return "StaleSession";
            }

            if (space == null || playback == null || runtime == null)
            {
                return "NotReady";
            }

            if (IsPaused)
            {
                return "Paused";
            }

            if (accepting || notificationDepth > 0 || PendingBatch != null)
            {
                return "Busy";
            }

            if (Phase == BattleSessionPhase.Faulted)
            {
                return "Faulted";
            }

            return null;
        }

        /// <summary>外部调用返回后复核会话、绑定和 Runtime 身份。</summary>
        private bool IsCurrent(long session, long binding, BattleRuntime active)
        {
            return session == SessionId && binding == BindingId && ReferenceEquals(active, runtime);
        }

        /// <summary>先缓存核心快照与批次，再调用表现端；同步完成只解除门禁，不递归推进。</summary>
        private void Present(BattleStep step, BattlePresentedMovement presented = null)
        {
            CacheSnapshot(step.Snapshot);
            if (step.Batch == null)
            {
                RefreshPhase();
                Notify();
                return;
            }

            if (step.Batch.BatchId <= lastPresentedBatchId)
            {
                return;
            }

            var session = SessionId;
            var binding = BindingId;
            var batch = step.Batch;
            lastPresentedBatchId = batch.BatchId;
            Record("Batch " + batch.BatchId + " action=" + batch.ActionId + " at=" + batch.At);
            foreach (var fact in batch.Events)
            {
                Record("Event " + fact.Sequence + " " + fact.Kind + " actor=" + fact.ActorId + " target=" + fact.TargetActorId
                    + " amount=" + fact.Amount + " hp=" + fact.Before?.Hp + "->" + fact.After?.Hp + " " + fact.Diagnostic);
            }

            PendingBatch = batch;
            RefreshPhase();
            Notify();
            // 观察者允许主动解绑；不得把这一代的批次交给观察过程中换入的播放器。
            if (session != SessionId || binding != BindingId || PendingBatch != batch || playback == null)
            {
                return;
            }

            try
            {
                var player = playback;
                if (player is IBattlePresentedMovementPlayback positioned)
                {
                    positioned.BindPresentedMovement(BattleMovementReceipt.Bind(session, presented, batch));
                }

                if (session != SessionId || binding != BindingId || PendingBatch != batch)
                {
                    return;
                }

                player.Play(session, batch, status => Complete(session, binding, batch.BatchId, status));
            }
            catch (Exception error)
            {
                if (session == SessionId && binding == BindingId)
                {
                    Fail("Playback failed: " + error.Message);
                }
            }
        }

        /// <summary>只消费与当前尝试、绑定和批次完全一致的完成通知。</summary>
        private void Complete(long session, long binding, long batchId, BattlePlaybackStatus status)
        {
            if (session != SessionId || binding != BindingId || PendingBatch == null || PendingBatch.BatchId != batchId)
            {
                return;
            }

            PendingBatch = null;
            Record("PlaybackComplete batch=" + batchId + " status=" + status);
            if (status == BattlePlaybackStatus.Faulted)
            {
                Fail("Presentation Faulted: batch " + batchId);
                return;
            }

            if (status != BattlePlaybackStatus.Completed)
            {
                Diagnostic = "Presentation " + status + ": batch " + batchId;
            }

            RefreshPhase();
            Notify();
        // 完成回调只解除门禁；即使同步完成也不能递归推进到下一阶段。
        }

        /// <summary>同修订和阶段复用快照引用；核心故障另记诊断。</summary>
        private void CacheSnapshot(BattleViewSnapshot snapshot)
        {
            // 核心快照不可变；相同修订保留同一对象，UI 每帧读取不再分配集合。
            if (cachedSnapshot != null && cachedSnapshot.StateRevision == snapshot.StateRevision && cachedSnapshot.Phase == snapshot.Phase)
            {
                return;
            }

            cachedSnapshot = snapshot;
            if (snapshot.Phase == BattlePhase.Faulted)
            {
                Record("CoreFault " + snapshot.Fault);
            }
        }

        /// <summary>以核心终局、故障与待播批次推导当前会话阶段。</summary>
        private void RefreshPhase()
        {
            if (runtime == null)
            {
                Phase = space == null ? BattleSessionPhase.Unbound : BattleSessionPhase.Ready;
                return;
            }

            var snapshot = cachedSnapshot;
            if (snapshot.Phase == BattlePhase.Faulted)
            {
                Phase = BattleSessionPhase.Faulted;
                Diagnostic = snapshot.Fault;
            }
            else if (PendingBatch != null)
            {
                Phase = BattleSessionPhase.Playing;
            }
            else
            {
                Phase = snapshot.Phase == BattlePhase.Ended ? BattleSessionPhase.Ended : BattleSessionPhase.Active;
            }
        }

        /// <summary>进入会话故障并取消当前表现，不改写核心事实或持久资源。</summary>
        private void Fail(string message)
        {
            var binding = BindingId;
            PendingBatch = null;
            pendingAiPlan = null;
            Diagnostic = cachedSnapshot?.Phase == BattlePhase.Faulted ? message + "; core: " + cachedSnapshot.Fault : message;
            Phase = BattleSessionPhase.Faulted;
            Record("Fault " + message);
            try
            {
                playback?.Cancel();
            }
            catch (Exception error)
            {
                if (binding != BindingId)
                {
                    return;
                }

                Diagnostic += "; cancellation failed: " + error.Message;
                Record("Fault cancellation failed: " + error.Message);
            }

            if (binding == BindingId)
            {
                Notify();
            }
        }

        /// <summary>分配进程内唯一的单调会话编号。</summary>
        private static long NextSessionId()
        {
            return Interlocked.Increment(ref nextSessionId);
        }

        /// <summary>默认 AI 规划计时器，每次规划独立计量毫秒。</summary>
        private sealed class PlanningClock : IBattlePlanningClock
        {
            /// <summary>规划开始时启动的单调时钟。</summary>
            private readonly Stopwatch watch = Stopwatch.StartNew();
            /// <summary>自本次规划开始经过的毫秒。</summary>
            public double ElapsedMilliseconds => watch.Elapsed.TotalMilliseconds;
        }

        /// <summary>构造不携带核心提交结果的拒绝回执。</summary>
        private static BattleSessionReply Reject(string reason)
        {
            return new BattleSessionReply(false, reason);
        }

        /// <summary>附加会话与绑定身份，超容量时先移除最旧条目。</summary>
        private void Record(string message)
        {
            if (trace.Count == MaxTraceEntries)
            {
                trace.Dequeue();
                droppedTraceEntries++;
            }

            trace.Enqueue("session=" + SessionId + " binding=" + BindingId + " " + message);
        }

        /// <summary>导出冻结初态与有限诊断轨迹，供定位问题，不声明可确定性重放。</summary>
        public string ExportDiagnostics()
        {
            var text = new StringBuilder();
            text.AppendLine("ATFramework diagnostics v0.1; authority queries are diagnostic data, not deterministic replay.");
            text.AppendLine("TraceCapacity=" + MaxTraceEntries + " Retained=" + trace.Count + " Dropped=" + droppedTraceEntries);
            if (InitialSnapshot != null)
            {
                text.AppendLine("Initial " + InitialSnapshot.SnapshotId + " " + InitialSnapshot.Opening + " at=" + InitialSnapshot.At);
                foreach (var actor in InitialSnapshot.Actors)
                {
                    text.AppendLine("Actor " + actor.ActorId + " pos=" + actor.Position + " facing=" + actor.Facing
                        + " hp=" + actor.Hp + " ep=" + actor.Ep + " ready=" + actor.ReadyAt);
                }
            }

            foreach (var entry in trace)
            {
                text.AppendLine(entry);
            }

            text.AppendLine("Phase=" + Phase + " Diagnostic=" + Diagnostic);
            return text.ToString();
        }

        /// <summary>逐个同步通知并隔离观察者异常，通知深度门禁始终在 finally 释放。</summary>
        private void Notify()
        {
            var observers = Changed;
            if (observers == null)
            {
                return;
            }

            notificationDepth++;
            try
            {
                foreach (Action observer in observers.GetInvocationList())
                {
                    try
                    {
                        observer();
                    }
                    catch (Exception error)
                    {
                        var diagnostic = "Observer failed: " + error.Message;
                        if (Phase != BattleSessionPhase.Faulted)
                        {
                            Diagnostic = diagnostic;
                        }

                        Record(diagnostic);
                    }
                }
            }
            finally
            {
                notificationDepth--;
            }
        }
    }
}
