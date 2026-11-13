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

    /// <summary>冻结的 Buff 施加请求配置，具体实例合并及容量由落地阶段处理。</summary>
    public sealed class BattleApplyBuffSpec : BattleEffectSpec
    {
        /// <summary>待施加的稳定 Buff 目录标识，引用在准备阶段校验。</summary>
        public string BuffId
        {
            get;
        }

        /// <summary>请求追加的正层数，实际接纳量仍受叠层策略和容量约束。</summary>
        public int Layers
        {
            get;
        }

        /// <summary>保存 Buff 标识和请求层数，不在配置构造时创建运行实例。</summary>
        public BattleApplyBuffSpec(string buffId, int layers = 1) : base(BattleBuffEffectIds.Apply)
        {
            BuffId = buffId ?? "";
            Layers = layers;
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
        public BattleReleaseSourceSpec(string sourceHandle) : base(BattleBuffEffectIds.ReleaseSource)
        {
            SourceHandle = sourceHandle ?? "";
        }
    }

    /// <summary>
    /// 按触发事实的实际损血生成吸血或反伤请求，不读取包含过量的旧 Amount。
    /// 比例在执行波次中向下取整一次；构造只保存参数，合法区间由准备阶段校验。
    /// </summary>
    public sealed class BattleEventAmountSpec : BattleEffectSpec
    {
        /// <summary>实际损血缩放比例的非负分子。</summary>
        public int Numerator
        {
            get;
        }

        /// <summary>实际损血缩放比例的正分母。</summary>
        public int Denominator
        {
            get;
        }

        /// <summary>为真生成治疗请求，为假生成伤害请求。</summary>
        public bool Heal
        {
            get;
        }

        /// <summary>保存实际损血比例和结果种类，不捕获事件或直接修改生命值。</summary>
        public BattleEventAmountSpec(int numerator, int denominator, bool heal = false)
            : base(BattleBuffEffectIds.EventAmount)
        {
            Numerator = numerator;
            Denominator = denominator;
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
        public BattleApplyBuffOutcome(int targetActorId, string buffId, int layers = 1) : base(targetActorId)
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
            string sourceKey = "")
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
        public BattleReleaseSourceOutcome(int targetActorId, string sourceHandle) : base(targetActorId)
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

        /// <summary>从已落地的触发事实读取实际损血量，生成下一波候选请求。</summary>
        private sealed class EventAmountProcessor : IBattleEffectProcessor<BattleEventAmountSpec>
        {
            /// <summary>准备时拒绝负分子和非正分母，反应入口另行校验使用位置。</summary>
            public void Validate(BattleEventAmountSpec effect)
            {
                if (effect.Numerator < 0 || effect.Denominator <= 0)
                {
                    throw new BattlePreparationException("实际损血比例效果的比例非法");
                }
            }

            /// <summary>按真实损血量计算比例请求，尚不写入 HP 或消费反应次数。</summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEventAmountSpec effect)
            {
                if (context.Trigger == null)
                {
                    throw new InvalidOperationException("实际损血比例效果只能由反应事实驱动");
                }

                var amount = checked((int)((long)context.Trigger.ActualHpLoss * effect.Numerator / effect.Denominator));
                return new BattleEffectOutcome[]
                {
                    effect.Heal ? (BattleEffectOutcome)new BattleHealOutcome(context.Target.ActorId, amount)
                        : new BattleDamageOutcome(context.Target.ActorId, amount)
                };
            }
        }

        /// <summary>校验 Buff 施加配置并生成申请，不直接安装贡献或反应绑定。</summary>
        private sealed class ApplyProcessor : IBattleEffectProcessor<BattleApplyBuffSpec>
        {
            /// <summary>在准备阶段拒绝空 Buff 引用和超出单实例上限的申请层数。</summary>
            public void Validate(BattleApplyBuffSpec effect)
            {
                if (string.IsNullOrWhiteSpace(effect.BuffId)
                    || effect.Layers < 1
                    || effect.Layers > BattleFeatureLimits.MaxLayersPerBuff)
                {
                    throw new BattlePreparationException("Buff 施加效果的引用或层数非法");
                }
            }

            /// <summary>针对当前效果目标生成一条施加请求，是否成功由落地阶段判定。</summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleApplyBuffSpec effect)
            {
                return new BattleEffectOutcome[]
                {
                    new BattleApplyBuffOutcome(context.Target.ActorId, effect.BuffId, effect.Layers)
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
