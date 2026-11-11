using System;

namespace ATFramework.Battle
{
    /// <summary>一次概率判定的不可变诊断；底层拒绝次数可由 word 起止差值取得。</summary>
    public readonly struct BattleProbabilityRoll
    {
        /// <summary>播种和算法契约版本。</summary>
        public string AlgorithmVersion => BattlePcg32.AlgorithmVersion;
        /// <summary>所属根行动或 Tick 的局部上下文身份。</summary>
        public ulong ContextId { get; }
        /// <summary>抽样后的逻辑样本序号；0% 与 100% 不增加它。</summary>
        public ulong LogicalSampleOrdinal { get; }
        /// <summary>是否实际抽样。</summary>
        public bool WasSampled { get; }
        /// <summary>输入概率，单位 BP。</summary>
        public int ProbabilityBp { get; }
        /// <summary>抽样值；确定性 0% 或 100% 没有样本。</summary>
        public uint? Sample { get; }
        /// <summary>最终是否命中。</summary>
        public bool Succeeded { get; }
        /// <summary>判定前底层 word 消耗数。</summary>
        public ulong WordsBefore { get; }
        /// <summary>判定后底层 word 消耗数。</summary>
        public ulong WordsAfter { get; }

        /// <summary>保留本次判定的值与计数，不引用可变随机流。</summary>
        internal BattleProbabilityRoll(
            ulong contextId,
            ulong logicalSampleOrdinal,
            int probabilityBp,
            uint? sample,
            bool succeeded,
            ulong wordsBefore,
            ulong wordsAfter)
        {
            ContextId = contextId;
            LogicalSampleOrdinal = logicalSampleOrdinal;
            ProbabilityBp = probabilityBp;
            Sample = sample;
            WasSampled = sample.HasValue;
            Succeeded = succeeded;
            WordsBefore = wordsBefore;
            WordsAfter = wordsAfter;
        }
    }

    /// <summary>
    /// 单个根行动或 Tick 独占的可复制 RNG。延迟吟唱保存本对象，同根派生波次继续消费；
    /// 其他行动只操作自己的上下文，不能重新向主流索取此行动的种子。
    /// </summary>
    public sealed class BattleRandomContext
    {
        /// <summary>当前根行动或 Tick 独占的底层随机状态。</summary>
        private readonly BattlePcg32 generator;

        /// <summary>由主流预留顺序分配的本场身份。</summary>
        public ulong ContextId { get; }
        /// <summary>本上下文当前状态。</summary>
        public ulong State => generator.State;
        /// <summary>本上下文奇数流增量。</summary>
        public ulong Increment => generator.Increment;
        /// <summary>底层 word 消耗数，拒绝采样可能一次增加多个。</summary>
        public ulong WordsConsumed => generator.WordsConsumed;
        /// <summary>成功进行的逻辑有界抽样数量；确定性概率不增加。</summary>
        public ulong LogicalSamples { get; private set; }

        /// <summary>接管主流新建的独立 PCG，不再次抽样或播种。</summary>
        internal BattleRandomContext(ulong contextId, BattlePcg32 generator)
        {
            ContextId = contextId;
            this.generator = generator;
        }

        /// <summary>复制构造保留同一上下文身份与逻辑样本序号。</summary>
        private BattleRandomContext(ulong contextId, BattlePcg32 generator, ulong logicalSamples)
            : this(contextId, generator)
        {
            LogicalSamples = logicalSamples;
        }

        /// <summary>复制局部状态供候选和延迟行动使用，不推进主流或原上下文。</summary>
        public BattleRandomContext Clone()
        {
            return new BattleRandomContext(ContextId, generator.Clone(), LogicalSamples);
        }

        /// <summary>一次逻辑无偏采样；先拒绝 bound=0，底层可能因拒绝重读多个 word。</summary>
        public uint NextBoundedUInt32(uint bound)
        {
            if (bound == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(bound));
            }

            var ordinal = checked(LogicalSamples + 1);
            var value = generator.NextBoundedUInt32(bound);
            LogicalSamples = ordinal;
            return value;
        }

        /// <summary>0% 必败、100% 必中并且不抽样，其他概率按 bound=10000 判定。</summary>
        public bool RollProbability(int probabilityBp)
        {
            ValidateProbability(probabilityBp);
            if (probabilityBp == 0 || probabilityBp == BattleAttributeMath.BasisPoints)
            {
                return probabilityBp != 0;
            }

            return NextBoundedUInt32(BattleAttributeMath.BasisPoints) < (uint)probabilityBp;
        }

        /// <summary>进行同一概率判定并返回完整诊断，不在对象内保存无界轨迹。</summary>
        public BattleProbabilityRoll RollProbabilityDetailed(int probabilityBp)
        {
            ValidateProbability(probabilityBp);
            var wordsBefore = WordsConsumed;
            uint? sample = null;
            bool succeeded;
            if (probabilityBp == 0 || probabilityBp == BattleAttributeMath.BasisPoints)
            {
                succeeded = probabilityBp != 0;
            }
            else
            {
                sample = NextBoundedUInt32(BattleAttributeMath.BasisPoints);
                succeeded = sample.Value < (uint)probabilityBp;
            }

            return new BattleProbabilityRoll(
                ContextId, LogicalSamples, probabilityBp, sample, succeeded, wordsBefore, WordsConsumed);
        }

        /// <summary>非法概率在任何状态改变之前拒绝。</summary>
        private static void ValidateProbability(int probabilityBp)
        {
            if (probabilityBp < 0 || probabilityBp > BattleAttributeMath.BasisPoints)
            {
                throw new ArgumentOutOfRangeException(nameof(probabilityBp));
            }
        }
    }
}
