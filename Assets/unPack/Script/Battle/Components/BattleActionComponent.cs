using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 保存一次行动规划的输入、选定能力和计算结果，供预览返回或同修订事务立即提交。
    /// 只携带 ActorId、冻结定义及快照化结果，不保存 Fork 中的可变角色引用。
    /// </summary>
    internal sealed class BattleActionPlan
    {
        /// <summary>
        /// 通过决策校验后确定的行动角色 ID；Commit 再从当前事务索引读取角色。
        /// </summary>
        internal int ActorId;
        /// <summary>
        /// 本次规划的冻结输入；包括决策令牌、目的地及目标，拒绝结果也保留它。
        /// </summary>
        internal BattleActionIntent Intent;
        /// <summary>
        /// 从本场冻结能力表选定的定义；未通过能力查找的拒绝计划可能为空。
        /// </summary>
        internal BattleAbilityDefinition Ability;
        /// <summary>
        /// 当前修订上的合法计算或首个拒绝原因；Commit 仅接收合法且修订／令牌仍匹配的计划。
        /// </summary>
        internal BattlePreview Preview;
        /// <summary>
        /// 规划阶段展开的受控效果；立即行动直接落地，延迟行动只用它展示预览，落地时重新计算。
        /// </summary>
        internal List<BattleEffectOutcome> Effects = new List<BattleEffectOutcome>();
    }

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
        /// <returns>包含合法预览与效果的计划，或保留首个拒绝原因的计划。</returns>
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
            else if (intent == null || !Enum.IsDefined(
                typeof(BattleCommandKind),
                intent.Command
            ) || !BattleContentValidator.ValidId(
                intent.AbilityId
            ))
            {
                rejection = BattleRejectCode.InvalidCommand;
            }
            else if (intent.ActorId != context.DecisionActorId)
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
            foreach (var id in actor.Definition.Abilities)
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
            if (pathLengthMetres > actor.Definition.MovementBudget)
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

            // 移动米数先按每米基础 AT 向上取整，再与恢复基础 AT 合并后按角色速度折算。
            // 延迟行动的恢复从落地 AT 开始计算，立即行动则从当前 AT 开始。
            var movementBaseAt = BattleMath.CheckedCeiling(pathLengthMetres * context.Rules.MovementAtPerMetre);
            long? resolveAt = ability.Timing.IsDelayed ? checked(context.At + BattleMath.SpeedAdjusted(
                ability.Timing.CastAt,
                actor.Definition.Speed
            )) : (long?)null;
            var nextReadyAt = checked((resolveAt ?? context.At) + BattleMath.SpeedAdjusted(
                checked(ability.Timing.RecoveryAt + movementBaseAt),
                actor.Definition.Speed
            ));
            // 预览使用移动后、扣费后的施法者视图；即使是延迟能力也先计算一份当前预估。
            plan.Effects = context.Get<BattleEffectComponent>().ResolveAbility(
                context,
                actor.ActorId,
                ability,
                destination,
                intent.TargetActorId,
                intent.GroundTarget,
                actor.Ep - ability.EpCost
            );
            var damagePreviews = context.Get<BattleResolutionComponent>().DamagePreviews(context, plan.Effects);
            plan.Preview = new BattlePreview(
                BattleRejectCode.None,
                context.Revision,
                destination,
                path,
                pathLengthMetres,
                movementBaseAt,
                ability.EpCost,
                resolveAt,
                nextReadyAt,
                damagePreviews,
                effects: plan.Effects
            );
            return plan;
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

            // 消耗当前令牌后才写角色事实，行动中的事件顺序与 Before／After 捕获点不能交换。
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
            var timeline = context.Get<BattleTimelineComponent>();

            // 延迟能力只保存输入并排程；立即能力才消费本次计划计算好的效果。
            if (ability.Timing.IsDelayed)
            {
                actors.StartCast(context, actorId, actionId, ability, intent, plan.Preview.ResolveAt.Value, events);
                timeline.AddEntry(
                    context,
                    plan.Preview.ResolveAt.Value,
                    BattleTimelineKind.CastComplete,
                    actorId,
                    actionId,
                    0
                );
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

            if (!context.Get<BattleResolutionComponent>().CheckVictory(
                context,
                events
            ) && context.Actor(
                actorId
            ).IsAlive)
            {
                timeline.ScheduleReady(context, actorId, plan.Preview.NextReadyAt.Value, actionId);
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
            actors.CompleteCast(context, actorId, events);
            context.Get<BattleResolutionComponent>().ApplyOutcomes(
                context,
                actorId,
                pendingCast.Ability.AbilityId,
                outcomes,
                events
            );
            return pendingCast.ActionId;
        }
    }
}
