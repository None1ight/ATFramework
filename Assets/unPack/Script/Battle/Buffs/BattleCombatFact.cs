using System;
using System.Collections.Generic;
using System.Text;

namespace ATFramework.Battle
{
    /// <summary>
    /// 已落地战斗事实的分类，供反应触发器选择对应的结果。
    /// </summary>
    public enum BattleCombatFactKind
    {
        /// <summary>伤害结果，实际量记录目标的 HP 减少量。</summary>
        Damage,

        /// <summary>治疗结果，实际量记录目标的 HP 增加量。</summary>
        Heal,

        /// <summary>成功施加 Buff 的结果，数量沿用本次请求的层数。</summary>
        BuffApplied,

        /// <summary>角色死亡清理完成后发布的事实。</summary>
        ActorDied
    }

    /// <summary>
    /// 冻结一个已落地结果的因果身份、数量和前后视图，供反应条件和外部观察者读取。
    /// 创建后不再回读可变 World；集合归属与事实序号由当前结算工作维护。
    /// </summary>
    public sealed class BattleCombatFact
    {
        /// <summary>当前战斗内递增的事实序号，与表现事件序号分别维护。</summary>
        public long Sequence
        {
            get;
        }

        /// <summary>因果根标识；同根反应用它约束每根仅执行一次的绑定。</summary>
        public string RootId
        {
            get;
        }

        /// <summary>直接触发本事实的父事实序号；根事实为空。</summary>
        public long? ParentSequence
        {
            get;
        }

        /// <summary>相对因果根的反应深度，根效果从零开始。</summary>
        public int Depth
        {
            get;
        }

        /// <summary>是否允许本事实继续进入反应规则考察。</summary>
        public bool CanTrigger
        {
            get;
        }

        /// <summary>已落地结果的分类，用于触发器匹配和实际量解释。</summary>
        public BattleCombatFactKind Kind
        {
            get;
        }

        /// <summary>归属伤害或效果的来源角色 ID；环境来源可为空。</summary>
        public int? SourceActorId
        {
            get;
        }

        /// <summary>产生此结果的反应规则持有者 ID；没有规则持有者时为空。</summary>
        public int? RuleOwnerActorId
        {
            get;
        }

        /// <summary>目标角色 ID，由结果落地后的目标视图取得。</summary>
        public int TargetActorId
        {
            get;
        }

        /// <summary>产生本结果的来源身份，保留贡献、Buff 或反应的归属。</summary>
        public BattleSourceIdentity SourceIdentity
        {
            get;
        }

        /// <summary>效果在能力、Buff 或反应链中的定位路径。</summary>
        public string EffectPath
        {
            get;
        }

        /// <summary>内容定义提供的诊断来源；未提供时为空字符串。</summary>
        public string Origin
        {
            get;
        }

        /// <summary>实际落地的波次；原始结果为零，后续任务逐波递增。</summary>
        public int Wave
        {
            get;
        }

        /// <summary>产生结果的反应规则 ID；没有反应规则时为空字符串。</summary>
        public string RuleId
        {
            get;
        }

        /// <summary>产生结果的本场反应绑定 ID；非绑定结果为空。</summary>
        public long? BindingId
        {
            get;
        }

        /// <summary>结果所携带的真实来源句柄，不从效果路径反推。</summary>
        public string SourceHandle
        {
            get;
        }

        /// <summary>已知的来源 Buff 实例 ID；未提供时为空。</summary>
        public long? BuffInstanceId
        {
            get;
        }

        /// <summary>生成本事实的成功准入链；仅候选内部用于冻结预算诊断。</summary>
        internal readonly BattleBudgetCausalPath CausalPath;

        /// <summary>请求的 HP 数量或 Buff 层数；死亡事实为零。</summary>
        public int RequestedAmount
        {
            get;
        }

        /// <summary>伤害或治疗的实际 HP 变化量；Buff 沿用请求层数，死亡事实为零。</summary>
        public int ActualAmount
        {
            get;
        }

        /// <summary>仅伤害事实返回实际损血量，其他分类返回零。</summary>
        public int ActualHpLoss => Kind == BattleCombatFactKind.Damage ? ActualAmount : 0;

        /// <summary>效果计算阶段是否将本结果标记为暴击。</summary>
        public bool IsCritical
        {
            get;
        }

        /// <summary>本次伤害是否使目标从存活变为死亡。</summary>
        public bool IsLethal
        {
            get;
        }

        /// <summary>结果落地前的来源视图；没有可捕获来源时可为空。</summary>
        public ActorViewSnapshot SourceBefore
        {
            get;
        }

        /// <summary>结果落地后的来源视图；没有可捕获来源时可为空。</summary>
        public ActorViewSnapshot SourceAfter
        {
            get;
        }

        /// <summary>结果落地前的目标视图，供前置时刻条件读取。</summary>
        public ActorViewSnapshot TargetBefore
        {
            get;
        }

        /// <summary>结果落地后的目标视图，供后置时刻条件读取。</summary>
        public ActorViewSnapshot TargetAfter
        {
            get;
        }

