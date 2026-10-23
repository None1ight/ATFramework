using ATFramework.Battle;

namespace ATFramework.Application
{
    /// <summary>策略只能读取当前决策和校验候选，不能直接提交或推进权威状态。</summary>
    public interface IBattleDecisionContext
    {
        BattleViewSnapshot Snapshot { get; }
        BattlePreview Evaluate(BattleActionIntent intent);
    }

    /// <summary>由绑定调用方注入；策略输出仍须走会话 Submit 的同一条权威校验链。</summary>
    public interface IBattleDecisionPlanner
    {
        BattleAiPlan Plan(IBattleDecisionContext context, IBattlePlanningClock clock);
    }

    /// <summary>迁移期默认策略适配器；旧静态规划器保留预算、查询缓存和回退诊断。</summary>
    public sealed class DefaultBattleDecisionPlanner : IBattleDecisionPlanner
    {
        public BattleAiPlan Plan(IBattleDecisionContext context, IBattlePlanningClock clock)
        {
            if (!(context is RuntimeBattleDecisionContext runtimeContext))
                throw new System.ArgumentException("默认规划器需要会话创建的上下文", nameof(context));
            var snapshot = context.Snapshot;
            if (snapshot.DecisionActorId.HasValue && !CatalogBattleDecisionPlanner.CanUseLegacyFallback(snapshot,
                    snapshot.GetActor(snapshot.DecisionActorId.Value)))
                return new CatalogBattleDecisionPlanner(fallback: this).Plan(context, clock);
            return BattleAiPlanner.Plan(runtimeContext.Runtime, clock);
        }

        /// <summary>仅旧完整目录的应急待机沿用“被拒绝即规则故障”；注入策略的普通回退仍可正常拒绝。</summary>
        public static SubmitResult Submit(BattleRuntime runtime, BattleAiPlan plan)
        {
            if (runtime == null || plan == null) throw new System.ArgumentNullException();
            var snapshot = runtime.ReadSnapshot();
            return plan.IsFallback && plan.Intent?.AbilityId == BattleAbilityIds.Wait && snapshot.DecisionActorId.HasValue &&
                CanUseLegacyFallback(snapshot) ? BattleAiPlanner.Submit(runtime, plan) : runtime.Submit(plan.Intent);
        }

        private static bool CanUseLegacyFallback(BattleViewSnapshot snapshot) =>
            CatalogBattleDecisionPlanner.CanUseLegacyFallback(snapshot, snapshot.GetActor(snapshot.DecisionActorId.Value));
    }

    /// <summary>上下文实例只在一次 Plan 调用期间有效，避免策略缓存端口后绕过会话门禁。</summary>
    public sealed class RuntimeBattleDecisionContext : IBattleDecisionContext
    {
        private BattleRuntime runtime;
        internal BattleRuntime Runtime => runtime ?? throw new System.InvalidOperationException("规划上下文已失效");
        public BattleViewSnapshot Snapshot { get; }
        public RuntimeBattleDecisionContext(BattleRuntime value)
        { runtime = value ?? throw new System.ArgumentNullException(nameof(value)); Snapshot = value.ReadSnapshot(); }
        public BattlePreview Evaluate(BattleActionIntent intent) => Runtime.Evaluate(intent);
        public void Invalidate() => runtime = null;
    }
}
