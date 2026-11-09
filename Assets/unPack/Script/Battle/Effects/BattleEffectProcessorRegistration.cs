using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>只读效果公式契约；实现须无状态、无副作用，可被预览、提交和重试重复调用，不得缓存上下文或快照。</summary>
    public interface IBattleEffectProcessor<TSpec>
        where TSpec : BattleEffectSpec
    {
        /// <summary>
        /// 只校验 Spec 的静态 schema；不读取战斗，非法值抛出 BattlePreparationException。
        /// </summary>
        void Validate(TSpec effect);
        /// <summary>
        /// 基于当前只读输入计算四类受控结果；所有结果只能指向 context.Target，不可缓存输入或修改外部状态。
        /// </summary>
        IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, TSpec effect);
    }

    /// <summary>稳定效果 ID 与 sealed Spec 精确类型的一次性绑定；注册表固定绑定，不提供运行中修改入口。</summary>
    public sealed class BattleEffectProcessorRegistration
    {
        /// <summary>本注册表内唯一的稳定效果 ID，用于选择处理器。</summary>
        public string EffectId
        {
            get;
        }
        /// <summary>与 EffectId 配对的 sealed Spec 精确类型；不按继承关系接受其他类型。</summary>
        public Type SpecType
        {
            get;
        }
        /// <summary>内部兼容端口包装；保留类型化处理器实例，统一执行精确类型检查。</summary>
        internal IBattleEffectHandler Handler
        {
            get;
        }

        /// <summary>
        /// 记录已校验的 ID、精确类型和适配器；仅由类型化工厂创建。
        /// </summary>
        private BattleEffectProcessorRegistration(string effectId, Type specType, IBattleEffectHandler handler)
        {
            EffectId = effectId;
            SpecType = specType;
            Handler = handler;
        }

        /// <summary>
        /// 创建 sealed Spec 到无状态处理器的精确绑定；非法 ID、空处理器及内置绑定冲突立即准备失败。
        /// </summary>
        public static BattleEffectProcessorRegistration Create<TSpec>(
            string effectId,
            IBattleEffectProcessor<TSpec> processor
        )
            where TSpec : BattleEffectSpec
        {
            if (!BattleContentValidator.ValidId(effectId) || processor == null || !typeof(TSpec).IsSealed)
            {
                throw new BattlePreparationException("EffectRegistry: ID、Processor 或 sealed Spec 类型非法");
            }

            BattleBuiltInEffectSpecs.ValidateRegistration(effectId, typeof(TSpec));
            return new BattleEffectProcessorRegistration(
                effectId,
                typeof(TSpec),
                new TypedHandler<TSpec>(effectId, processor)
            );
        }

        /// <summary>将旧处理器端口适配到指定 Spec；每次调用校验 ID 和精确类型，避免继承或字段丢失造成错误分派。</summary>
        private sealed class TypedHandler<TSpec> : IBattleEffectHandler where TSpec : BattleEffectSpec
        {
            /// <summary>调用方提供的类型化处理器实例；适配器不复制它，因此它须无状态且不可缓存上下文。</summary>
            private readonly IBattleEffectProcessor<TSpec> _processor;
            /// <summary>此适配器绑定的稳定效果 ID。</summary>
            public string EffectId
            {
                get;
            }

            /// <summary>
            /// 保存经工厂校验的 ID 与处理器实例，供旧端口转发。
            /// </summary>
            internal TypedHandler(string effectId, IBattleEffectProcessor<TSpec> processor)
            {
                EffectId = effectId;
                _processor = processor;
            }

            /// <summary>
            /// 先验证 ID 与精确 Spec，再保留旧输入全部标量约束，最后交由类型化处理器校验。
            /// </summary>
            public void Validate(BattleEffectDefinition effect)
            {
                var spec = RequireSpec(effect);
                // 旧标量入口仍校验曾公开的全部字段，避免兼容包装悄悄放宽原有非法配置。
                if (effect.IsLegacyDefinition
                    && (effect.Amount
                    < 0
                    || effect.Numerator
                    < 0
                    || effect.Denominator
                    <= 0
                    || effect.Stacks
                    <= 0))
                {
                    throw new BattlePreparationException("Effects[" + EffectId + "]: 数量和倍率 schema 非法");
                }

                _processor.Validate(spec);
            }

            /// <summary>
            /// 再次确认 ID 与精确 Spec 后转发公式调用；结果合法性由事务检查。
            /// </summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(
                BattleEffectContext context,
                BattleEffectDefinition effect
            )
            {
                return _processor.Resolve(context, RequireSpec(effect));
            }

            /// <summary>
            /// 仅接受 ID 双向一致且运行时类型精确等于 TSpec 的配置；任何不匹配均准备失败。
            /// </summary>
            private TSpec RequireSpec(BattleEffectDefinition effect)
            {
                if (effect
                    == null
                    || effect.EffectId
                    != EffectId
                    || effect.Spec
                    == null
                    || effect.Spec.GetType()
                    != typeof(TSpec)
                    || effect.Spec.EffectId
                    != EffectId)
                {
                    throw new BattlePreparationException("Effects[" + EffectId + "]: Spec 与已注册的精确类型不匹配");
                }

                return (TSpec)effect.Spec;
            }
        }
    }

    /// <summary>旧 handler 的兼容边界；仅接收旧输入或可精确投影的内置 Spec，自定义 Spec 必须使用类型化处理器。</summary>
    internal sealed class BattleLegacyEffectHandlerAdapter : IBattleEffectHandler
    {
        /// <summary>调用方提供的旧处理器实例；适配器固定其 ID，但无法冻结其内部状态。</summary>
        private readonly IBattleEffectHandler _handler;
        /// <summary>构造时捕获的旧处理器稳定 ID，供注册表分派。</summary>
        public string EffectId
        {
            get;
        }

        /// <summary>
        /// 保存旧处理器并捕获其稳定 ID；映射固定后处理器仍须遵守无状态契约。
        /// </summary>
        internal BattleLegacyEffectHandlerAdapter(IBattleEffectHandler handler)
        {
            _handler = handler;
            EffectId = handler.EffectId;
        }

        /// <summary>
        /// 先确认输入可安全走旧字段，再调用原 handler 的准备校验。
        /// </summary>
        public void Validate(BattleEffectDefinition effect)
        {
            RequireLegacy(effect);
            _handler.Validate(effect);
        }

        /// <summary>
        /// 仅将旧输入或精确内置投影交给原 handler；自定义 Spec 不会被静默丢弃字段。
        /// </summary>
        public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect)
        {
            RequireLegacy(effect);
            return _handler.Resolve(context, effect);
        }

        /// <summary>
        /// 拒绝空配置、ID 不匹配及无法精确投影的自定义 Spec，要求改用类型化注册。
        /// </summary>
        private void RequireLegacy(BattleEffectDefinition effect)
        {
            if (effect
                == null
                || effect.EffectId
                != EffectId
                || !effect.IsLegacyDefinition
                && !BattleBuiltInEffectSpecs.HasLegacyProjection(
                effect.Spec
            ))
            {
                throw new BattlePreparationException("Effects[" + EffectId + "]: 类型化 Spec 需要注册对应 Processor");
            }
        }
    }
}
