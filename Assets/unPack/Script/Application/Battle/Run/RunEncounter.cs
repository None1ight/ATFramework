using System.Collections.Generic;
using ATFramework.Battle;

namespace ATFramework.Application
{
    /// <summary>只读入场凭证；每次重试创建新 Runtime 和会话凭证，复用同一冻结初态。</summary>
    public sealed class RunEncounter
    {
        /// <summary>入场时捕获的 Run 身份。</summary>
        public string RunId => Capture.Run.RunId;
        /// <summary>入场时冻结的完整内容身份。</summary>
        public string ContentId => Capture.Catalog.ContentId;
        /// <summary>本次使用的目录遭遇 ID。</summary>
        public string EncounterId => Capture.Definition.EncounterId;
        /// <summary>零基遭遇序号；失败重试时保持相同。</summary>
        public uint EncounterOrdinal => Capture.Run.EncounterOrdinal;
        /// <summary>交给核心随机流的 Run 根种子。</summary>
        public ulong Seed => Capture.Run.Seed;
        /// <summary>本场有效所要求的 Run 修订。</summary>
        public long RunRevision => Capture.Run.Revision;
        /// <summary>本场有效所要求的 Party 修订。</summary>
        public long PartyRevision => Capture.Party.Revision;
        /// <summary>本次尝试的会话 ID，重试必须使用新 ID。</summary>
        public long SessionId
        {
            get;
        }
        /// <summary>本次尝试的一次交接凭证，重试与放弃使旧凭证失效。</summary>
        public string Credential
        {
            get;
        }
        /// <summary>首次入场捕获的不可变初态；所有重试复用同一对象。</summary>
        public BattleInitialSnapshot Initial => Capture.Initial;
        /// <summary>本场唯一战斗事实来源；只有该实例的真实终局结果可交接。</summary>
        public BattleRuntime Runtime
        {
            get;
        }

        /// <summary>创建本凭证的协调器，用引用身份隔离其他 Run。</summary>
        internal RunState Owner
        {
            get;
        }
        /// <summary>本遭遇及全部重试共享的冻结输入。</summary>
        internal RunEncounterCapture Capture
        {
            get;
        }

        /// <summary>准备 Runtime 成功后创建尝试对象，随后原子绑定 Party。</summary>
        internal RunEncounter(
            RunState owner, RunEncounterCapture capture, long sessionId,
            string credential, BattleRuntime runtime)
        {
            Owner = owner;
            Capture = capture;
            SessionId = sessionId;
            Credential = credential;
            Runtime = runtime;
        }
    }

    /// <summary>首次入场的完整输入包；仅准备时填写，重试不重新装配贡献或读取目录。</summary>
    internal sealed class RunEncounterCapture
    {
        /// <summary>持有冻结目录的引用，防止重导后的新目录影响本遭遇。</summary>
        internal RunContentCatalog Catalog;
        /// <summary>冻结遭遇布局及持久队员映射。</summary>
        internal RunEncounterDefinition Definition;
        /// <summary>入场的 Run 快照，同时用作后续修订和引用校验。</summary>
        internal RunSnapshot Run;
        /// <summary>入场的 Party 快照，固定重试资源和预期修订。</summary>
        internal PartySnapshot Party;
        /// <summary>已安装一次永久贡献的完整战斗初态。</summary>
        internal BattleInitialSnapshot Initial;
        /// <summary>本场 ActorId 到持久队员身份的只读映射。</summary>
        internal IReadOnlyDictionary<int, string> Bindings;
        /// <summary>移除战斗临时贡献后用于回写的持续上限。</summary>
        internal IReadOnlyDictionary<string, PartyResourceLimit> PersistentLimits;
        /// <summary>供全部重试复用的空间端口，调用方应保持本场几何规则稳定。</summary>
        internal IBattleSpace Space;
        /// <summary>已冻结的效果处理器注册表。</summary>
        internal BattleEffectRegistry Effects;
    }

    /// <summary>入场或重试回执；拒绝时不绑定 Party，也不占用本次会话 ID。</summary>
    public sealed class RunEncounterReply
    {
        /// <summary>Runtime 和 Party 绑定是否均已准备成功。</summary>
        public bool Accepted
        {
            get;
        }
        /// <summary>拒绝原因代码；成功时为空字符串。</summary>
        public string Reason
        {
            get;
        }
        /// <summary>成功创建的尝试凭证；拒绝时为空。</summary>
        public RunEncounter Encounter
        {
            get;
        }

        /// <summary>封装本次入场结果，供应用层选择继续或显示拒绝原因。</summary>
        internal RunEncounterReply(bool accepted, string reason = "", RunEncounter encounter = null)
        {
            Accepted = accepted;
            Reason = reason ?? "";
            Encounter = encounter;
        }
    }

    /// <summary>失败报告、放弃或胜利接纳的回执，携带操作完成时的双方快照。</summary>
    public sealed class RunChangeResult
    {
        /// <summary>生命周期操作是否被当前凭证接纳。</summary>
        public bool Accepted
        {
            get;
        }
        /// <summary>拒绝原因代码；成功时为空字符串。</summary>
        public string Reason
        {
            get;
        }
        /// <summary>操作返回时对应的持久 Run 快照。</summary>
        public RunSnapshot Run
        {
            get;
        }
        /// <summary>操作返回时对应的持久 Party 快照。</summary>
        public PartySnapshot Party
        {
            get;
        }

        /// <summary>在共同门禁内捕获回执，不依赖后续通知中的重入状态。</summary>
        internal RunChangeResult(bool accepted, string reason, RunSnapshot run, PartySnapshot party)
        {
            Accepted = accepted;
            Reason = reason ?? "";
            Run = run;
            Party = party;
        }
    }

    /// <summary>双方待接纳快照；准备不消费凭证，接纳时再次验证修订、会话和结果身份。</summary>
    public sealed class RunVictoryPreparation
    {
        /// <summary>候选是否已通过全部准备校验；尚未写入持久状态。</summary>
        public bool Accepted
        {
            get;
        }
        /// <summary>准备拒绝原因；成功时为空字符串。</summary>
        public string Reason
        {
            get;
        }
        /// <summary>待接纳的 Run 候选；拒绝时为空。</summary>
        public RunSnapshot Run
        {
            get;
        }
        /// <summary>待接纳的 Party 候选；拒绝时为空。</summary>
        public PartySnapshot Party => PartyChange?.Next;
        /// <summary>候选所属的精确尝试对象，不能转交其他会话。</summary>
        public RunEncounter Encounter
        {
            get;
        }

        /// <summary>候选所有者，接纳时按引用验证。</summary>
        internal RunState Owner
        {
            get;
        }
        /// <summary>含预期快照、绑定和消费记录的 Party 候选。</summary>
        internal PartyPreparedChange PartyChange
        {
            get;
        }
        /// <summary>准备时的真实终局结果，接纳前再次核对 Runtime 身份。</summary>
        internal BattleResult Result
        {
            get;
        }

        /// <summary>封装通过校验的双方候选，或仅记录拒绝原因。</summary>
        internal RunVictoryPreparation(
            RunState owner, RunEncounter encounter, string reason,
            RunSnapshot run = null, PartyPreparedChange partyChange = null, BattleResult result = null)
        {
            Owner = owner;
            Encounter = encounter;
            Reason = reason ?? "";
            Accepted = Reason.Length == 0;
            Run = run;
            PartyChange = partyChange;
            Result = result;
        }
    }
}