        /// <summary>
        /// 接收结算器已分配的因果信息和前后视图，冻结为只读事实。
        /// 目标后视图必须存在，空效果路径和内容来源统一保存为空字符串。
        /// </summary>
        internal BattleCombatFact(
            long sequence,
            string rootId,
            long? parentSequence,
            int depth,
            bool canTrigger,
            BattleCombatFactKind kind,
            int? sourceActorId,
            int? ruleOwnerActorId,
            BattleSourceIdentity sourceIdentity,
            string effectPath,
            string origin,
            int requestedAmount,
            int actualAmount,
            bool critical,
            bool lethal,
            ActorViewSnapshot sourceBefore,
            ActorViewSnapshot sourceAfter,
            ActorViewSnapshot targetBefore,
            ActorViewSnapshot targetAfter,
            BattleOutcomeOrigin attribution = null,
            int wave = 0
        )
        {
            Sequence = sequence;
            RootId = rootId;
            ParentSequence = parentSequence;
            Depth = depth;
            CanTrigger = canTrigger;
            Kind = kind;
            SourceActorId = sourceActorId;
            RuleOwnerActorId = ruleOwnerActorId;
            TargetActorId = targetAfter.ActorId;
            SourceIdentity = sourceIdentity;
            EffectPath = effectPath ?? "";
            Origin = origin ?? "";
            Wave = wave;
            RuleId = attribution?.RuleId ?? "";
            BindingId = attribution?.BindingId;
            SourceHandle = attribution?.SourceHandle ?? "";
            BuffInstanceId = attribution?.BuffInstanceId;
            CausalPath = attribution?.CausalPath;
            RequestedAmount = requestedAmount;
            ActualAmount = actualAmount;
            IsCritical = critical;
            IsLethal = lethal;
            SourceBefore = sourceBefore;
            SourceAfter = sourceAfter;
            TargetBefore = targetBefore;
            TargetAfter = targetAfter;
        }
    }

    /// <summary>冻结一个因果根或整个候选在拒绝位置的消耗；计数包含已经开始的超限尝试。</summary>
    public sealed class BattleBudgetConsumption
    {
        /// <summary>根消耗使用根事件 ID；候选累计消耗使用 WorkId。</summary>
        public string RootId
        {
            get;
        }

        /// <summary>已考察的绑定数，包含触发器不匹配的绑定。</summary>
        public int Inspections
        {
            get;
        }

        /// <summary>通过深度检查后尝试预留的反应数，包含准入数量超限的尝试。</summary>
        public int Admissions
        {
            get;
        }

        /// <summary>进入落地入口的结果数，包含随后被存活门禁跳过的结果。</summary>
        public int Outcomes
        {
            get;
        }

        /// <summary>观察到的最大深度，包含被深度预算拒绝的下一波。</summary>
        public int MaxDepth
        {
            get;
        }

        /// <summary>复制当前计数；构造后不再关联候选中的可变计数器。</summary>
        internal BattleBudgetConsumption(string rootId, int inspections, int admissions, int outcomes, int maxDepth)
        {
            RootId = rootId;
            Inspections = inspections;
            Admissions = admissions;
            Outcomes = outcomes;
            MaxDepth = maxDepth;
        }
    }

    /// <summary>冻结一种普通跳过原因的累计次数；不把跳过视为预算拒绝。</summary>
    public sealed class BattleBudgetSkipCount
    {
        /// <summary>由运行时固定原因集合提供的名称，不使用内容 ID 动态扩充原因集合。</summary>
        public string Reason
        {
            get;
        }

        /// <summary>本候选发生该原因的次数，包括未保留为样本的跳过。</summary>
        public int Count
        {
            get;
        }

        /// <summary>保存一次按原因汇总的冻结计数。</summary>
        internal BattleBudgetSkipCount(string reason, int count)
        {
            Reason = reason;
            Count = count;
        }
    }

    /// <summary>预算失败时冻结的普通跳过样本；样本数受反应准入上限约束。</summary>
    public sealed class BattleBudgetSkipSample
    {
        /// <summary>实际命中的跳过门禁名称。</summary>
        public string Reason
        {
            get;
        }

        /// <summary>发生跳过的根事件 ID。</summary>
        public string RootId
        {
            get;
        }

        /// <summary>当时的检查或落地位置。</summary>
        public string FailureSite
        {
            get;
        }

        /// <summary>触发本次检查的事实序号；没有触发事实时为空。</summary>
        public long? FactSequence
        {
            get;
        }

        /// <summary>当时实际处理的波次。</summary>
        public int Wave
        {
            get;
        }

        /// <summary>被跳过的规则持有者；非规则结果可为空。</summary>
        public int? OwnerActorId
        {
            get;
        }

        /// <summary>实际规则 ID；非规则结果为空字符串。</summary>
        public string RuleId
        {
            get;
        }

        /// <summary>实际绑定 ID；非绑定结果为空。</summary>
        public long? BindingId
        {
            get;
        }

