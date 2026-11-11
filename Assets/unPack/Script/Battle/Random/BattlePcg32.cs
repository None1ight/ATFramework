using System;

namespace ATFramework.Battle
{
    /// <summary>
    /// 版本化 PCG32 XSH-RR，遵循官方最小实现的播种、旋转与无偏有界采样。
    /// 只有本类型执行模 2^64 状态算术；业务身份、时间和会话 ID 不参与随机状态。
    /// </summary>
    public sealed class BattlePcg32
    {
        /// <summary>包含播种帧、算法、字节序、四 word 预留与拒绝采样的契约版本。</summary>
        public const string AlgorithmVersion = "ATF-BATTLE-RNG-v1";
        private const ulong Multiplier = 6364136223846793005UL;
        internal const ulong SequenceMask = 0x7fffffffffffffffUL;

        /// <summary>当前 64 位状态；Clone 后独立推进。</summary>
        public ulong State { get; private set; }
        /// <summary>固定奇数流增量。</summary>
        public ulong Increment { get; }
        /// <summary>初始化后实际返回的原始 uint32 数，不包含官方播种的两次推进。</summary>
        public ulong WordsConsumed { get; private set; }

        /// <summary>使用官方顺序初始化：零状态、推进、加 initialState、再次推进。</summary>
        public BattlePcg32(ulong initialState, ulong sequence)
        {
            State = 0;
            Increment = unchecked(((sequence & SequenceMask) << 1) | 1UL);
            Advance();
            State = unchecked(State + initialState);
            Advance();
        }

        /// <summary>复制完整内部状态，不重新播种、不抽取任何随机 word。</summary>
        private BattlePcg32(ulong state, ulong increment, ulong wordsConsumed)
        {
            State = state;
            Increment = increment;
            WordsConsumed = wordsConsumed;
        }

        /// <summary>返回一个原始 word，并记录实际消耗数量。</summary>
        public uint NextUInt32()
        {
            var nextCount = checked(WordsConsumed + 1);
            var result = Advance();
            WordsConsumed = nextCount;
            return result;
        }

        /// <summary>按官方 threshold 拒绝采样返回 [0,bound)；bound 为零在抽样前拒绝。</summary>
        public uint NextBoundedUInt32(uint bound)
        {
            if (bound == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(bound));
            }

            var threshold = unchecked(0U - bound) % bound;
            while (true)
            {
                var value = NextUInt32();
                if (value >= threshold)
                {
                    return value % bound;
                }
            }
        }

        /// <summary>复制候选状态，原流与副本之间不共享可变对象。</summary>
        public BattlePcg32 Clone()
        {
            return new BattlePcg32(State, Increment, WordsConsumed);
        }

        /// <summary>官方 XSH-RR：输出来自旧状态，状态递推显式使用模 2^64 运算。</summary>
        private uint Advance()
        {
            var previous = State;
            State = unchecked(previous * Multiplier + Increment);
            var shifted = unchecked((uint)(((previous >> 18) ^ previous) >> 27));
            var rotation = (int)(previous >> 59);
            return (shifted >> rotation) | (shifted << ((-rotation) & 31));
        }
    }
}
