using System;
using System.Numerics;
using ATFramework.Battle;

namespace ATFramework.Tests.BattleNumerics
{
    /// <summary>官方向量、版本化播种帧及上下文所有权的可重复验证。</summary>
    internal static class RandomScenarios
    {
        /// <summary>验证随机原语和调用者复制／丢弃模型，不冒充 World 接线验收。</summary>
        internal static void Run()
        {
            OfficialVectorAndCloning();
            EncounterSeedVectors();
            ReservationAndIsolation();
            BoundsAndProbability();
            Console.WriteLine("PASS PCG official vectors, SHA256 frames, clone/reserve and rejection sampling");
        }

        /// <summary>pcg-random.org 的 pcg32_srandom_r(42,54) 六项固定向量。</summary>
        private static void OfficialVectorAndCloning()
        {
            var expected = new uint[]
            {
                0xa15c02b7, 0x7b47f409, 0xba1d3330, 0x83d2f293, 0xbfa4784b, 0xcbed606e
            };
            var generator = new BattlePcg32(42, 54);
            NumericAssert.Equal(0UL, generator.WordsConsumed, "seeding is not sampling");
            foreach (var word in expected)
            {
                NumericAssert.Equal(word, generator.NextUInt32(), "official PCG32 XSH-RR vector");
            }

            var clone = generator.Clone();
            NumericAssert.Equal(generator.State, clone.State, "clone state");
            NumericAssert.Equal(generator.Increment, clone.Increment, "clone increment");
            NumericAssert.Equal(generator.WordsConsumed, clone.WordsConsumed, "clone words");
            var originalState = generator.State;
            var cloneWord = clone.NextUInt32();
            NumericAssert.Equal(originalState, generator.State, "independent mutable PCG states");
            NumericAssert.Equal(cloneWord, generator.NextUInt32(), "clone next output");
            var masked = new BattlePcg32(42, 54 | (1UL << 63));
            NumericAssert.Equal(expected[0], masked.NextUInt32(), "sequence uses low 63 bits");
        }

        /// <summary>固定帧向量由 Python hashlib＋独立 PCG 参考计算，包含多字节 UTF8 ID。</summary>
        private static void EncounterSeedVectors()
        {
            var stream = BattleRandomStream.FromEncounter(0x0123456789abcdef, 7, "encounter/alpha");
            NumericAssert.Equal(0x8c0ab2dd65226ec6UL, stream.State, "ASCII encounter seeded state");
            NumericAssert.Equal(0xb9a1f636e67426f7UL, stream.Increment, "ASCII encounter increment");
            var context = stream.ReserveContext();
            NumericAssert.Equal(0x77f174ed954d460fUL, context.State, "four words low/high state frame");
            NumericAssert.Equal(0xc0c2d566870a025bUL, context.Increment, "four words masked sequence frame");
            NumericAssert.Equal(0x88e7f8b4U, context.NextBoundedUInt32(uint.MaxValue), "first local word");
            NumericAssert.Equal(0xdebdeba8U, context.NextBoundedUInt32(uint.MaxValue), "second local word");
            var unicode = BattleRandomStream.FromEncounter(0x0123456789abcdef, 7, "遭遇/α");
            NumericAssert.Equal(0xce5277213de45bceUL, unicode.State, "UTF8 byte length rather than char length");
            NumericAssert.Equal(0x14345e29e0faef5bUL, unicode.Increment, "UTF8 encounter increment");
            var local = unicode.ReserveContext();
            NumericAssert.Equal(0x852133f363830f6bUL, local.State, "UTF8 local seed");
            NumericAssert.Equal(0x60999ac6720534f3UL, local.Increment, "UTF8 local sequence");
            NumericAssert.Equal(0x5765a422U, local.NextBoundedUInt32(uint.MaxValue), "UTF8 local first word");
            NumericAssert.True(stream.State != BattleRandomStream.FromEncounter(
                0x0123456789abcdef, 8, "encounter/alpha").State, "ordinal participates in seed");
            NumericAssert.True(unicode.State != BattleRandomStream.FromEncounter(
                0x0123456789abcdee, 7, "遭遇/α").State, "run seed participates in seed");
            NumericAssert.Throws<ArgumentException>(() => BattleRandomStream.FromEncounter(1, 0, ""), "empty stable ID");
            NumericAssert.Throws<ArgumentException>(
                () => BattleRandomStream.FromEncounter(1, 0, "\ud800"), "invalid UTF8 identity refused");
            NumericAssert.Equal("ATF-BATTLE-RNG-v1", BattlePcg32.AlgorithmVersion, "version contract");
        }

