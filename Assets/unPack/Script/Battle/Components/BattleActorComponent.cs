using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 建立和修改当前事务中的角色事实，并在对应状态改变时捕获 Before／After 快照。
    /// World 复用此组件，方法每次按 ActorId 从上下文索引取得本事务角色；
    /// 组件不持有角色引用，死亡后的状态移除和胜负判断由其他领域组件编排。
    /// </summary>
    internal sealed class BattleActorComponent : IBattleWorldComponent
    {
        /// <summary>
        /// 把已校验初态转换成可变角色，令权威列表和 ID 索引指向同一对象，并按 ActorId 排序。
        /// 仅对存活角色检查空间可走性和相互占位；准备失败直接抛出异常，未发布战斗步骤。
        /// </summary>
        /// <exception cref="BattlePreparationException">存活角色初始位置不可走或与另一存活角色重叠。</exception>
        internal void Initialize(BattleExecutionContext context)
        {
            foreach (var definition in context.Initial.Definition.Actors)
            {
                ActorInitialState source = null;
                foreach (var candidate in context.Initial.Actors)
                {
                    if (candidate.ActorId == definition.ActorId)
                    {
                        source = candidate;
                        break;
                    }
                }

                var actor = new BattleActorState
                {
                    Definition = definition,
                    Position = source.Position,
                    Facing = source.Facing,
                    Hp = source.Hp,
                    Ep = source.Ep,
                    AttributeEvaluator = context.Initial.Definition.Features.AttributeEvaluator
                };
                context.Data.Actors.Add(actor);
                context.Data.ActorsById.Add(definition.ActorId, actor);
            }

            foreach (var contribution in context.Initial.Definition.Features.Contributions)
            {
                if (!context.Data.ActorsById.TryGetValue(contribution.ActorId, out var target))
                {
                    throw new BattlePreparationException("贡献引用不存在的角色: " + contribution.ActorId);
                }

                target.Features.AddContribution(contribution, () => checked(++context.Data.BindingSequence));
            }

            foreach (var actor in context.Data.Actors)
            {
                BattleFeatureRuntime.Clamp(actor);
            }

            // 列表顺序也是后续目标展开和批末死亡清理的顺序，索引只负责按 ID 定位。
            context.Data.Actors.Sort((a, b) => a.Definition.ActorId.CompareTo(b.Definition.ActorId));

            var actors = context.Actors();
            foreach (var actor in actors)
            {
                if (!actor.IsAlive)
                {
                    continue;
                }

                if (!context.Space.IsPointWalkable(actor.Position, actor.Definition.Radius))
                {
                    throw new BattlePreparationException("角色 " + actor.ActorId + " 初始位置不可走");
                }

                foreach (var other in actors)
                {
                    if (other.IsAlive && other.ActorId < actor.ActorId && BattleTargetingComponent.IsOccupied(
                        actor.Position,
                        actor.Definition.Radius,
                        other
                    ))
                    {
                        throw new BattlePreparationException("初始站位重叠: " + other.ActorId + "/" + actor.ActorId);
                    }
                }
            }
        }

        /// <summary>
        /// 把当前角色和每个状态实例冻结为只读快照，供事件、查询和纯计算使用。
        /// 死亡角色隐藏 ReadyAt；吟唱信息仍按此刻事实捕获，因此死亡清理前后快照可不同。
        /// </summary>
        /// <remarks>仅在全部可见事实相同时复用不可变视图，不返回当前事务的可变对象。</remarks>
        internal ActorViewSnapshot View(BattleActorState actor)
        {
            if (MatchesView(actor, actor.CachedView))
            {
                return actor.CachedView;
            }

            var statuses = new List<BattleStatusSnapshot>();
            foreach (var status in actor.Statuses)
            {
                statuses.Add(status.View());
            }

            actor.CachedView = new ActorViewSnapshot(
                actor.Definition,
                actor.Position,
                actor.Facing,
                actor.Hp,
                actor.Ep,
                actor.Defending,
                actor.Alive ? actor.ReadyAt : null,
                actor.Cast?.ActionId,
                actor.Cast?.ResolveAt,
                actor.Cast?.GroundTarget,
                actor.Cast?.Ability.AbilityId,
                statuses,
                BattleFeatureAttributes.Calculate(actor),
                actor.Features.Buffs.ConvertAll(instance => new BattleBuffSnapshot(instance)),
                actor.Features.Tags(),
                actor.Features.Abilities(actor.Definition.Abilities),
                actor.Features.AttributeRevision,
                ContextRules(actor)
            );
            return actor.CachedView;
        }

        /// <summary>
        /// 同步核对所有对外标量、来源修订及周期进度，不依赖调用方手动清理缓存。
        /// 属性修订同时覆盖贡献、标签、技能、上下文规则和层快照的增删；次数及下跳单独比较。
        /// </summary>
        private static bool MatchesView(BattleActorState actor, ActorViewSnapshot snapshot)
        {
            if (snapshot == null || !ReferenceEquals(actor.Definition, snapshot.Definition)
                || actor.Position != snapshot.Position || actor.Facing != snapshot.Facing
                || actor.Hp != snapshot.Hp || actor.Ep != snapshot.Ep || actor.Defending != snapshot.IsDefending
                || (actor.Alive ? actor.ReadyAt : null) != snapshot.ReadyAt
                || actor.Cast?.ActionId != snapshot.CastingActionId
                || actor.Cast?.ResolveAt != snapshot.CastResolveAt
                || actor.Cast?.GroundTarget != snapshot.CastGroundTarget
                || actor.Cast?.Ability.AbilityId != snapshot.CastAbilityId
                || actor.Features.AttributeRevision != snapshot.AttributeRevision
                || actor.Statuses.Count != snapshot.Statuses.Count || actor.Features.Buffs.Count != snapshot.Buffs.Count)
            {
                return false;
            }

            for (var statusIndex = 0; statusIndex < actor.Statuses.Count; statusIndex++)
            {
                var state = actor.Statuses[statusIndex];
                var previous = snapshot.Statuses[statusIndex];
                if (state.InstanceId != previous.InstanceId || state.Definition.StatusId != previous.StatusId
                    || state.SourceActorId != previous.SourceActorId || state.TargetActorId != previous.TargetActorId
                    || state.Stacks != previous.Stacks || state.AppliedAt != previous.AppliedAt
                    || state.ExpiresAt != previous.ExpiresAt || state.NextTickAt != previous.NextTickAt
                    || state.RemainingTicks != previous.RemainingTicks)
                {
                    return false;
                }
            }

            for (var buffIndex = 0; buffIndex < actor.Features.Buffs.Count; buffIndex++)
            {
                var state = actor.Features.Buffs[buffIndex];
                var previous = snapshot.Buffs[buffIndex];
                if (state.InstanceId != previous.InstanceId || state.Definition.BuffId != previous.BuffId
                    || state.SourceActorId != previous.SourceActorId || state.TargetActorId != previous.TargetActorId
                    || !ReferenceEquals(state.Source, previous.Source) || state.SourceHandle != previous.SourceHandle
                    || state.AppliedAt != previous.AppliedAt || state.ExpiresAt != previous.ExpiresAt
                    || state.ExpiryGeneration != previous.ExpiryGeneration || state.NextTickAt != previous.NextTickAt
                    || state.RemainingTicks != previous.RemainingTicks || state.RemainingUses != previous.RemainingUses
                    || state.RemainingSignalDuration != previous.RemainingSignalDuration
                    || state.RemainingSignalTickInterval != previous.RemainingSignalTickInterval
                    || state.Layers.Count != previous.Layers.Count)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 创建仅替换位置、EP 与朝向的计算视图，其余事实沿用输入快照。
        /// 供效果预览使用移动后、扣费后的施法者，不写入角色或消耗真实资源。
        /// </summary>
        internal ActorViewSnapshot Project(ActorViewSnapshot actor, BattlePoint position, int ep, BattlePoint facing)
        {
            return new ActorViewSnapshot(
                actor.Definition,
                position,
                facing,
                actor.Hp,
                ep,
                actor.IsDefending,
                actor.ReadyAt,
                actor.CastingActionId,
                actor.CastResolveAt,
                actor.CastGroundTarget,
                actor.CastAbilityId,
                actor.Statuses,
                actor.Attributes,
                actor.Buffs,
                actor.Tags,
                actor.Abilities,
                actor.AttributeRevision,
                actor.ContextRules
            );
        }

        /// <summary>按贡献稳定顺序捕获当前上下文规则，使本波读取与随后移除来源隔离。</summary>
        private static List<BattleContextRule> ContextRules(BattleActorState actor)
        {
            var rules = new List<BattleContextRule>();
            foreach (var contribution in actor.Features.Contributions)
            {
                rules.AddRange(contribution.ContextRules);
            }

            foreach (var instance in actor.Features.Buffs)
            {
                rules.AddRange(instance.Definition.ContextRules);
            }

            return rules;
        }

        /// <summary>
        /// 把已验证目的地写入当前角色，并按起终点更新朝向，产生移动前后快照与移动事实。
        /// 角色已经在目的地时不写入也不产出事件；本方法不重算路径和移动预算。
        /// </summary>
        /// <param name="context">当前候选事务及事件序号来源。</param>
        /// <param name="actorId">本次行动的角色 ID。</param>
        /// <param name="preview">同一事务中验证得到的目的地与路径。</param>
        /// <param name="abilityId">触发移动的能力 ID，写入事实用于追溯。</param>
        /// <param name="events">本次行动的有序事实列表，由调用方最终发布。</param>
        internal void Move(
            BattleExecutionContext context,
            int actorId,
            BattlePreview preview,
            string abilityId,
            List<BattleEvent> events
        )
        {
            var actor = context.Data.ActorsById[actorId];
            if (actor.Position == preview.Destination)
            {
                return;
            }

            var actorBeforeMovement = View(actor);
            var previousPosition = actor.Position;
            actor.Position = preview.Destination;
            actor.Facing = BattleMath.Direction(previousPosition, actor.Position, actor.Facing);
            events.Add(context.Event(new BattleMovedPayload(actorId, actorBeforeMovement, View(actor), preview.Path, abilityId)));
        }

        /// <summary>
        /// 在当前角色扣除已校验的 EP 代价，并产出包含实际资源差值的事实。
        /// 零代价不生成事件；代价是否可支付由行动规划器先行验证。
        /// </summary>
        internal void SpendEp(
            BattleExecutionContext context,
            int actorId,
            int cost,
            string abilityId,
            List<BattleEvent> events
        )
        {
            if (cost == 0)
            {
                return;
            }

            var actor = context.Data.ActorsById[actorId];
            var actorBeforeSpending = View(actor);
            actor.Ep = checked(actor.Ep - cost);
            events.Add(context.Event(new BattleResourceChangedPayload(actorId, actorBeforeSpending, View(actor), -cost, abilityId)));
        }

        /// <summary>
        /// 在移动之后按输入更新瞄准朝向，单体目标优先于地面中心；没有目标或零距离时保留旧朝向。
        /// 朝向直接进入后续行动快照，本方法不单独发布转向事实。
        /// </summary>
        internal void FaceInput(BattleExecutionContext context, int actorId, int? targetActorId, BattlePoint? ground)
        {
            var actor = context.Data.ActorsById[actorId];
            if (targetActorId.HasValue)
            {
                actor.Facing = BattleMath.Direction(
                    actor.Position,
                    context.Actor(targetActorId.Value).Position,
                    actor.Facing
                );
            }
            else if (ground.HasValue)
            {
                actor.Facing = BattleMath.Direction(actor.Position, ground.Value, actor.Facing);
            }
        }

        /// <summary>
        /// 为延迟行动建立待落地容器，保存行动 ID、能力及目标输入，并产出吟唱开始事实。
        /// 调用前移动和 EP 扣费已完成；此处不冻结命中目标或伤害，也不追加时间轴条目。
        /// </summary>
        /// <param name="context">当前提交事务。</param>
        /// <param name="actorId">开始吟唱的角色 ID。</param>
        /// <param name="actionId">当前行动已分配的 ID，后续落地批次沿用。</param>
        /// <param name="ability">本场冻结的延迟能力定义。</param>
        /// <param name="intent">已通过规划验证的目标输入。</param>
        /// <param name="resolveAt">已按速度折算的绝对落地 AT。</param>
        /// <param name="events">当前行动的有序事实列表。</param>
        internal void StartCast(
            BattleExecutionContext context,
            int actorId,
            long actionId,
            BattleAbilityDefinition ability,
            BattleActionIntent intent,
            long resolveAt,
            List<BattleEvent> events
        )
        {
            var actor = context.Data.ActorsById[actorId];
            var actorBeforeCast = View(actor);
            actor.Cast = new BattlePendingCast
            {
                ActionId = actionId,
                ResolveAt = resolveAt,
                Ability = ability,
                TargetActorId = intent.TargetActorId,
                GroundTarget = intent.GroundTarget,
                Random = context.Random.Clone()
            };
            events.Add(
                context.Event(
                    new BattleActionPayload(
                        BattleEventKind.CastStarted,
                        actorId,
                        ability.AbilityId,
                        actorBeforeCast,
                        View(actor),
                        intent.TargetActorId,
                        intent.GroundTarget
                    )
                )
            );
        }

        /// <summary>
        /// 为轨道 B（信号驱动）延迟行动建立待落地容器，按订阅信号次数倒计时触发落地。
        /// </summary>
        internal void StartSignalCast(
            BattleExecutionContext context,
            int actorId,
            long actionId,
            BattleAbilityDefinition ability,
            BattleActionIntent intent,
            BattleLifecycleSignalKind signalKind,
            long signalCount,
            List<BattleEvent> events
        )
        {
            var actor = context.Data.ActorsById[actorId];
            var actorBeforeCast = View(actor);
            actor.Cast = new BattlePendingCast
            {
                ActionId = actionId,
                ResolveAt = context.At,
                RemainingCastSignals = signalCount,
                CastSignalKind = signalKind,
                Ability = ability,
                TargetActorId = intent.TargetActorId,
                GroundTarget = intent.GroundTarget,
                Random = context.Random.Clone()
            };
            events.Add(
                context.Event(
                    new BattleActionPayload(
                        BattleEventKind.CastStarted,
                        actorId,
                        ability.AbilityId,
                        actorBeforeCast,
                        View(actor),
                        intent.TargetActorId,
                        intent.GroundTarget
                    )
                )
            );
        }

        /// <summary>
        /// 读取当前事务角色的待落地吟唱，供行动组件在同一调用栈内完成落地。
        /// </summary>
        /// <remarks>返回可变容器引用，调用者不得跨事务缓存；有效 CastComplete 条目已保证它存在。</remarks>
        internal BattlePendingCast PendingCast(BattleExecutionContext context, int actorId)
        {
            return context.Data.ActorsById[actorId].Cast;
        }

        /// <summary>
        /// 清空当前吟唱并先产出 CastCompleted 事实；能力效果随后由行动组件应用。
        /// 调用前必须已有对应吟唱；本方法保留行动输入用于完成事件，不重新扣除 EP。
        /// </summary>
        internal void CompleteCast(BattleExecutionContext context, int actorId, List<BattleEvent> events)
        {
            var actor = context.Data.ActorsById[actorId];
            var pendingCast = actor.Cast;
            var actorBeforeCompletion = View(actor);
            actor.Cast = null;
            events.Add(
                context.Event(
                    new BattleActionPayload(
                        BattleEventKind.CastCompleted,
                        actorId,
                        pendingCast.Ability.AbilityId,
                        actorBeforeCompletion,
                        View(actor),
                        pendingCast.TargetActorId,
                        pendingCast.GroundTarget
                    )
                )
            );
        }

        /// <summary>
        /// 递增角色就绪代数并写入绝对 ReadyAt，使该角色之前的就绪条目失效。
        /// 调用方须用返回代数追加新 ActorReady 条目，本方法本身不改动时间轴列表。
        /// </summary>
        /// <param name="context">包含当前角色的执行事务。</param>
        /// <param name="actorId">需要安排下一次决策的角色 ID。</param>
        /// <param name="at">下一次就绪的绝对 AT。</param>
        /// <returns>新就绪条目必须携带的代数。</returns>
        internal long SetReady(BattleExecutionContext context, int actorId, long at)
        {
            var actor = context.Data.ActorsById[actorId];
            actor.ReadyGeneration = checked(actor.ReadyGeneration + 1);
            actor.ReadyAt = at;
            return actor.ReadyGeneration;
        }

        /// <summary>递增角色就绪代数并清空 ReadyAt，使该角色尚未执行的旧就绪条目全部失效。</summary>
        internal void InvalidateReady(BattleExecutionContext context, int actorId)
        {
            var actor = context.Data.ActorsById[actorId];
            actor.ReadyGeneration = checked(actor.ReadyGeneration + 1);
            actor.ReadyAt = null;
        }

        /// <summary>
        /// 按广义三模式窗口开放或刷新决策权：递增全局决策令牌，清理对应角色的 ReadyAt 并发布 DecisionOpened。
        /// 单人模式保持与原 OpenDecision 完全一致的事件载荷与字段投影。
        /// </summary>
        internal void OpenDecisionWindow(
            BattleExecutionContext context,
            BattleWindowCommitMode mode,
            IReadOnlyList<int> allowedActorIds,
            bool allowEndWindow,
            IReadOnlyList<int> submittedActorIds,
            string label,
            List<BattleEvent> events
        )
        {
            if (allowedActorIds == null || allowedActorIds.Count == 0)
            {
                throw new ArgumentException("决策窗口至少需要一名合法角色", nameof(allowedActorIds));
            }

            foreach (var id in allowedActorIds)
            {
                context.Data.ActorsById[id].ReadyAt = null;
            }

            context.Data.DecisionSequence = checked(context.Data.DecisionSequence + 1);
            var token = context.Data.DecisionSequence;
            var window = new BattleDecisionWindow(
                token,
                mode,
                allowedActorIds,
                allowEndWindow,
                submittedActorIds,
                label
            );
            context.Data.DecisionWindow = window;
            context.Data.DecisionActorId = window.PrimaryActorId;
            context.Data.DecisionToken = token;
            context.Data.Phase = BattlePhase.AwaitDecision;

            var notifyActorId = window.PrimaryActorId ?? allowedActorIds[0];
            events.Add(
                context.Event(new BattleDecisionOpenedPayload(notifyActorId, View(context.Data.ActorsById[notifyActorId]), token))
            );
        }

        /// <summary>
        /// 消费有效角色就绪条目：先解除上一轮防御，再清空 ReadyAt 并分配新的决策令牌。
        /// 随后进入 AwaitDecision 并发布角色快照；旧输入即使 ActorId 相同也无法匹配新令牌。
        /// </summary>
        /// <exception cref="InvalidOperationException">就绪角色仍持有未完成吟唱，违反排程前提。</exception>
        internal void OpenDecision(BattleExecutionContext context, int actorId, List<BattleEvent> events)
        {
            var actor = context.Data.ActorsById[actorId];
            if (actor.Cast != null)
            {
                throw new InvalidOperationException("角色仍吟唱时获得就绪权");
            }

            if (actor.Defending)
            {
                SetDefense(context, actorId, false, null, events);
            }

            OpenDecisionWindow(
                context,
                BattleWindowCommitMode.ImmediateSingle,
                new[] { actorId },
                false,
                null,
                "",
                events
            );
        }

        /// <summary>
        /// 向存活目标应用已验证的非负伤害，将 HP 下限截到零并记录伤害事实。
        /// 事件 Amount 保留计算伤害，可能大于实际扣除 HP；死亡清理延后到整批结果全部处理后。
        /// </summary>
        internal void Damage(
            BattleExecutionContext context,
            int sourceId,
            int targetId,
            int amount,
            string abilityId,
            List<BattleEvent> events,
            BattleOutcomeOrigin origin = null
        )
        {
            var actor = context.Data.ActorsById[targetId];
            var targetBeforeDamage = View(actor);
            actor.Hp = Math.Max(0, actor.Hp - amount);
            events.Add(
                context.Event(
                    new BattleDamageAppliedPayload(sourceId, targetId, targetBeforeDamage, View(actor), amount, abilityId),
                    origin
                )
            );
        }

        /// <summary>
        /// 向存活目标应用已验证的非负治疗，限制到 MaxHp，并以实际增加量记录治疗事实。
        /// 本方法不复活已死亡角色，结果组件在调用前会跳过死亡目标。
        /// </summary>
        internal void Heal(
            BattleExecutionContext context,
            int sourceId,
            int targetId,
            int amount,
            string abilityId,
            List<BattleEvent> events,
            BattleOutcomeOrigin origin = null
        )
        {
            var actor = context.Data.ActorsById[targetId];
            var targetBeforeHealing = View(actor);
            var actualHealing = (int)Math.Min((long)View(actor).Attributes.MaxHp - actor.Hp, amount);
            actor.Hp += actualHealing;
            events.Add(
                context.Event(new BattleHealedPayload(sourceId, targetId, targetBeforeHealing, View(actor), actualHealing, abilityId),
                    origin)
            );
        }

        /// <summary>
        /// 写入当前防御标志并记录前后快照；效果、防御回合结束和死亡清理共用此入口。
        /// 即使输入值与当前值相同也会产出事实，调用方负责决定是否需要调用。
        /// </summary>
        internal void SetDefense(
            BattleExecutionContext context,
            int actorId,
            bool defending,
            string abilityId,
            List<BattleEvent> events,
            BattleOutcomeOrigin origin = null
        )
        {
            var actor = context.Data.ActorsById[actorId];
            var actorBeforeDefenseChange = View(actor);
            actor.Defending = defending;
            events.Add(context.Event(new BattleDefenseChangedPayload(actorId, actorBeforeDefenseChange, View(actor), abilityId),
                origin));
        }

        /// <summary>
        /// 在整批效果已结算之后撤销死亡角色的就绪排程、防御和当前吟唱。
        /// 就绪代数递增使旧条目失效；吟唱取消保留已支付 EP，并先生成取消事实。
        /// 状态移除与 ActorDied 事实由结果组件在此方法返回后继续完成。
        /// </summary>
        internal void ClearOnDeath(BattleExecutionContext context, int actorId, List<BattleEvent> events)
        {
            var actor = context.Data.ActorsById[actorId];
            actor.ReadyGeneration = checked(actor.ReadyGeneration + 1);
            actor.ReadyAt = null;
            if (actor.Defending)
            {
                SetDefense(context, actorId, false, null, events);
            }

            if (actor.Cast == null)
            {
                return;
            }

            var actorBeforeCancellation = View(actor);
            var pendingCast = actor.Cast;
            actor.Cast = null;
            events.Add(
                context.Event(
                    new BattleActionPayload(
                        BattleEventKind.CastCancelled,
                        actorId,
                        pendingCast.Ability.AbilityId,
                        actorBeforeCancellation,
                        View(actor),
                        pendingCast.TargetActorId,
                        pendingCast.GroundTarget,
                        "施法者死亡，已扣EP不返还"
                    )
                )
            );
        }
    }
}
