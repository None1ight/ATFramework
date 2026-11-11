using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>区分当前命令的精确候选与未推进中间工作的延迟条件估计。</summary>
    public enum BattleCandidateAccuracy
    {
        /// <summary>同一观察初态及端口输入下完整执行的即时结果或延迟起手结果。</summary>
        Exact,
        /// <summary>以观察时输入估算未来落地，不承诺期间状态、位置或规则不变。</summary>
        ConditionalEstimate
    }

    /// <summary>冻结候选结束状态与本阶段有序事实；只持有不可变步骤，不暴露可接纳的可变数据。</summary>
    public sealed class BattleCandidatePreview
    {
        /// <summary>本结果是精确行动阶段还是延迟条件估计。</summary>
        public BattleCandidateAccuracy Accuracy { get; }
        /// <summary>生成本候选前观察到的权威状态修订，不是候选自身递增后的修订。</summary>
        public long ObservedStateRevision { get; }
        /// <summary>延迟能力预计落地的绝对 AT；即时能力为空。</summary>
        public long? ResolveAt { get; }
        /// <summary>成功时包含完整结束状态与有序批次；估计失败时为空。</summary>
        public BattleStep Step { get; }
        /// <summary>成功步骤中的完整结束快照，包含资源、状态、排程、终局及候选序号。</summary>
        public BattleViewSnapshot Snapshot => Step?.Snapshot;
        /// <summary>本阶段的有序事实；延迟条件估计只包含估计落地批次。</summary>
        public BattleEventBatch Batch => Step?.Batch;
        /// <summary>本阶段完整执行得到的有序事实；失败估计不保留部分结果。</summary>
        public IReadOnlyList<BattleCombatFact> CombatFacts { get; }
        /// <summary>条件估计失败诊断；失败副本的部分事实不会对外暴露。</summary>
        public BattleCandidateFailure Failure { get; }
        /// <summary>只有完整构造步骤且没有失败诊断时才可读取结果。</summary>
        public bool IsAvailable => Step != null && Failure == null;

        /// <summary>保存独立执行的不可变结果及其观察边界；不发布通知或保留候选数据。</summary>
        internal BattleCandidatePreview(
            BattleCandidateAccuracy accuracy,
            long observedStateRevision,
            long? resolveAt,
            BattleStep step,
            BattleCandidateFailure failure = null,
            IEnumerable<BattleCombatFact> combatFacts = null
        )
        {
            Accuracy = accuracy;
            ObservedStateRevision = observedStateRevision;
            ResolveAt = resolveAt;
            Step = step;
            Failure = failure;
            CombatFacts = Frozen.Copy(combatFacts);
        }
    }
}