        /// <summary>从候选中保留的值类型现场复制可公开的只读字段。</summary>
        internal BattleBudgetSkipSample(string reason, BattleBudgetSite site)
        {
            Reason = reason;
            RootId = site.RootId;
            FailureSite = site.FailureSite;
            FactSequence = site.TriggerFact?.Sequence;
            Wave = site.Wave;
            OwnerActorId = site.OwnerActorId;
            RuleId = site.RuleId ?? "";
            BindingId = site.BindingId;
        }
    }

    /// <summary>
    /// 冻结内容预算失败的真实现场、失败根父链及分根和候选累计消耗。
    /// Origin 原样保留调用方提供的表、记录、字段和可选工作簿坐标；Core 不依赖内容层或反推坐标。
    /// </summary>
    public sealed class BattleBudgetDiagnostic
    {
        /// <summary>原样保留入场定义的 Version；内容加载器在该字段保存内容 hash，未提供时为空字符串。</summary>
        public string ContentId
        {
            get;
        }

        /// <summary>一次行动或时间轴步骤的工作 ID，与单个原始事实的 RootId 分开。</summary>
        public string WorkId
        {
            get;
        }

        /// <summary>发生本次超限尝试时正在处理的因果根标识。</summary>
        public string RootId
        {
            get;
        }

        /// <summary>超限预算的名称，区分规则考察、反应深度、准入数和效果结果数。</summary>
        public string Budget
        {
            get;
        }

        /// <summary>触发超限检查的规则或效果路径。</summary>
        public string EffectPath
        {
            get;
        }

        /// <summary>触发超限检查的内容诊断来源。</summary>
        public string Origin
        {
            get;
        }

        /// <summary>对应预算允许的最大值，等于上限时仍可通过检查。</summary>
        public int Limit
        {
            get;
        }

        /// <summary>本次检查尝试使用的数量或深度。</summary>
        public int Attempted
        {
            get;
        }

        /// <summary>本次预算检查已尝试使用的数量或深度，与兼容字段 Attempted 相同。</summary>
        public int Used => Attempted;

        /// <summary>当前拒绝位置，区分规则考察、反应准入、附加效果准入与效果落地。</summary>
        public string FailureSite
        {
            get;
        }

        /// <summary>失败位置的实际或即将执行波次；准入失败记录被拒绝的下一波。</summary>
        public int Wave
        {
            get;
        }

        /// <summary>失败位置的因果深度；深度拒绝保留尝试值，不回退到父事实深度。</summary>
        public int Depth
        {
            get;
        }

        /// <summary>正在考察的已落地事实序号；尚未生成事实的准入或落地失败为空。</summary>
        public long? FactSequence
        {
            get;
        }

        /// <summary>失败位置的直接父事实序号；规则考察使用当前事实已有的父序号。</summary>
        public long? ParentSequence
        {
            get;
        }

        /// <summary>触发本次考察、准入或派生落地的事实；原始效果落地前为空。</summary>
        public BattleCombatFact TriggerFact
        {
            get;
        }

        /// <summary>与 ParentSequence 对应的已落地父事实；原始根或未保留事实时为空。</summary>
        public BattleCombatFact ParentFact
        {
            get;
        }

        /// <summary>实际规则持有者 ID；原始能力或无规则归属的结果为空。</summary>
        public int? OwnerActorId
        {
            get;
        }

        /// <summary>本次反应或结果的实际来源角色，与 TriggerFact.SourceActorId 分别表示。</summary>
        public int? SourceActorId
        {
            get;
        }

        /// <summary>单个落地目标或唯一准入目标；尚未选择目标或存在多个目标时为空。</summary>
        public int? TargetActorId
        {
            get;
        }

        /// <summary>本次准入选定的完整目标集合；规则考察阶段尚未选目标时为空集合。</summary>
        public IReadOnlyList<int> TargetActorIds
        {
            get;
        }

        /// <summary>正在处理的实际规则 ID；附加效果保留其上游规则，无规则时为空字符串。</summary>
        public string RuleId
        {
            get;
        }

        /// <summary>实际反应绑定 ID，不以同名规则替代。</summary>
        public long? BindingId
        {
            get;
        }

        /// <summary>实际绑定或结果的来源句柄，不从触发事实的来源角色推断。</summary>
        public string SourceHandle
        {
            get;
        }

        /// <summary>已知的实际来源 Buff 实例 ID；永久贡献或未提供时为空。</summary>
        public long? BuffInstanceId
        {
            get;
        }

        /// <summary>本次规则或结果的结构化来源身份；仅失败冻结时才为考察中的绑定构造。</summary>
        public BattleSourceIdentity SourceIdentity
        {
            get;
        }

        /// <summary>失败根从原始事实到当前触发事实的有序父链，不混入其他根或同根旁支。</summary>
        public IReadOnlyList<BattleCombatFact> Facts
        {
            get;
        }

        /// <summary>父事实未保留或达到有界追溯上限时为 true，不把缺失链声称为完整链。</summary>
        public bool FactsTruncated
        {
            get;
        }

        /// <summary>失败根已成功准入的因果路径；当前被拒节点由 EffectPath 单独定位。</summary>
        public IReadOnlyList<string> Chain
        {
            get;
        }

