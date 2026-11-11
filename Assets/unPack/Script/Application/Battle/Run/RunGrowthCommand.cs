using System;

namespace ATFramework.Application
{
    /// <summary>战斗外显式成长操作；失败待重试期间同样禁止新操作。</summary>
    public enum RunGrowthKind
    {
        GrantRelic,
        UpgradeRelic,
        RemoveRelic
    }

    /// <summary>命令身份覆盖全部输入，包括双方预期修订；重放按完整输入比较。</summary>
    public sealed class RunGrowthCommand
    {
        /// <summary>调用方提供的幂等 ID；同 ID 的全部输入必须保持相同。</summary>
        public string CommandId
        {
            get;
        }
        /// <summary>应用命令前必须匹配的 Run 修订。</summary>
        public long ExpectedRunRevision
        {
            get;
        }
        /// <summary>应用命令前必须匹配的 Party 修订。</summary>
        public long ExpectedPartyRevision
        {
            get;
        }
        /// <summary>授予、升级或移除；未定义枚举值在应用时拒绝。</summary>
        public RunGrowthKind Kind
        {
            get;
        }
        /// <summary>遗物持有者，必须对应当前 Party 的持久身份。</summary>
        public string PersistentActorId
        {
            get;
        }
        /// <summary>授予时创建、升级和移除时精确匹配的实例 ID。</summary>
        public string RelicInstanceId
        {
            get;
        }
        /// <summary>实例对应的冻结遗物定义 ID。</summary>
        public string RelicId
        {
            get;
        }
        /// <summary>授予或升级的目标等级；移除时仍参与完整输入幂等比较。</summary>
        public int Level
        {
            get;
        }

        /// <summary>保存完整输入；修订、等级和操作是否合法由 Run 准备阶段统一判断。</summary>
        public RunGrowthCommand(
            string commandId,
            long expectedRunRevision,
            long expectedPartyRevision,
            RunGrowthKind kind,
            string persistentActorId,
            string relicInstanceId,
            string relicId,
            int level = 1)
        {
            RunFrozen.RequireId(commandId, nameof(commandId));
            RunFrozen.RequireId(persistentActorId, nameof(persistentActorId));
            RunFrozen.RequireId(relicInstanceId, nameof(relicInstanceId));
            RunFrozen.RequireId(relicId, nameof(relicId));
            CommandId = commandId;
            ExpectedRunRevision = expectedRunRevision;
            ExpectedPartyRevision = expectedPartyRevision;
            Kind = kind;
            PersistentActorId = persistentActorId;
            RelicInstanceId = relicInstanceId;
            RelicId = relicId;
            Level = level;
        }

        /// <summary>比较所有输入字段，防止重用命令身份提交另一笔成长。</summary>
        internal bool HasSameInput(RunGrowthCommand other)
        {
            return other != null && CommandId == other.CommandId
                && ExpectedRunRevision == other.ExpectedRunRevision
                && ExpectedPartyRevision == other.ExpectedPartyRevision
                && Kind == other.Kind && PersistentActorId == other.PersistentActorId
                && RelicInstanceId == other.RelicInstanceId && RelicId == other.RelicId
                && Level == other.Level;
        }
    }

    /// <summary>命令的永久回执；接受和拒绝均缓存，重放返回原回执及当时快照。</summary>
    public sealed class RunGrowthResult
    {
        /// <summary>该命令是否已共同接纳 Run 和 Party 候选。</summary>
        public bool Accepted
        {
            get;
        }
        /// <summary>拒绝原因代码；成功时为空字符串。</summary>
        public string Reason
        {
            get;
        }
        /// <summary>本回执对应的完整命令输入。</summary>
        public RunGrowthCommand Command
        {
            get;
        }
        /// <summary>首次处理命令后的 Run 快照；重放不会替换为当前快照。</summary>
        public RunSnapshot Run
        {
            get;
        }
        /// <summary>首次处理命令后的 Party 快照；可用于核对原始修订。</summary>
        public PartySnapshot Party
        {
            get;
        }

        /// <summary>由协调器在共同门禁内创建，供后续相同输入原样返回。</summary>
        internal RunGrowthResult(
            bool accepted, string reason, RunGrowthCommand command, RunSnapshot run, PartySnapshot party)
        {
            Accepted = accepted;
            Reason = reason ?? "";
            Command = command;
            Run = run;
            Party = party;
        }
    }
}
