using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 维护整数 AT 时间轴并逐条推进，处理施法完成、状态周期及角色就绪三个业务阶段。
    /// 同 AT 固定先施法完成、再状态周期、最后角色就绪；同种类再按 ActorId 和创建序号排序。
    /// 已取消条目保留到查询过滤或推进弹出时再判失效，组件不保存自己的排程副本。
    /// </summary>
    internal sealed class BattleTimelineComponent : IBattleWorldComponent
    {
        /// <summary>
        /// 为角色写入下一次绝对就绪 AT 并递增就绪代数，再追加携带该代数的新条目。
        /// 旧条目不必逐个删除，后续有效性检查会通过代数和 AT 同时识别它们。
        /// </summary>
        /// <param name="context">当前初始化或行动提交事务。</param>
        /// <param name="actorId">待就绪角色的 ID。</param>
        /// <param name="at">下一次就绪的绝对 AT。</param>
        /// <param name="actionId">产生此排程的行动 ID；开局排程为空。</param>
        internal void ScheduleReady(BattleExecutionContext context, int actorId, long at, long? actionId)
        {
            var generation = context.Get<BattleActorComponent>().SetReady(context, actorId, at);
            AddEntry(context, at, BattleTimelineKind.ActorReady, actorId, actionId, generation);
        }

        /// <summary>
        /// 分配全场递增创建序号，把一个不可变条目加入当前事务的时间轴列表。
        /// 追加时不排序、不改变当前 AT；来源组件须给出与角色／吟唱／状态事实一致的身份。
        /// </summary>
        /// <param name="context">当前可写事务及条目创建序号来源。</param>
        /// <param name="at">条目触发的绝对 AT。</param>
        /// <param name="kind">决定同 AT 业务优先级的条目种类。</param>
        /// <param name="actorId">条目所属角色 ID；状态周期使用承载状态的目标 ID。</param>
        /// <param name="actionId">吟唱完成匹配的行动 ID；非行动条目可为空。</param>
        /// <param name="generation">角色就绪代数；非 ActorReady 条目传零。</param>
        /// <param name="statusInstanceId">周期条目对应的状态实例 ID；其他种类为空。</param>
        internal void AddEntry(
            BattleExecutionContext context,
            long at,
            BattleTimelineKind kind,
            int actorId,
            long? actionId,
            long generation,
            long? statusInstanceId = null
        )
        {
            context.Data.CreationSequence = checked(context.Data.CreationSequence + 1);
            context.Data.Timeline.Add(
                new BattleTimelineItem(
                    at,
                    kind,
                    actorId,
                    context.Data.CreationSequence,
                    actionId,
                    generation,
                    statusInstanceId
                )
            );
        }

        /// <summary>
        /// 委托当前只读上下文核对角色存活和条目对应的时间、身份及代次。
        /// 直接读取本事务的底层状态，不创建角色或特性快照；取消、死亡或实例移除使旧条目自然失效。
        /// </summary>
        internal bool IsValid(BattleReadContext context, BattleTimelineItem entry)
        {
            return context.IsTimelineEntryValid(entry);
        }

        /// <summary>
        /// 对候选时间轴排序，丢弃开头失效条目，消费第一个有效条目并把逻辑时间移到其 AT。
        /// 只处理这一个条目：就绪开放决策，吟唱与周期结算效果后检查胜负；随后递增修订并形成批次。
        /// 调用方须已确认 CanAdvance；存活战斗没有有效条目或有效时间倒退都作为内部损坏抛出。
        /// </summary>
        /// <param name="context">尚未接纳的推进事务，方法返回成功步骤后由 World 接纳。</param>
        /// <returns>一个逻辑步骤的最终快照与事实，不会一次清空同 AT 的所有条目。</returns>
        /// <exception cref="InvalidOperationException">有效时间轴缺失、倒退，或条目种类不受支持。</exception>
        internal BattleStep Advance(BattleExecutionContext context)
        {
            var pendingEntries = context.Data.Timeline;
            pendingEntries.Sort(CompareEntries);
            BattleTimelineItem currentEntry = null;
            // 条目可能被死亡、改排程或状态移除撤销；这里只消费当前事实仍承认的第一项。
            while (pendingEntries.Count != 0)
            {
                var nextEntry = pendingEntries[0];
                pendingEntries.RemoveAt(0);
                if (IsValid(context, nextEntry))
                {
                    currentEntry = nextEntry;
                    break;
                }
            }

            if (currentEntry == null)
            {
                throw new InvalidOperationException("存活战斗没有有效时间轴条目");
            }

            if (currentEntry.At < context.At)
            {
                throw new InvalidOperationException("有效时间轴倒退");
            }

            context.Data.At = currentEntry.At;
            context.Data.LastCombatFacts = Array.Empty<BattleCombatFact>();
            context.Work = new BattleWorkBudget(
                currentEntry.Kind + ":" + currentEntry.CreationSequence + ":" + context.At,
                context.Initial.Definition.Version);

            var events = new List<BattleEvent>();
            long? actionId = null;
            if (currentEntry.Kind == BattleTimelineKind.ActorReady)
            {
                context.Get<BattleActorComponent>().OpenDecision(context, currentEntry.ActorId, events);
            }
            else if (currentEntry.Kind == BattleTimelineKind.CastComplete)
            {
                actionId = context.Get<BattleActionComponent>().CompleteCast(context, currentEntry.ActorId, events);
                context.Get<BattleResolutionComponent>().CheckVictory(context, events);
            }
            else if (currentEntry.Kind == BattleTimelineKind.StatusTick)
            {
                context.Random = context.Data.Random.ReserveContext();
                context.Get<BattleStatusComponent>().Advance(
                    context,
                    currentEntry.ActorId,
                    currentEntry.StatusInstanceId.Value,
                    events
                );
                context.Get<BattleResolutionComponent>().CheckVictory(context, events);
            }
            else if (currentEntry.Kind == BattleTimelineKind.BuffTick)
            {
                BattleFeatureRuntime.Tick(context, currentEntry.ActorId, currentEntry.StatusInstanceId.Value, events);
                context.Get<BattleResolutionComponent>().CheckVictory(context, events);
            }
            else if (currentEntry.Kind == BattleTimelineKind.BuffExpire)
            {
                BattleFeatureRuntime.Expire(context, currentEntry.ActorId, currentEntry.StatusInstanceId.Value, events);
                context.Get<BattleResolutionComponent>().CheckVictory(context, events);
            }
            else
            {
                throw new InvalidOperationException("未知有效时间轴种类");
            }

            context.Data.Revision = checked(context.Data.Revision + 1);
            return context.Step(context.Publish(actionId, events));
        }

        /// <summary>
        /// 按绝对 AT、业务种类优先级、ActorId、创建序号依次比较，统一真实推进与快照展示顺序。
        /// 创建序号仅是前三项相同后的最终排序键，不覆盖施法／周期／就绪的业务优先级。
        /// </summary>
        internal static int CompareEntries(BattleTimelineItem a, BattleTimelineItem b)
        {
            var comparison = a.At.CompareTo(b.At);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = KindPriority(a.Kind).CompareTo(KindPriority(b.Kind));
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = a.ActorId.CompareTo(b.ActorId);
            return comparison != 0 ? comparison : a.CreationSequence.CompareTo(b.CreationSequence);
        }

        /// <summary>
        /// 把条目种类映射为同 AT 的业务优先级：施法完成先于周期，周期先于开放决策。
        /// </summary>
        /// <exception cref="InvalidOperationException">输入种类不属于当前核心支持的三种条目。</exception>
        private static int KindPriority(BattleTimelineKind kind)
        {
            switch (kind)
            {
                case BattleTimelineKind.CastComplete:
                    return 0;
                case BattleTimelineKind.StatusTick:
                case BattleTimelineKind.BuffTick:
                    return 1;
                case BattleTimelineKind.BuffExpire:
                    return 2;
                case BattleTimelineKind.ActorReady:
                    return 3;
                default:
                    throw new InvalidOperationException("未知时间轴种类");
            }
        }
    }
}
