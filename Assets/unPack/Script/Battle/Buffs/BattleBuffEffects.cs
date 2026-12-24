using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>Buff 生命周期及触发实际损血效果使用的稳定处理器标识。</summary>
    public static class BattleBuffEffectIds
    {
        /// <summary>向效果目标申请施加 Buff 的标识。</summary>
        public const string Apply = "buff.apply";

        /// <summary>按选择条件移除目标 Buff 实例的标识。</summary>
        public const string Remove = "buff.remove";

        /// <summary>显式释放目标角色指定来源句柄的标识。</summary>
        public const string ReleaseSource = "source.release";

        /// <summary>按触发事实的实际损血比例生成伤害或治疗请求的标识。</summary>
        public const string EventAmount = "reaction.event-amount";
    }

    /// <summary>
    /// 冻结的 Buff 施加纯行为配置，只声明目标 BuffId 与可选层数参数键；
    /// 实际施加层数由宿主 BattleEffectParameters 提供（默认 1 层）。
    /// </summary>
    public sealed class BattleApplyBuffSpec : BattleEffectSpec
    {
        /// <summary>待施加的稳定 Buff 目录标识，引用在准备阶段校验。</summary>
        public string BuffId
        {
            get;
        }

        /// <summary>可选层数参数键；为空时读取宿主 BattleEffectParameters.Stacks（默认 1）。</summary>
        public string StacksKey
        {
            get;
        }

        /// <summary>保存 Buff 标识和可选层数参数键，不在配置构造时创建运行实例。</summary>
        public BattleApplyBuffSpec(string buffId, string stacksKey = null)
            : base(BattleBuffEffectIds.Apply)
        {
            BuffId = buffId ?? "";
            StacksKey = string.IsNullOrEmpty(stacksKey) ? null : stacksKey;
        }
    }

    /// <summary>冻结的 Buff 移除选择器，所有非空选择条件须同时满足。</summary>
    public sealed class BattleRemoveBuffSpec : BattleEffectSpec
    {
        /// <summary>要匹配的 Buff 标识；为空时不过滤定义。</summary>
        public string BuffId
        {
            get;
        }

        /// <summary>要匹配的 Buff 定义标签；为空时不过滤标签。</summary>
        public string RequiredTag
        {
            get;
        }

        /// <summary>要匹配的稳定来源键或实例来源句柄；为空时不过滤来源。</summary>
        public string SourceKey
        {
            get;
        }

        /// <summary>保存组合选择条件，至少一项非空的约束由准备阶段校验。</summary>
        public BattleRemoveBuffSpec(string buffId = "", string requiredTag = "", string sourceKey = "")
            : base(BattleBuffEffectIds.Remove)
        {
            BuffId = buffId ?? "";
            RequiredTag = requiredTag ?? "";
            SourceKey = sourceKey ?? "";
        }
    }

    /// <summary>显式释放效果目标所持来源的冻结配置，以句柄区分具体来源贡献。</summary>
    public sealed class BattleReleaseSourceSpec : BattleEffectSpec
    {
        /// <summary>待释放的非空来源句柄，不等同于结构化来源的合并键。</summary>
        public string SourceHandle
        {
            get;
        }

        /// <summary>保存待释放句柄，具体贡献、绑定和来源持有型 Buff 由落地阶段清理。</summary>
        public BattleReleaseSourceSpec(string sourceHandle)
            : base(BattleBuffEffectIds.ReleaseSource)
        {
            SourceHandle = sourceHandle ?? "";
        }
    }

    /// <summary>
    /// 按触发事实的实际损血生成吸血或反伤请求的纯行为配置，不读取包含过量的旧 Amount。
    /// 缩放万分比由宿主 BattleReactionRule.Parameters 提供（或由 ScaleKey 指向扩展槽）。
    /// </summary>
    public sealed class BattleEventAmountSpec : BattleEffectSpec
    {
        /// <summary>可选缩放万分比参数键；为空时读取宿主主 ScaleBp（10000 = 100%）。</summary>
        public string ScaleKey
        {
            get;
        }

        /// <summary>为真生成治疗请求，为假生成伤害请求。</summary>
        public bool Heal
        {
            get;
        }

        /// <summary>保存结果种类和可选倍率参数键，具体比例由宿主 BattleEffectParameters 提供。</summary>
        public BattleEventAmountSpec(string scaleKey = null, bool heal = false)
            : base(BattleBuffEffectIds.EventAmount)
        {
            ScaleKey = string.IsNullOrEmpty(scaleKey) ? null : scaleKey;
            Heal = heal;
        }
    }

    /// <summary>提交给权威落地阶段的 Buff 施加请求，本身不代表申请已被接纳。</summary>
    public sealed class BattleApplyBuffOutcome : BattleEffectOutcome
    {
        /// <summary>将向目标申请施加的 Buff 标识。</summary>
        public string BuffId
        {
            get;
        }

        /// <summary>申请施加的层数，仍需执行免疫、互斥及容量检查。</summary>
        public int Layers
        {
            get;
        }

        /// <summary>保存目标、Buff 标识和申请层数，等待后续落地。</summary>
        public BattleApplyBuffOutcome(int targetActorId, string buffId, int layers = 1)
            : base(targetActorId)
        {
            BuffId = buffId ?? "";
            Layers = layers;
        }
    }

    /// <summary>提交给权威落地阶段的 Buff 组合移除请求，匹配实例时移除其全部层。</summary>
    public sealed class BattleRemoveBuffOutcome : BattleEffectOutcome
    {
        /// <summary>限制待移除实例的 Buff 标识，空值表示不限制定义。</summary>
        public string BuffId
        {
            get;
        }

        /// <summary>限制待移除实例的定义标签，空值表示不限制标签。</summary>
        public string RequiredTag
        {
            get;
        }

        /// <summary>限制待移除实例的稳定来源键或实例句柄，空值表示不限制来源。</summary>
        public string SourceKey
        {
            get;
        }

        /// <summary>保存目标与须同时满足的非空选择条件，不在构造时枚举或移除实例。</summary>
        public BattleRemoveBuffOutcome(
            int targetActorId,
            string buffId,
            string requiredTag = "",
            string sourceKey = ""
        )
            : base(targetActorId)
        {
            BuffId = buffId ?? "";
            RequiredTag = requiredTag ?? "";
            SourceKey = sourceKey ?? "";
        }
    }

    /// <summary>提交给落地阶段的单目标来源释放请求，不影响其他目标角色的来源。</summary>
    public sealed class BattleReleaseSourceOutcome : BattleEffectOutcome
    {
        /// <summary>目标内待释放的贡献及反应绑定句柄，也用于匹配来源持有型 Buff。</summary>
        public string SourceHandle
        {
            get;
        }

        /// <summary>保存释放目标与句柄，由落地阶段更新贡献、绑定和来源持有型实例。</summary>
        public BattleReleaseSourceOutcome(int targetActorId, string sourceHandle)
            : base(targetActorId)
        {
            SourceHandle = sourceHandle ?? "";
        }
    }

    /// <summary>提供只读计算处理器；实例状态的修改统一交给效果落地阶段。</summary>
    internal static class BattleBuffEffectProcessors
    {
        /// <summary>注册 Buff 请求及实际损血比例处理器，统一经过结果校验和后处理管线。</summary>
        internal static IEnumerable<BattleEffectProcessorRegistration> Create()
        {
            yield return BattleEffectProcessorRegistration.Create(BattleBuffEffectIds.Apply, new ApplyProcessor());
            yield return BattleEffectProcessorRegistration.Create(BattleBuffEffectIds.Remove, new RemoveProcessor());
            yield return BattleEffectProcessorRegistration.Create(BattleBuffEffectIds.ReleaseSource, new ReleaseProcessor());
            yield return BattleEffectProcessorRegistration.Create(BattleBuffEffectIds.EventAmount, new EventAmountProcessor());
        }

        /// <summary>从已落地的触发事实读取实际损血量，结合宿主万分比生成下一波候选请求。</summary>
        private sealed class EventAmountProcessor : IBattleEffectProcessor<BattleEventAmountSpec>
        {
            /// <summary>校验可选参数键名称；实际万分比与反应宿主位置由准备阶段统一校验。</summary>
            public void Validate(BattleEventAmountSpec effect)
            {
                BattleEffectAmounts.ValidateKeyName(effect.ScaleKey, "ScaleKey");
            }

            /// <summary>按真实损血量与宿主万分比计算比例请求，尚不写入 HP 或消费反应次数。</summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEventAmountSpec effect)
            {
                if (context.Trigger == null)
                {
                    throw new InvalidOperationException("实际损血比例效果只能由反应事实驱动");
                }

                var scaleBp = context.Parameters.ResolveScaleBp(effect.ScaleKey);
                var amount = checked((int)((long)context.Trigger.ActualHpLoss * scaleBp / BattleEffectParameters.DefaultScaleBp));
                return new BattleEffectOutcome[]
                {
                    effect.Heal ? (BattleEffectOutcome)new BattleHealOutcome(context.Target.ActorId, amount)
                        : new BattleDamageOutcome(context.Target.ActorId, amount)
                };
            }
        }

        /// <summary>校验 Buff 施加配置并结合宿主层数生成申请，不直接安装贡献或反应绑定。</summary>
        private sealed class ApplyProcessor : IBattleEffectProcessor<BattleApplyBuffSpec>
        {
            /// <summary>在准备阶段拒绝空 Buff 引用与空白层数键；层数区间结合宿主参数包校验。</summary>
            public void Validate(BattleApplyBuffSpec effect)
            {
                if (string.IsNullOrWhiteSpace(effect.BuffId))
                {
                    throw new BattlePreparationException("Buff 施加效果缺少 BuffId");
                }

                BattleEffectAmounts.ValidateKeyName(effect.StacksKey, "StacksKey");
            }

            /// <summary>针对当前效果目标生成一条施加请求，是否成功由落地阶段判定。</summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleApplyBuffSpec effect)
            {
                var layers = context.Parameters.ResolveStacks(effect.StacksKey);
                return new BattleEffectOutcome[]
                {
                    new BattleApplyBuffOutcome(context.Target.ActorId, effect.BuffId, layers)
                };
            }
        }

        /// <summary>校验组合移除选择器并生成请求，不在计算阶段读取可变实例列表。</summary>
        private sealed class RemoveProcessor : IBattleEffectProcessor<BattleRemoveBuffSpec>
        {
            /// <summary>拒绝不含任何匹配条件的移除配置，防止隐式全量清理。</summary>
            public void Validate(BattleRemoveBuffSpec effect)
            {
                if (effect.BuffId.Length == 0 && effect.RequiredTag.Length == 0 && effect.SourceKey.Length == 0)
                {
                    throw new BattlePreparationException("Buff 移除效果必须声明选择条件");
                }
            }

            /// <summary>向当前目标转交完整组合条件，由落地阶段逐实例匹配。</summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleRemoveBuffSpec effect)
            {
                return new BattleEffectOutcome[]
                {
                    new BattleRemoveBuffOutcome(context.Target.ActorId, effect.BuffId, effect.RequiredTag, effect.SourceKey)
                };
            }
        }

        /// <summary>校验显式来源释放配置，并将清理责任留给权威落地阶段。</summary>
        private sealed class ReleaseProcessor : IBattleEffectProcessor<BattleReleaseSourceSpec>
        {
            /// <summary>拒绝空白来源句柄，确保释放操作能定位具体来源。</summary>
            public void Validate(BattleReleaseSourceSpec effect)
            {
                if (string.IsNullOrWhiteSpace(effect.SourceHandle))
                {
                    throw new BattlePreparationException("来源释放效果缺少来源句柄");
                }
            }

            /// <summary>对当前效果目标生成来源释放请求，不在此删除贡献或 Buff。</summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleReleaseSourceSpec effect)
            {
                return new BattleEffectOutcome[]
                {
                    new BattleReleaseSourceOutcome(context.Target.ActorId, effect.SourceHandle)
                };
            }
        }
    }
}
