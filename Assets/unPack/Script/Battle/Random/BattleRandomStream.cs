using System;
using System.Security.Cryptography;
using System.Text;

namespace ATFramework.Battle
{
    /// <summary>
    /// 本场主随机流，只负责为已经接纳的根行动或有效出队 Tick 分配局部上下文。
    /// 调用者在候选副本上执行预留；整体接纳时采用副本，失败或预览直接丢弃。
    /// </summary>
    public sealed class BattleRandomStream
    {
        /// <summary>本场主流独占的 PCG；局部上下文持有各自新建的实例。</summary>
        private readonly BattlePcg32 generator;

        /// <summary>当前主流状态，便于稳定摘要和事务断言。</summary>
        public ulong State => generator.State;
        /// <summary>主流奇数增量。</summary>
        public ulong Increment => generator.Increment;
        /// <summary>主流实际消耗的 word 数；每次上下文预留增加四个。</summary>
        public ulong WordsConsumed => generator.WordsConsumed;
        /// <summary>已预留上下文数量；上下文 ID 从 1 开始。</summary>
        public ulong ReservedContexts { get; private set; }

        /// <summary>复制显式提供的初态，避免主流与外部 PCG 实例共享可变状态。</summary>
        public BattleRandomStream(BattlePcg32 initialState)
        {
            generator = (initialState ?? throw new ArgumentNullException(nameof(initialState))).Clone();
        }

        /// <summary>接管克隆状态并保留预留序号，避免复制时重新播种。</summary>
        private BattleRandomStream(BattlePcg32 generator, ulong reservedContexts)
        {
            this.generator = generator;
            ReservedContexts = reservedContexts;
        }

        /// <summary>
        /// 以 C10 固定帧的 SHA256 播种。Ordinal 从零开始，ID 使用稳定目录 ID 的原始 UTF8。
        /// UTF8 长度按字节计；遇到无效代理字符明确拒绝，不隐式替换后制造相同身份。
        /// </summary>
        public static BattleRandomStream FromEncounter(ulong runSeed, uint encounterOrdinal, string encounterId)
        {
            if (string.IsNullOrEmpty(encounterId))
            {
                throw new ArgumentException("遭遇稳定 ID 不能为空", nameof(encounterId));
            }

            var prefix = Encoding.ASCII.GetBytes(BattlePcg32.AlgorithmVersion);
            var identity = new UTF8Encoding(false, true).GetBytes(encounterId);
            var frame = new byte[checked(prefix.Length + 16 + identity.Length)];
            Buffer.BlockCopy(prefix, 0, frame, 0, prefix.Length);
            WriteUInt64LittleEndian(frame, prefix.Length, runSeed);
            WriteUInt32LittleEndian(frame, prefix.Length + 8, encounterOrdinal);
            WriteUInt32LittleEndian(frame, prefix.Length + 12, checked((uint)identity.Length));
            Buffer.BlockCopy(identity, 0, frame, prefix.Length + 16, identity.Length);
            byte[] digest;
            using (var sha256 = SHA256.Create())
            {
                digest = sha256.ComputeHash(frame);
            }

            var initialState = ReadUInt64LittleEndian(digest, 0);
            var sequence = ReadUInt64LittleEndian(digest, 8) & BattlePcg32.SequenceMask;
            return new BattleRandomStream(new BattlePcg32(initialState, sequence));
        }

        /// <summary>复制主流及预留序号，不推进原流；延迟上下文由拥有者另行 Clone。</summary>
        public BattleRandomStream Clone()
        {
            return new BattleRandomStream(generator.Clone(), ReservedContexts);
        }

        /// <summary>
        /// 顺序读取四个 uint32，前两个低位在前组成 state，后两个组成低 63 位 sequence。
        /// 即使行动没有概率效果也要调用一次；取消后不归还，事务回滚通过丢弃主流副本实现。
        /// </summary>
        public BattleRandomContext ReserveContext()
        {
            var contextId = checked(ReservedContexts + 1);
            if (generator.WordsConsumed > ulong.MaxValue - 4)
            {
                throw new OverflowException("主流随机 word 计数溢出");
            }

            var stateLow = generator.NextUInt32();
            var stateHigh = generator.NextUInt32();
            var sequenceLow = generator.NextUInt32();
            var sequenceHigh = generator.NextUInt32();
            var initialState = stateLow | ((ulong)stateHigh << 32);
            var sequence = (sequenceLow | ((ulong)sequenceHigh << 32)) & BattlePcg32.SequenceMask;
            var context = new BattleRandomContext(contextId, new BattlePcg32(initialState, sequence));
            ReservedContexts = contextId;
            return context;
        }

        /// <summary>显式小端编码，不依赖当前机器的 BitConverter 字节序。</summary>
        private static void WriteUInt32LittleEndian(byte[] bytes, int offset, uint value)
        {
            for (var index = 0; index < 4; index++)
            {
                bytes[offset + index] = unchecked((byte)(value >> (index * 8)));
            }
        }

        /// <summary>显式小端编码 RunSeed。</summary>
        private static void WriteUInt64LittleEndian(byte[] bytes, int offset, ulong value)
        {
            for (var index = 0; index < 8; index++)
            {
                bytes[offset + index] = unchecked((byte)(value >> (index * 8)));
            }
        }

        /// <summary>显式小端读取摘要的 state 与 sequence。</summary>
        private static ulong ReadUInt64LittleEndian(byte[] bytes, int offset)
        {
            var value = 0UL;
            for (var index = 0; index < 8; index++)
            {
                value |= (ulong)bytes[offset + index] << (index * 8);
            }

            return value;
        }
    }
}