        /// <summary>失败根在当前拒绝位置的消耗，包含该根的超限尝试。</summary>
        public BattleBudgetConsumption RootUsage
        {
            get;
        }

        /// <summary>整个候选的累计消耗；跨根共享的上限按此计数检查。</summary>
        public BattleBudgetConsumption CandidateUsage
        {
            get;
        }

        /// <summary>本工作各根的消耗，按首次观察该根的顺序冻结。</summary>
        public IReadOnlyList<BattleBudgetConsumption> RootUsages
        {
            get;
        }

        /// <summary>普通跳过的按原因计数，原因名称按 Ordinal 排序。</summary>
        public IReadOnlyList<BattleBudgetSkipCount> SkipCounts
        {
            get;
        }

        /// <summary>按发生顺序保留的普通跳过样本，最多 MaxReactionAdmissions 条。</summary>
        public IReadOnlyList<BattleBudgetSkipSample> SkipSamples
        {
            get;
        }

        /// <summary>存在未保留为样本的普通跳过时为 true；SkipCounts 仍包含其次数。</summary>
        public bool SkipSamplesTruncated
        {
            get;
        }

        /// <summary>
        /// 捕获超限现场并复制路径集合，使后续工作状态变化不会改写本次诊断。
        /// </summary>
        internal BattleBudgetDiagnostic(
            string rootId,
            string budget,
            string effectPath,
            string origin,
            int limit,
            int attempted,
            IEnumerable<string> chain
        )
        {
            RootId = rootId;
            Budget = budget;
            EffectPath = effectPath ?? "";
            Origin = origin ?? "";
            Limit = limit;
            Attempted = attempted;
            Chain = Frozen.Copy(chain);
            ContentId = "";
            WorkId = rootId;
            FailureSite = "";
            RuleId = "";
            SourceHandle = "";
            TargetActorIds = Array.Empty<int>();
            Facts = Array.Empty<BattleCombatFact>();
            RootUsage = new BattleBudgetConsumption(rootId, 0, 0, 0, 0);
            CandidateUsage = RootUsage;
            RootUsages = Frozen.Copy(new[] { RootUsage });
            SkipCounts = Array.Empty<BattleBudgetSkipCount>();
            SkipSamples = Array.Empty<BattleBudgetSkipSample>();
        }

        /// <summary>仅在超限时复制有界现场、父链与计数，正常路径不创建公开诊断对象。</summary>
        internal BattleBudgetDiagnostic(BattleWorkBudget work, string budget, int limit, int attempted)
            : this(work.Site.RootId, budget, work.Site.Path, work.Site.Origin, limit, attempted, work.FreezeChain())
        {
            var site = work.Site;
            ContentId = work.ContentId;
            WorkId = work.RootId;
            FailureSite = site.FailureSite;
            Wave = site.Wave;
            Depth = site.Depth;
            FactSequence = site.FactSequence;
            ParentSequence = site.ParentSequence;
            TriggerFact = site.TriggerFact;
            ParentFact = work.FindFact(site.ParentSequence);
            OwnerActorId = site.OwnerActorId;
            SourceActorId = site.SourceActorId;
            TargetActorId = site.TargetActorId;
            if (site.Targets != null)
            {
                TargetActorIds = Frozen.Copy(site.Targets);
            }
            else if (site.TargetActorId.HasValue)
            {
                TargetActorIds = Frozen.Copy(new[] { site.TargetActorId.Value });
            }
            RuleId = site.RuleId ?? "";
            BindingId = site.BindingId;
            SourceHandle = site.SourceHandle ?? "";
            BuffInstanceId = site.BuffInstanceId;
            SourceIdentity = site.SourceIdentity;
            if (SourceIdentity == null && site.BindingId.HasValue && site.OwnerActorId.HasValue)
            {
                SourceIdentity = BattleSourceIdentity.Reaction(site.OwnerActorId.Value, SourceHandle, RuleId);
            }

            Facts = work.FreezeFacts(out var truncated);
            FactsTruncated = truncated;
            RootUsages = work.FreezeRoots();
            foreach (var usage in RootUsages)
            {
                if (usage.RootId == RootId)
                {
                    RootUsage = usage;
                    break;
                }
            }

            CandidateUsage = new BattleBudgetConsumption(
                WorkId, work.Inspections, work.Admissions, work.Outcomes, work.MaxDepth);
            SkipCounts = work.FreezeSkipCounts();
            SkipSamples = work.FreezeSkipSamples();
            SkipSamplesTruncated = work.SkipCount > SkipSamples.Count;
        }