        /// <summary>独立参考验证主流消耗、局部延迟、候选回滚及取消不归还。</summary>
        private static void ReservationAndIsolation()
        {
            var supplied = new BattlePcg32(42, 54);
            var authority = new BattleRandomStream(supplied);
            var reference = new ReferencePcg(42, 54);
            supplied.NextUInt32();
            NumericAssert.Equal(0UL, authority.WordsConsumed, "stream owns copied initial state");
            for (var contextIndex = 1; contextIndex <= 64; contextIndex++)
            {
                var stateLow = reference.NextWord();
                var stateHigh = reference.NextWord();
                var sequenceLow = reference.NextWord();
                var sequenceHigh = reference.NextWord();
                var localReference = new ReferencePcg(stateLow | ((ulong)stateHigh << 32),
                    sequenceLow | ((ulong)sequenceHigh << 32));
                var context = authority.ReserveContext();
                NumericAssert.Equal((ulong)contextIndex, context.ContextId, "stable context identity");
                NumericAssert.Equal((ulong)contextIndex * 4, authority.WordsConsumed, "reserve exactly four words");
                NumericAssert.Equal((ulong)contextIndex, authority.ReservedContexts, "reservation count");
                for (var sampleIndex = 0; sampleIndex < 8; sampleIndex++)
                {
                    NumericAssert.Equal(localReference.Bounded(10000), context.NextBoundedUInt32(10000),
                        "independently seeded local sequence");
                }
            }

            var delayed = authority.ReserveContext();
            delayed.RollProbability(4000);
            var expectedDelayed = delayed.Clone();
            for (var actionIndex = 0; actionIndex < 20; actionIndex++)
            {
                var otherAction = authority.ReserveContext();
                otherAction.RollProbability(8000);
            }

            NumericAssert.Equal(expectedDelayed.LogicalSamples, delayed.LogicalSamples, "delay sample ordinal");
            NumericAssert.Equal(expectedDelayed.State, delayed.State, "interleaving does not consume delayed action");
            NumericAssert.Equal(expectedDelayed.RollProbability(5000), delayed.RollProbability(5000), "delay continuation");
            var initial = BattleRandomStream.FromEncounter(17, 0, "retry");
            var candidate = initial.Clone();
            candidate.ReserveContext().RollProbability(5000);
            NumericAssert.Equal(0UL, initial.WordsConsumed, "discarded preview and failed transaction");
            NumericAssert.Equal(0UL, initial.ReservedContexts, "preview preserves reservation ordinal");
            var accepted = initial.Clone();
            var canceled = accepted.ReserveContext();
            var afterCancel = accepted.ReserveContext();
            NumericAssert.Equal(2UL, afterCancel.ContextId, "canceled accepted action does not return allocation");
            NumericAssert.Equal(8UL, accepted.WordsConsumed, "cancel leaves consumed four words");
            var retried = BattleRandomStream.FromEncounter(17, 0, "retry").ReserveContext();
            NumericAssert.Equal(canceled.State, retried.State, "retry reconstructs frozen encounter seed");
            NumericAssert.Equal(canceled.Increment, retried.Increment, "retry preserves sequence");
        }

