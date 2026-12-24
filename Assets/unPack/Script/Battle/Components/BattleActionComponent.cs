using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{

    /// <summary>
    /// 组织行动从验证、路径和 AT 计算到提交的业务顺序，供普通预览、AI 与正式提交共用。
    /// 具体角色、状态和结果写入委托各领域组件；本组件不保存上一次规划或事务上下文。
    /// </summary>
    internal sealed class BattleActionComponent : IBattleWorldComponent
    {
        /// <summary>
        /// 按固定优先级验证当前行动，并基于移动后的施法者视图计算路径代价、落地与下次就绪 AT。
        /// 拒绝顺序为阶段→命令结构→决策角色→令牌→点→能力及目标输入→授权与 EP→路径及占位→瞄准。
        /// 普通非法输入返回首个拒绝码；决策事实损坏、空间契约错误、数值溢出或处理器异常继续抛出，
        /// 由 World 的预览／提交边界决定如何记录故障。此方法不修改战斗事实。
        /// </summary>
        /// <param name="context">绑定当前修订的读取视角；提交时也可传入候选执行上下文。</param>
        /// <param name="intent">待验证输入；为空时按 InvalidCommand 拒绝。</param>
        /// <returns>包含合法性、移动、费用与排程的计划，或保留首个拒绝原因的计划；不调用效果处理器。</returns>
        internal BattleActionPlan BuildPlan(BattleReadContext context, BattleActionIntent intent)
        {
            var plan = new BattleActionPlan
            {
                Intent = intent
            };
            // 先判战斗阶段，再判输入和决策身份；多项同时非法时仍保持既有拒绝优先级。
            BattleRejectCode rejection;
            if (context.Phase == BattlePhase.Ended)
            {
                rejection = BattleRejectCode.BattleEnded;
            }
            else if (context.Phase == BattlePhase.Faulted)
            {
                rejection = BattleRejectCode.BattleFaulted;
            }
            else if (context.Phase != BattlePhase.AwaitDecision)
            {
                rejection = BattleRejectCode.NotAwaitingDecision;
            }
            else if (intent == null
                || !Enum.IsDefined(typeof(BattleCommandKind), intent.Command)
                || intent.Command == BattleCommandKind.EndWindow
                || !BattleContentValidator.ValidId(intent.AbilityId))
            {
                rejection = BattleRejectCode.InvalidCommand;
            }
            else if (context.DecisionWindow != null
                ? !context.DecisionWindow.AllowsActor(intent.ActorId)
                    || (context.DecisionWindow.CommitMode == BattleWindowCommitMode.CollectBatch
                        && context.DecisionWindow.HasSubmitted(intent.ActorId))
                : intent.ActorId != context.DecisionActorId)
            {
                rejection = BattleRejectCode.WrongActor;
            }
            else if (intent.DecisionToken != context.DecisionToken)
            {
                rejection = BattleRejectCode.StaleDecisionToken;
            }
            else
            {
                rejection = BattleRejectCode.None;
            }

            if (rejection != BattleRejectCode.None)
            {
                return Rejected(context, plan, rejection);
            }

            // 决策身份成立后才读取角色并查能力，避免非法输入触发下游空间与效果查询。
            var actor = context.Actor(intent.ActorId);
            plan.ActorId = actor.ActorId;
            if (!actor.IsAlive || actor.CastingActionId.HasValue)
            {
                throw new InvalidOperationException("决策角色状态损坏");
            }

            var destination = intent.Destination ?? actor.Position;
            if (!destination.IsFinite || (intent.GroundTarget.HasValue && !intent.GroundTarget.Value.IsFinite))
            {
                return Rejected(context, plan, BattleRejectCode.InvalidPoint);
            }

            BattleAbilityDefinition ability = null;
            foreach (var candidate in context.Initial.Definition.Abilities)
            {
                if (candidate.AbilityId == intent.AbilityId)
                {
                    ability = candidate;
                    break;
                }
            }

            if (ability == null)
            {
                return Rejected(context, plan, BattleRejectCode.SkillUnavailable);
            }

            plan.Ability = ability;
            var targeting = context.Get<BattleTargetingComponent>();
            rejection = targeting.ValidateInput(context, actor, ability.Targeting, intent);
            if (rejection != BattleRejectCode.None)
            {
                return Rejected(context, plan, rejection);
            }

            var abilityGranted = false;
            foreach (var id in actor.Abilities)
            {
                if (id == ability.AbilityId)
                {
                    abilityGranted = true;
                }
            }

            if (!abilityGranted)
            {
                return Rejected(context, plan, BattleRejectCode.SkillUnavailable);
            }

            if (actor.Ep < ability.EpCost)
            {
                return Rejected(context, plan, BattleRejectCode.InsufficientEp);
            }

            // 先验证目的地及完整路径，再计算米数、占位和从新位置发起的瞄准。
            if (!context.Space.IsPointWalkable(destination, actor.Definition.Radius))
            {
                return Rejected(context, plan, BattleRejectCode.UnwalkablePoint);
            }

            IReadOnlyList<BattlePoint> path;
            if (destination == actor.Position)
            {
                path = Frozen.Copy(new[] { actor.Position });
            }
            else
            {
                var pathResult = context.Space.FindPath(actor.Position, destination, actor.Definition.Radius);
                if (pathResult == null)
                {
                    throw new InvalidOperationException("空间返回空路径对象");
                }

                if (pathResult.Status != BattlePathStatus.Complete)
                {
                    return Rejected(context, plan, BattleRejectCode.IncompletePath);
                }

                path = pathResult.Points;
            }

            if (path.Count == 0 || path[0] != actor.Position || path[path.Count - 1] != destination)
            {
                return Rejected(context, plan, BattleRejectCode.InvalidPath);
            }

            foreach (var point in path)
            {
                if (!point.IsFinite)
                {
                    throw new InvalidOperationException("空间返回非有限路径点");
                }
            }

            if (!context.Space.IsPathWalkable(path, actor.Definition.Radius))
            {
                return Rejected(context, plan, BattleRejectCode.InvalidPath);
            }

            var pathLengthMetres = BattleMath.PathLength(path);
            if (pathLengthMetres > actor.Attributes.MovementBudget)
            {
                return Rejected(context, plan, BattleRejectCode.MovementBudgetExceeded);
            }

            if (targeting.DestinationOccupied(context, actor.ActorId, destination, actor.Definition.Radius))
            {
                return Rejected(context, plan, BattleRejectCode.DestinationOccupied);
            }

            rejection = targeting.ValidateAim(context, actor, ability.Targeting, intent, destination);
            if (rejection != BattleRejectCode.None)
            {
                return Rejected(context, plan, rejection);
            }

            var schedulePreview = context.SchedulePolicy.PreviewAction(
                new BattleScheduleReadContextAdapter(context),
                actor,
                ability,
                pathLengthMetres
            );
            plan.SchedulePreview = schedulePreview;
            plan.Preview = new BattlePreview(
                BattleRejectCode.None,
                context.Revision,
                destination,
                path,
                pathLengthMetres,
                schedulePreview.MovementCost,
                ability.EpCost,
                schedulePreview.ResolveTick,
                schedulePreview.NextReadyTick,
                scheduleCost: schedulePreview.ScheduleCost
            );
            return plan;
        }

        /// <summary>
        /// 在已通过合法性校验的候选中展开直接效果，保留原有移动后、扣费后来源投影及伤害字段含义。
        /// 延迟能力必须传入额外副本；这里的计算、缓存或随机消耗不得进入正式起手候选。
        /// </summary>
        internal void ResolvePlannedEffects(BattleReadContext context, BattleActionPlan plan)
        {
            plan.Effects = context.Get<BattleEffectComponent>().ResolveAbility(
                context,
                plan.ActorId,
                plan.Ability,
                plan.Preview.Destination,
                plan.Intent.TargetActorId,
                plan.Intent.GroundTarget,
                context.Actor(plan.ActorId).Ep - plan.Ability.EpCost
            );
            var hits = context.Get<BattleResolutionComponent>().DamagePreviews(context, plan.Effects);
            plan.Preview = new BattlePreview(plan.Preview, hits, plan.Effects);
        }

        /// <summary>
        /// 在已有计划上写入当前修订和首个拒绝码，统一结束规划，不消耗当前决策。
        /// </summary>
        private static BattleActionPlan Rejected(
            BattleReadContext context,
            BattleActionPlan plan,
            BattleRejectCode code
        )
        {
            plan.Preview = new BattlePreview(code, context.Revision);
            return plan;
        }

        /// <summary>
        /// 把本事务中已验证的计划落地：分配行动 ID、消费决策，再依序移动、扣 EP、转向和记录行动开始。
        /// 延迟能力建立吟唱与完成条目；立即能力应用已计算效果。最后检查胜负，并为仍存活角色排程。
        /// 所有写入、快照和序号都留在候选数据中，返回结果后由 World 决定接纳，异常时整笔丢弃。
        /// </summary>
        /// <param name="context">当前尚未接纳的候选事务。</param>
        /// <param name="plan">同一修订与决策令牌下 BuildPlan 返回的合法计划。</param>
        /// <exception cref="InvalidOperationException">计划修订或决策令牌已经失效。</exception>
        internal SubmitResult Commit(BattleExecutionContext context, BattleActionPlan plan)
        {
            if (plan.Preview.StateRevision != context.Revision || plan.Intent.DecisionToken != context.DecisionToken)
            {
                throw new InvalidOperationException("行动计划已离开所属事务修订");
            }

            context.Data.ActionId = checked(context.Data.ActionId + 1);
            var actionId = context.Data.ActionId;
            var actorId = plan.ActorId;
            var intent = plan.Intent;
            var ability = plan.Ability;
            var events = new List<BattleEvent>();

            // 消耗当前窗口令牌后才写角色事实，行动中的事件顺序与 Before／After 捕获点不能交换。
            context.Data.DecisionWindow = null;
            context.Data.DecisionActorId = null;
            context.Data.DecisionToken = null;
            context.Data.Phase = BattlePhase.CanAdvance;
            var actors = context.Get<BattleActorComponent>();
            actors.Move(context, actorId, plan.Preview, ability.AbilityId, events);
            actors.SpendEp(context, actorId, ability.EpCost, ability.AbilityId, events);
            actors.FaceInput(context, actorId, intent.TargetActorId, intent.GroundTarget);
            events.Add(
                context.Event(
                    new BattleActionPayload(
                        BattleEventKind.ActionStarted,
                        actorId,
                        ability.AbilityId,
                        null,
                        context.Actor(actorId),
                        intent.TargetActorId,
                        intent.GroundTarget
                    )
                )
            );
            var scheduleContext = new BattleScheduleExecutionContextAdapter(context, events);

            // 延迟能力只保存输入并按双轨（刻度或信号）排程；立即能力消费本次计划计算好的效果。
            if (ability.Timing.IsDelayed)
            {
                if (ability.Timing.Cast.Mode == BattleDurationMode.LifecycleSignal)
                {
                    actors.StartSignalCast(
                        context,
                        actorId,
                        actionId,
                        ability,
                        intent,
                        ability.Timing.Cast.SignalKind,
                        ability.Timing.Cast.Amount,
                        events
                    );
                }
                else
                {
                    var resolveTick = plan.Preview.ResolveAt ?? context.At;
                    actors.StartCast(context, actorId, actionId, ability, intent, resolveTick, events);
                    scheduleContext.ScheduleCastComplete(actorId, actionId, resolveTick, sortKey: 0);
                }
            }
            else
            {
                context.Get<BattleResolutionComponent>().ApplyOutcomes(
                    context,
                    actorId,
                    ability.AbilityId,
                    plan.Effects,
                    events
                );
            }

            if (!context.Get<BattleResolutionComponent>().CheckVictory(context, events))
            {
                context.SchedulePolicy.OnActionCommitted(
                    scheduleContext,
                    actorId,
                    ability,
                    actionId,
                    plan.Preview.PathLength,
                    plan.SchedulePreview
                );
            }

            // 返回最终快照和事实也属于事务的一部分；构造成功之后 World 才接纳候选。
            context.Data.Revision = checked(context.Data.Revision + 1);
            return new SubmitResult(
                true,
                BattleRejectCode.None,
                plan.Preview,
                context.Step(context.Publish(actionId, events)),
                actionId
            );
        }

        /// <summary>
        /// 校验并执行模式 B 持续窗口下的显式 EndWindow 控制意图；
        /// 关闭当前窗口并委托策略广播 TurnEnd / PhaseEnd 等边界信号。
        /// </summary>
        internal SubmitResult CommitEndWindow(BattleExecutionContext context, BattleActionIntent intent)
        {
            BattleRejectCode rejection;
            if (context.Phase == BattlePhase.Ended)
            {
                rejection = BattleRejectCode.BattleEnded;
            }
            else if (context.Phase == BattlePhase.Faulted)
            {
                rejection = BattleRejectCode.BattleFaulted;
            }
            else if (context.Phase != BattlePhase.AwaitDecision || context.DecisionWindow == null)
            {
                rejection = BattleRejectCode.NotAwaitingDecision;
            }
            else if (!context.DecisionWindow.AllowEndWindow)
            {
                rejection = BattleRejectCode.InvalidCommand;
            }
            else if (!context.DecisionWindow.AllowsActor(intent.ActorId))
            {
                rejection = BattleRejectCode.WrongActor;
            }
            else if (intent.DecisionToken != context.DecisionToken)
            {
                rejection = BattleRejectCode.StaleDecisionToken;
            }
            else
            {
                rejection = BattleRejectCode.None;
            }

            if (rejection != BattleRejectCode.None)
            {
                var rejected = new BattlePreview(rejection, context.Revision);
                return new SubmitResult(false, rejection, rejected, context.Step());
            }

            var events = new List<BattleEvent>();
            context.Data.DecisionWindow = null;
            context.Data.DecisionActorId = null;
            context.Data.DecisionToken = null;
            context.Data.Phase = BattlePhase.CanAdvance;
            context.SchedulePolicy.OnWindowEnded(
                new BattleScheduleExecutionContextAdapter(context, events),
                intent.ActorId
            );
            context.Get<BattleResolutionComponent>().CheckVictory(context, events);
            context.Data.Revision = checked(context.Data.Revision + 1);
            var preview = new BattlePreview(BattleRejectCode.None, context.Revision);
            return new SubmitResult(true, BattleRejectCode.None, preview, context.Step(context.Publish(null, events)));
        }

        /// <summary>
        /// 模式 C（CollectBatch）收集阶段：仅把校验合法的意图交给策略暂存，不产生位移、扣费或伤害；
        /// 全员交齐后由策略关闭窗口并将排序后的 BatchAction 条目排入时间轴。
        /// </summary>
        internal SubmitResult CommitBatchCollection(BattleExecutionContext context, BattleActionPlan plan)
        {
            if (plan.Preview.StateRevision != context.Revision || plan.Intent.DecisionToken != context.DecisionToken)
            {
                throw new InvalidOperationException("行动计划已离开所属事务修订");
            }

            var events = new List<BattleEvent>();
            context.SchedulePolicy.OnBatchIntentCollected(
                new BattleScheduleExecutionContextAdapter(context, events),
                plan.Intent,
                plan.Ability
            );
            context.Data.Revision = checked(context.Data.Revision + 1);
            return new SubmitResult(true, BattleRejectCode.None, plan.Preview, context.Step(context.Publish(null, events)));
        }

        /// <summary>
        /// 执行模式 C（CollectBatch）排入有序轴的单条行动：
        /// 弹出时按当前实时战场重新校验存活、EP、路径与目标；先手击杀或目标失效时优雅跳过，不触发故障。
        /// </summary>
        internal long? ExecuteBatchAction(
            BattleExecutionContext context,
            long batchIntentId,
            List<BattleEvent> events
        )
        {
            if (!context.Data.PendingBatchIntents.TryGetValue(batchIntentId, out var pending))
            {
                return null;
            }

            context.Data.PendingBatchIntents.Remove(batchIntentId);
            if (!context.Data.ActorsById.TryGetValue(pending.ActorId, out var actorState) || !actorState.Alive)
            {
                return null;
            }

            var actor = context.Actor(pending.ActorId);
            var ability = pending.Ability;
            var intent = pending.Intent;
            if (actor.Ep < ability.EpCost)
            {
                return null;
            }

            var destination = intent.Destination ?? actor.Position;
            var targeting = context.Get<BattleTargetingComponent>();
            if (!destination.IsFinite
                || !context.Space.IsPointWalkable(destination, actor.Definition.Radius))
            {
                return null;
            }

            IReadOnlyList<BattlePoint> path;
            if (destination == actor.Position)
            {
                path = Frozen.Copy(new[] { actor.Position });
            }
            else
            {
                var pathResult = context.Space.FindPath(actor.Position, destination, actor.Definition.Radius);
                if (pathResult == null || pathResult.Status != BattlePathStatus.Complete
                    || !context.Space.IsPathWalkable(pathResult.Points, actor.Definition.Radius))
                {
                    return null;
                }

                path = pathResult.Points;
            }

            var pathLength = BattleMath.PathLength(path);
            if (pathLength > actor.Attributes.MovementBudget
                || targeting.DestinationOccupied(context, actor.ActorId, destination, actor.Definition.Radius)
                || targeting.ValidateAim(context, actor, ability.Targeting, intent, destination) != BattleRejectCode.None)
            {
                return null;
            }

            context.Random = context.Data.Random.ReserveContext();
            context.Data.ActionId = checked(context.Data.ActionId + 1);
            var actionId = context.Data.ActionId;
            context.Work = new BattleWorkBudget("batch-action:" + actionId, context.Initial.Definition.Version);

            var movePreview = new BattlePreview(
                BattleRejectCode.None,
                context.Revision,
                destination,
                path,
                pathLength,
                0,
                ability.EpCost
            );
            var actors = context.Get<BattleActorComponent>();
            actors.Move(context, pending.ActorId, movePreview, ability.AbilityId, events);
            actors.SpendEp(context, pending.ActorId, ability.EpCost, ability.AbilityId, events);
            actors.FaceInput(context, pending.ActorId, intent.TargetActorId, intent.GroundTarget);
            events.Add(
                context.Event(
                    new BattleActionPayload(
                        BattleEventKind.ActionStarted,
                        pending.ActorId,
                        ability.AbilityId,
                        null,
                        context.Actor(pending.ActorId),
                        intent.TargetActorId,
                        intent.GroundTarget
                    )
                )
            );

            var outcomes = context.Get<BattleEffectComponent>().ResolveAbility(
                context,
                pending.ActorId,
                ability,
                destination,
                intent.TargetActorId,
                intent.GroundTarget,
                context.Actor(pending.ActorId).Ep
            );
            context.Get<BattleResolutionComponent>().ApplyOutcomes(
                context,
                pending.ActorId,
                ability.AbilityId,
                outcomes,
                events
            );

            if (!context.Get<BattleResolutionComponent>().CheckVictory(context, events))
            {
                context.Get<BattleTimelineComponent>().EmitSignal(
                    context,
                    new BattleLifecycleSignal(BattleLifecycleSignalKind.TurnEnd, actorId: pending.ActorId),
                    events
                );
            }

            return actionId;
        }

        /// <summary>
        /// 在有效 CastComplete 条目的 AT，依据当前角色、目标位置和 EP 重新选择目标并计算效果。
        /// 先记录吟唱完成，再落地结果；单体目标已死亡、离开射程或被视线遮挡时可正常完成但没有命中。
        /// 本方法不再次扣 EP，也不重新安排恢复排程，胜负检查由时间轴组件接着完成。
        /// </summary>
        /// <param name="context">当前推进事务；有效条目已经确认施法者存活且吟唱身份匹配。</param>
        /// <param name="actorId">持有本次待落地吟唱的角色 ID。</param>
        /// <param name="events">本次时间轴步骤的有序事实列表。</param>
        /// <returns>原始行动 ID，用于关联本次完成批次。</returns>
        internal long CompleteCast(BattleExecutionContext context, int actorId, List<BattleEvent> events)
        {
            var actors = context.Get<BattleActorComponent>();
            var pendingCast = actors.PendingCast(context, actorId);
            var actor = context.Actor(actorId);
            context.Random = pendingCast.Random.Clone();
            context.Work = new BattleWorkBudget("action:" + pendingCast.ActionId, context.Initial.Definition.Version);
            // 只锁定能力与输入 ID，落地时用当前事务重新选择目标和计算结果。
            var outcomes = context.Get<BattleEffectComponent>().ResolveAbility(
                context,
                actorId,
                pendingCast.Ability,
                actor.Position,
                pendingCast.TargetActorId,
                pendingCast.GroundTarget,
                actor.Ep
            );
            FinishCast(context, actorId, pendingCast.Ability.AbilityId, outcomes, events);
            return pendingCast.ActionId;
        }

        /// <summary>
        /// 在独立估计副本中落地观察时已经计算的效果；只把时间移到预计落地 AT，不消费其间时间轴。
        /// 正式完成仍经 CompleteCast 读取届时输入；估计异常由 World 标为不可用，不撤销合法起手。
        /// </summary>
        internal BattleStep EstimateCast(BattleExecutionContext context, BattleActionPlan plan)
        {
            var pendingCast = context.Get<BattleActorComponent>().PendingCast(context, plan.ActorId);
            if (plan.Preview.ResolveAt.HasValue)
            {
                context.Data.At = plan.Preview.ResolveAt.Value;
            }

            var events = new List<BattleEvent>();
            FinishCast(context, plan.ActorId, pendingCast.Ability.AbilityId, plan.Effects, events);
            context.Get<BattleResolutionComponent>().CheckVictory(context, events);
            context.Data.Revision = checked(context.Data.Revision + 1);
            return context.Step(context.Publish(pendingCast.ActionId, events));
        }

        /// <summary>
        /// 统一吟唱完成与条件估计的落地顺序：清除吟唱、记录完成事实，再调用当前结算执行器。
        /// 新增效果、死亡与反应只要接入该执行器，即进入候选最终快照和同一有序事实列表。
        /// </summary>
        private static void FinishCast(
            BattleExecutionContext context,
            int actorId,
            string abilityId,
            List<BattleEffectOutcome> outcomes,
            List<BattleEvent> events
        )
        {
            context.Get<BattleActorComponent>().CompleteCast(context, actorId, events);
            context.Get<BattleResolutionComponent>().ApplyOutcomes(
                context,
                actorId,
                abilityId,
                outcomes,
                events
            );
        }
    }
}