        /// <summary>
        /// 按固定字段顺序生成异常消息，保留根、尝试值、路径和准入链。
        /// </summary>
        public override string ToString()
        {
            var text = new StringBuilder();
            text.Append("Root=").Append(RootId).Append("; Budget=").Append(Budget)
                .Append("; ").Append(Attempted).Append('/').Append(Limit)
                .Append("; Path=").Append(EffectPath).Append("; Origin=").Append(Origin)
                .Append("; Chain=").Append(string.Join(" -> ", Chain))
                .Append("; Content=").Append(ContentId).Append("; Work=").Append(WorkId)
                .Append("; Used=").Append(Attempted).Append("; Limit=").Append(Limit)
                .Append("; Site=").Append(FailureSite).Append("; Wave=").Append(Wave).Append("; Depth=").Append(Depth)
                .Append("; Fact=").Append(FactSequence).Append("; Parent=").Append(ParentSequence)
                .Append("; Owner=").Append(OwnerActorId).Append("; Source=").Append(SourceActorId)
                .Append("; Targets=").Append(string.Join(",", TargetActorIds))
                .Append("; Rule=").Append(RuleId).Append("; Binding=").Append(BindingId)
                .Append("; SourceHandle=").Append(SourceHandle).Append("; BuffInstance=").Append(BuffInstanceId)
                .Append("; SourceIdentity=").Append(SourceIdentity?.Key);
            foreach (var usage in RootUsages)
            {
                text.Append("; RootUsage[").Append(usage.RootId).Append("]=")
                    .Append(usage.Inspections).Append('/').Append(usage.Admissions).Append('/')
                    .Append(usage.Outcomes).Append('/').Append(usage.MaxDepth);
            }

            text.Append("; CandidateUsage=").Append(CandidateUsage.Inspections).Append('/')
                .Append(CandidateUsage.Admissions).Append('/').Append(CandidateUsage.Outcomes)
                .Append('/').Append(CandidateUsage.MaxDepth).Append("; Facts=");
            foreach (var fact in Facts)
            {
                text.Append('[').Append(fact.Sequence).Append("<-").Append(fact.ParentSequence)
                    .Append(':').Append(fact.EffectPath).Append(']');
            }

            return text.Append("; FactsTruncated=").Append(FactsTruncated)
                .Append("; SkipSamplesTruncated=").Append(SkipSamplesTruncated).ToString();
        }
    }

    /// <summary>
    /// 表示内容结算工作超出预算，由调用入口决定丢弃候选、标记估计不可用或进入故障状态。
    /// </summary>
    public sealed class BattleBudgetExceededException : Exception
    {
        /// <summary>本次超限尝试的结构化诊断，与异常消息对应。</summary>
        public BattleBudgetDiagnostic Diagnostic
        {
            get;
        }

        /// <summary>
        /// 使用同一份冻结诊断构造异常消息，并保留结构化字段供调用方读取。
        /// </summary>
        internal BattleBudgetExceededException(BattleBudgetDiagnostic diagnostic) : base(diagnostic.ToString())
        {
            Diagnostic = diagnostic;
        }
    }

    /// <summary>一次成功准入的因果节点；只连接真实父链，数量受 MaxReactionAdmissions 约束。</summary>
    internal sealed class BattleBudgetCausalPath
    {
        /// <summary>触发当前准入的上一节点；根事实触发的第一条准入为空。</summary>
        internal readonly BattleBudgetCausalPath Parent;

        /// <summary>此次成功准入的规则或附加效果路径。</summary>
        internal readonly string Path;

        /// <summary>连接已成功预留预算的节点，不记录被拒绝的下一节点。</summary>
        internal BattleBudgetCausalPath(BattleBudgetCausalPath parent, string path)
        {
            Parent = parent;
            Path = path;
        }
    }

    /// <summary>当前预算检查的值类型现场；正常路径复用已有事实、目标集合和来源引用。</summary>
    internal struct BattleBudgetSite
    {
        /// <summary>当前失败位置所属的根事件 ID。</summary>
        internal string RootId;
        /// <summary>当前检查阶段，由调用点给出固定名称。</summary>
        internal string FailureSite;
        /// <summary>当前规则或效果路径。</summary>
        internal string Path;
        /// <summary>调用点提供的真实内容来源，保持原文。</summary>
        internal string Origin;
        /// <summary>当前或下一波次，由结算器和准入器设置。</summary>
        internal int Wave;
        /// <summary>当前检查的因果深度。</summary>
        internal int Depth;
        /// <summary>正在考察的已落地事实序号；未落地结果为空。</summary>
        internal long? FactSequence;
        /// <summary>检查位置的直接父事实序号。</summary>
        internal long? ParentSequence;
        /// <summary>触发当前位置的已有不可变事实。</summary>
        internal BattleCombatFact TriggerFact;
        /// <summary>当前规则实际持有者。</summary>
        internal int? OwnerActorId;
        /// <summary>本次任务实际来源角色，与触发事实来源分别传递。</summary>
        internal int? SourceActorId;
        /// <summary>唯一选定目标或正在落地的目标。</summary>
        internal int? TargetActorId;
        /// <summary>已选择的任务目标；不在正常路径复制集合。</summary>
        internal IReadOnlyList<int> Targets;
        /// <summary>当前真实规则 ID，非规则结果可为空。</summary>
        internal string RuleId;
        /// <summary>当前本场绑定 ID，非绑定结果可为空。</summary>
        internal long? BindingId;
        /// <summary>当前绑定或结果携带的真实来源句柄。</summary>
        internal string SourceHandle;
        /// <summary>已知的来源 Buff 实例 ID。</summary>
        internal long? BuffInstanceId;
        /// <summary>已有的结构化来源；绑定考察阶段延迟至失败时构造。</summary>
        internal BattleSourceIdentity SourceIdentity;
        /// <summary>当前位置之前成功准入的真实因果路径。</summary>
        internal BattleBudgetCausalPath CausalPath;
    }

