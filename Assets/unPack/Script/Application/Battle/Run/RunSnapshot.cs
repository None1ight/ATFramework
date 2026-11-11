using System.Collections.Generic;

namespace ATFramework.Application
{
    /// <summary>遭遇生命周期门禁；Active 与 Retryable 均阻止新成长。</summary>
    public enum RunEncounterPhase
    {
        None,
        Active,
        Retryable
    }

    /// <summary>成功交接后冻结的完成记录，用于追溯已消费的会话与凭证。</summary>
    public sealed class RunEncounterCompletion
    {
        /// <summary>已完成的目录遭遇 ID。</summary>
        public string EncounterId
        {
            get;
        }
        /// <summary>本次成功遭遇的零基序号；重试沿用此序号。</summary>
        public uint EncounterOrdinal
        {
            get;
        }
        /// <summary>最终取得胜利的尝试会话 ID。</summary>
        public long SessionId
        {
            get;
        }
        /// <summary>本次交接已消费的一次凭证。</summary>
        public string Credential
        {
            get;
        }

        /// <summary>仅在胜利候选准备时复制当前遭遇身份。</summary>
        internal RunEncounterCompletion(RunEncounter encounter)
        {
            EncounterId = encounter.EncounterId;
            EncounterOrdinal = encounter.EncounterOrdinal;
            SessionId = encounter.SessionId;
            Credential = encounter.Credential;
        }
    }

    /// <summary>仅保存可跨战斗延续的状态；战斗 Buff 和当前战斗资源只在 Runtime 内。</summary>
    public sealed class RunSnapshot
    {
        /// <summary>显式新建 Run 时提供的持久身份。</summary>
        public string RunId
        {
            get;
        }
        /// <summary>整次 Run 的随机根种子，核心再按遭遇身份派生本场随机流。</summary>
        public ulong Seed
        {
            get;
        }
        /// <summary>整个 Run 固定的内容版本身份。</summary>
        public string ContentId
        {
            get;
        }
        /// <summary>成长、胜利交接或显式放弃成功后递增的修订。</summary>
        public long Revision
        {
            get;
        }
        /// <summary>下一次遭遇的零基序号，仅在胜利交接时递增。</summary>
        public uint EncounterOrdinal
        {
            get;
        }
        /// <summary>按稳定来源排序的当前遗物实例集合。</summary>
        public IReadOnlyList<RunRelicInstance> Relics
        {
            get;
        }
        /// <summary>已共同接纳的遭遇完成记录。</summary>
        public IReadOnlyList<RunEncounterCompletion> CompletedEncounters
        {
            get;
        }

        /// <summary>由协调器复制持久集合，候选接纳前不会暴露为当前状态。</summary>
        internal RunSnapshot(
            string runId,
            ulong seed,
            string contentId,
            long revision,
            uint encounterOrdinal,
            IEnumerable<RunRelicInstance> relics,
            IEnumerable<RunEncounterCompletion> completions)
        {
            RunId = runId;
            Seed = seed;
            ContentId = contentId;
            Revision = revision;
            EncounterOrdinal = encounterOrdinal;
            Relics = RunFrozen.Copy(relics);
            CompletedEncounters = RunFrozen.Copy(completions);
        }
    }
}