        /// <summary>拒绝采样与概率诊断区分底层 word 数和逻辑抽样数。</summary>
        private static void BoundsAndProbability()
        {
            var generator = new BattlePcg32(42, 54);
            NumericAssert.Throws<ArgumentOutOfRangeException>(() => generator.NextBoundedUInt32(0), "zero bound");
            NumericAssert.Equal(0UL, generator.WordsConsumed, "invalid bound does not draw");
            var reference = new ReferencePcg(42, 54);
            var bounds = new uint[] { 1, 2, 3, 10000, 2147483649, uint.MaxValue };
            for (var sampleIndex = 0; sampleIndex < 30000; sampleIndex++)
            {
                var bound = bounds[sampleIndex % bounds.Length];
                NumericAssert.Equal(reference.Bounded(bound), generator.NextBoundedUInt32(bound), "bounded sample");
                NumericAssert.Equal(reference.Words, generator.WordsConsumed, "rejection word consumption");
            }

            NumericAssert.True(generator.WordsConsumed > 30000UL, "test actually exercises rejected words");
            var context = new BattleRandomStream(new BattlePcg32(42, 54)).ReserveContext();
            var before = context.State;
            var noChance = context.RollProbabilityDetailed(0);
            var certainty = context.RollProbabilityDetailed(10000);
            NumericAssert.True(!noChance.Succeeded && certainty.Succeeded, "probability endpoints");
            NumericAssert.True(!noChance.WasSampled && !certainty.WasSampled, "endpoints have no sample");
            NumericAssert.Equal(0UL, context.WordsConsumed, "endpoints do not consume words");
            NumericAssert.Equal(0UL, context.LogicalSamples, "endpoints do not increment ordinal");
            NumericAssert.Equal(before, context.State, "endpoints preserve state");
            NumericAssert.Throws<ArgumentOutOfRangeException>(() => context.RollProbability(-1), "negative probability");
            NumericAssert.Throws<ArgumentOutOfRangeException>(() => context.RollProbability(10001), "overfull probability");
            NumericAssert.Throws<ArgumentOutOfRangeException>(() => context.NextBoundedUInt32(0), "context zero bound");
            NumericAssert.Equal(before, context.State, "all invalid inputs rejected before draw");
            var clone = context.Clone();
            var expectedSample = clone.NextBoundedUInt32(10000);
            var roll = context.RollProbabilityDetailed(5000);
            NumericAssert.Equal(expectedSample, roll.Sample.Value, "diagnostic sample");
            NumericAssert.Equal(expectedSample < 5000, roll.Succeeded, "strict probability comparison");
            NumericAssert.Equal(1UL, roll.LogicalSampleOrdinal, "logical ordinal");
            NumericAssert.Equal(context.ContextId, roll.ContextId, "diagnostic context ID");
            NumericAssert.Equal(BattlePcg32.AlgorithmVersion, roll.AlgorithmVersion, "diagnostic version");
            NumericAssert.Equal(0UL, roll.WordsBefore, "diagnostic word start");
            NumericAssert.Equal(context.WordsConsumed, roll.WordsAfter, "diagnostic word end");
        }

        /// <summary>测试专用 BigInteger 模数参考，旋转按位拼接，不调用生产 PCG。</summary>
        private sealed class ReferencePcg
        {
            /// <summary>参考实现的 64 位模数，避免依赖宿主 unchecked 行为。</summary>
            private static readonly BigInteger Modulus = BigInteger.One << 64;
            /// <summary>参考实现当前的非负大整数状态。</summary>
            private BigInteger state;
            /// <summary>参考实现的固定奇数增量。</summary>
            private readonly BigInteger increment;
            internal ulong Words { get; private set; }

            /// <summary>独立按官方双推进顺序播种，并清零外部 word 计数。</summary>
            internal ReferencePcg(ulong initialState, ulong sequence)
            {
                increment = (new BigInteger(sequence) * 2 + 1) % Modulus;
                NextWord();
                state = (state + initialState) % Modulus;
                NextWord();
                Words = 0;
            }

            /// <summary>以大整数模数执行状态推进，并用双段拼接实现旋转。</summary>
            internal uint NextWord()
            {
                var previous = state;
                state = (previous * 6364136223846793005UL + increment) % Modulus;
                var shifted = (uint)((((previous >> 18) ^ previous) >> 27) & uint.MaxValue);
                var rotation = (int)(previous >> 59);
                var upper = shifted >> rotation;
                var lowerMask = (1UL << rotation) - 1;
                var lower = ((ulong)shifted & lowerMask) << (32 - rotation);
                Words++;
                return (uint)(upper | lower);
            }

            /// <summary>独立以 2^32 余数计算阈值，保留真实拒绝次数。</summary>
            internal uint Bounded(uint bound)
            {
                var threshold = (uint)((1UL << 32) % bound);
                while (true)
                {
                    var word = NextWord();
                    if (word >= threshold)
                    {
                        return word % bound;
                    }
                }
            }
        }
    }
}