    /// <summary>
    /// 维护一次行动或时间轴工作中的累计预算、分根消耗和有序事实。
    /// 正常路径只保存有界计数和因果引用；超限时才冻结公开诊断，不接纳失败候选中的任何状态。
    /// </summary>
    internal sealed class BattleWorkBudget
    {
        /// <summary>一次行动或时间轴工作 ID；兼容名称保留，不能代替具体原始事实的根 ID。</summary>
        internal readonly string RootId;
        /// <summary>由入场定义 Version 原样传入的内容身份，不从能力 ID 或效果路径反推。</summary>
        internal readonly string ContentId;
        /// <summary>同根同绑定成功准入的键；不受兼容 OncePerRoot 参数开关影响。</summary>
        internal readonly HashSet<string> ExecutedBindings = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>当前工作有序事实；每个落地结果最多产生一个结果事实和一个死亡事实。</summary>
        internal readonly List<BattleCombatFact> Facts = new List<BattleCombatFact>();
        /// <summary>候选累计规则考察数，包括本次超限尝试。</summary>
        internal int Inspections;
        /// <summary>通过深度检查后的累计准入尝试数。</summary>
        internal int Admissions;
        /// <summary>候选累计落地入口次数，包括随后被门禁跳过的结果。</summary>
        internal int Outcomes;
        /// <summary>本工作已观察的最大因果深度，包含失败尝试。</summary>
        internal int MaxDepth;
        /// <summary>结算器当前正在落地的实际波次。</summary>
        internal int Wave;
        /// <summary>每次预算检查前覆盖的完整现场，避免多根之间沿用旧根。</summary>
        internal BattleBudgetSite Site;
        /// <summary>累计普通跳过数，用于声明样本是否发生截断。</summary>
        internal int SkipCount;
        /// <summary>按根 ID 定位计数器；根数受本工作效果和事实预算约束。</summary>
        private readonly Dictionary<string, RootCounters> roots = new Dictionary<string, RootCounters>(StringComparer.Ordinal);
        /// <summary>各根首次出现顺序，冻结时不依赖 Dictionary 的遍历顺序。</summary>
        private readonly List<RootCounters> rootOrder = new List<RootCounters>();
        /// <summary>有跳过时才分配的固定原因计数集合。</summary>
        private Dictionary<string, int> skipCounts;
        /// <summary>有跳过时才分配的有界值类型样本。</summary>
        private List<SkipRecord> skips;

        /// <summary>创建一笔候选工作；缺省内容身份仅供旧内部测试兼容，不填造身份。</summary>
        internal BattleWorkBudget(string rootId, string contentId = null)
        {
            RootId = rootId;
            ContentId = contentId ?? "";
            Site = new BattleBudgetSite
            {
                RootId = rootId
            };
        }

        /// <summary>在触发器匹配前设置当前事实现场，再计入规则考察数，避免报告前一根。</summary>
        internal void Inspect(BattleCombatFact fact, BattleReactionBindingState binding)
        {
            BeginReaction(fact, binding);
            Site.FailureSite = "RuleInspection";
            Site.Wave = fact.Wave;
            Site.Depth = fact.Depth;
            Site.FactSequence = fact.Sequence;
            Site.ParentSequence = fact.ParentSequence;
            var root = CurrentRoot();
            root.Inspections++;
            Inspections++;
            ObserveDepth(root);
            Check("RuleInspections", Inspections, BattleFeatureLimits.MaxRuleInspections);
        }

        /// <summary>覆盖准入或普通跳过的现场；目标尚未筛选时保留空目标，不使用触发目标冒充。</summary>
        internal void BeginReaction(BattleCombatFact fact, BattleReactionBindingState binding)
        {
            Site = new BattleBudgetSite
            {
                RootId = fact.RootId,
                FailureSite = "ReactionAdmission",
                Path = binding.Rule.RuleId,
                Origin = binding.Rule.Origin,
                Wave = Wave + 1,
                Depth = fact.Depth + 1,
                ParentSequence = fact.Sequence,
                TriggerFact = fact,
                OwnerActorId = binding.OwnerActorId,
                SourceActorId = binding.OwnerActorId,
                RuleId = binding.Rule.RuleId,
                BindingId = binding.BindingId,
                SourceHandle = binding.SourceHandle,
                BuffInstanceId = binding.BuffInstanceId,
                CausalPath = fact.CausalPath
            };
        }

        /// <summary>在目标筛选之后引用既有目标集合，留待失败时复制。</summary>
        internal void SelectTargets(IReadOnlyList<int> targets)
        {
            Site.Targets = targets;
            Site.TargetActorId = targets.Count == 1 ? targets[0] : (int?)null;
        }

        /// <summary>先检查深度，再计入和检查候选准入总量；成功后才创建有界因果节点。</summary>
        internal BattleBudgetCausalPath Admit()
        {
            var root = CurrentRoot();
            ObserveDepth(root);
            Check("Depth", Site.Depth, BattleFeatureLimits.MaxReactionDepth);
            root.Admissions++;
            Admissions++;
            Check("ReactionAdmissions", Admissions, BattleFeatureLimits.MaxReactionAdmissions);
            return new BattleBudgetCausalPath(Site.CausalPath, Site.Path);
        }

        /// <summary>以成功施加事实为父节点准备 Buff 附加效果准入，不沿用规则考察残留的现场。</summary>
        internal void BeginOnApply(BattleCombatFact fact, BattleOutcomeOrigin origin, BattleBuffInstanceState buff)
        {
            Site = new BattleBudgetSite
            {
                RootId = fact.RootId,
                FailureSite = "BuffOnApplyAdmission",
                Path = origin.EffectPath + "/on-apply",
                Origin = buff.Definition.Origin,
                Wave = Wave + 1,
                Depth = origin.Depth + 1,
                ParentSequence = fact.Sequence,
                TriggerFact = fact,
                OwnerActorId = origin.RuleOwnerActorId,
                SourceActorId = origin.SourceActorId,
                TargetActorId = fact.TargetActorId,
                RuleId = origin.RuleId,
                BindingId = origin.BindingId,
                SourceHandle = origin.SourceHandle,
                BuffInstanceId = buff.InstanceId,
                SourceIdentity = origin.Source,
                CausalPath = fact.CausalPath
            };
        }

        /// <summary>准备已准入任务的计算现场，供执行期死亡和无存活目标的有界跳过记录使用。</summary>
        internal void BeginTask(BattleReactionTask task)
        {
            Site = new BattleBudgetSite
            {
                RootId = task.Trigger.RootId,
                FailureSite = "TaskResolution",
                Path = task.Path,
                Origin = task.Origin,
                Wave = Wave + 1,
                Depth = task.Depth,
                ParentSequence = task.Trigger.Sequence,
                TriggerFact = task.Trigger,
                OwnerActorId = task.RuleOwnerActorId,
                SourceActorId = task.CreditedSourceActorId,
                Targets = task.Targets,
                TargetActorId = task.Targets.Count == 1 ? task.Targets[0] : (int?)null,
                RuleId = task.RuleId,
                BindingId = task.BindingId,
                SourceHandle = task.SourceHandle,
                BuffInstanceId = task.BuffInstanceId,
                SourceIdentity = task.Source,
                CausalPath = task.CausalPath
            };
        }

        /// <summary>
        /// 在单项结果落地前计数；原始结果关联下一事实根，派生结果继承真实根。
        /// 事实序号已满时只关联工作，仍由真正创建事实的入口按旧时机报告溢出。
        /// </summary>
        internal void Outcome(BattleOutcomeOrigin origin, int targetActorId, long currentFactSequence)
        {
            if (origin.RootId == null && currentFactSequence < long.MaxValue)
            {
                origin.RootId = RootId + "/fact:" + (currentFactSequence + 1);
            }

            Site = new BattleBudgetSite
            {
                RootId = origin.RootId ?? RootId,
                FailureSite = "EffectResult",
                Path = origin.EffectPath,
                Origin = origin.ContentOrigin,
                Wave = Wave,
                Depth = origin.Depth,
                ParentSequence = origin.ParentSequence,
                TriggerFact = FindFact(origin.ParentSequence),
                OwnerActorId = origin.RuleOwnerActorId,
                SourceActorId = origin.SourceActorId,
                TargetActorId = targetActorId,
                RuleId = origin.RuleId,
                BindingId = origin.BindingId,
                SourceHandle = origin.SourceHandle,
                BuffInstanceId = origin.BuffInstanceId,
                SourceIdentity = origin.Source,
                CausalPath = origin.CausalPath
            };
            var root = CurrentRoot();
            root.Outcomes++;
            Outcomes++;
            ObserveDepth(root);
            Check("EffectResults", Outcomes, BattleFeatureLimits.MaxEffectResults);
        }

        /// <summary>按固定原因累计普通跳过，最多保存准入上限条样本，不改变玩法计数或随机流。</summary>
        internal void Skip(string reason)
        {
            if (skipCounts == null)
            {
                skipCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                skips = new List<SkipRecord>();
            }

            skipCounts.TryGetValue(reason, out var count);
            skipCounts[reason] = count + 1;
            SkipCount++;
            if (skips.Count < BattleFeatureLimits.MaxReactionAdmissions)
            {
                skips.Add(new SkipRecord
                {
                    Reason = reason,
                    Site = Site
                });
            }
        }

        /// <summary>按当前工作内的精确事实序号回读；未落地或不是本工作的事实返回空。</summary>
        internal BattleCombatFact FindFact(long? sequence)
        {
            if (sequence.HasValue)
            {
                for (var index = Facts.Count - 1; index >= 0; index--)
                {
                    if (Facts[index].Sequence == sequence.Value)
                    {
                        return Facts[index];
                    }
                }
            }

            return null;
        }

        /// <summary>仅沿失败位置的成功准入节点回溯，反转后得到从根到失败前的路径。</summary>
        internal IReadOnlyList<string> FreezeChain()
        {
            var chain = new List<string>();
            var current = Site.CausalPath;
            while (current != null && chain.Count < BattleFeatureLimits.MaxReactionAdmissions)
            {
                chain.Add(current.Path);
                current = current.Parent;
            }

            chain.Reverse();
            return Frozen.Copy(chain);
        }

        /// <summary>沿精确父序号冻结失败根的真实事实，最多保留结果上限两倍以包含死亡事实。</summary>
        internal IReadOnlyList<BattleCombatFact> FreezeFacts(out bool truncated)
        {
            var chain = new List<BattleCombatFact>();
            var current = Site.TriggerFact;
            truncated = false;
            while (current != null)
            {
                if (current.RootId != Site.RootId || chain.Count >= BattleFeatureLimits.MaxEffectResults * 2)
                {
                    truncated = true;
                    break;
                }

                chain.Add(current);
                if (!current.ParentSequence.HasValue)
                {
                    break;
                }

                var parent = FindFact(current.ParentSequence);
                if (parent == null || parent.Sequence >= current.Sequence)
                {
                    truncated = true;
                    break;
                }

                current = parent;
            }

            chain.Reverse();
            return Frozen.Copy(chain);
        }

        /// <summary>按首次观察顺序冻结所有根消耗，不向外暴露可变计数器。</summary>
        internal IReadOnlyList<BattleBudgetConsumption> FreezeRoots()
        {
            var result = new List<BattleBudgetConsumption>(rootOrder.Count);
            foreach (var root in rootOrder)
            {
                result.Add(new BattleBudgetConsumption(
                    root.RootId, root.Inspections, root.Admissions, root.Outcomes, root.MaxDepth));
            }

            return Frozen.Copy(result);
        }

        /// <summary>按原因的 Ordinal 顺序冻结普通跳过总数，空集合不分配字典。</summary>
        internal IReadOnlyList<BattleBudgetSkipCount> FreezeSkipCounts()
        {
            if (skipCounts == null)
            {
                return Array.Empty<BattleBudgetSkipCount>();
            }

            var reasons = new List<string>(skipCounts.Keys);
            reasons.Sort(StringComparer.Ordinal);
            var result = new List<BattleBudgetSkipCount>(reasons.Count);
            foreach (var reason in reasons)
            {
                result.Add(new BattleBudgetSkipCount(reason, skipCounts[reason]));
            }

            return Frozen.Copy(result);
        }

        /// <summary>仅在预算失败时将有界值类型记录转换为公开只读样本。</summary>
        internal IReadOnlyList<BattleBudgetSkipSample> FreezeSkipSamples()
        {
            if (skips == null)
            {
                return Array.Empty<BattleBudgetSkipSample>();
            }

            var result = new List<BattleBudgetSkipSample>(skips.Count);
            foreach (var skip in skips)
            {
                result.Add(new BattleBudgetSkipSample(skip.Reason, skip.Site));
            }

            return Frozen.Copy(result);
        }

        /// <summary>查找或创建当前根的计数；只在第一次处理该根时分配。</summary>
        private RootCounters CurrentRoot()
        {
            if (!roots.TryGetValue(Site.RootId, out var root))
            {
                root = new RootCounters
                {
                    RootId = Site.RootId
                };
                roots.Add(Site.RootId, root);
                rootOrder.Add(root);
            }

            return root;
        }

        /// <summary>同时记录根级和候选级尝试深度，保持深度检查先于准入计数。</summary>
        private void ObserveDepth(RootCounters root)
        {
            root.MaxDepth = Math.Max(root.MaxDepth, Site.Depth);
            MaxDepth = Math.Max(MaxDepth, Site.Depth);
        }

        /// <summary>仅在严格超过既有上限时冻结诊断并抛出，保持原预算阈值与异常时机。</summary>
        private void Check(string budget, int attempted, int limit)
        {
            if (attempted > limit)
            {
                throw new BattleBudgetExceededException(new BattleBudgetDiagnostic(this, budget, limit, attempted));
            }
        }

        /// <summary>一个根的候选内部可变计数，公开诊断只读取其冻结副本。</summary>
        private sealed class RootCounters
        {
            /// <summary>计数所属的根事件 ID。</summary>
            internal string RootId;
            /// <summary>该根的绑定考察次数。</summary>
            internal int Inspections;
            /// <summary>该根通过深度检查后的准入尝试次数。</summary>
            internal int Admissions;
            /// <summary>该根进入落地入口的结果数。</summary>
            internal int Outcomes;
            /// <summary>该根观察到的最大尝试深度。</summary>
            internal int MaxDepth;
        }

        /// <summary>普通跳过的有界值类型记录，不在正常路径创建公开样本对象。</summary>
        private struct SkipRecord
        {
            /// <summary>运行时提供的固定跳过原因。</summary>
            internal string Reason;
            /// <summary>发生跳过时按值复制的现场。</summary>
            internal BattleBudgetSite Site;
        }
    }
}
