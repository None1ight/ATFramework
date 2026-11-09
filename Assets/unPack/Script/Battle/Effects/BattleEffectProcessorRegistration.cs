using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 只读公式契约：无状态、无副作用，可被预览、提交和重试重复调用。不得缓存上下文或快照。
    /// 返回的四类受控结果只能指向 context.Target，状态写入与事实发布由本场事务完成。
    /// </summary>
    public interface IBattleEffectProcessor<TSpec>
        where TSpec : BattleEffectSpec
    {
        void Validate(TSpec effect);
        IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, TSpec effect);
    }

    /// <summary>精确 Spec 类型与稳定 ID 的一次性绑定。注册表复制此绑定，不提供运行中修改入口。</summary>
    public sealed class BattleEffectProcessorRegistration
    {
        public string EffectId
        {
            get;
        }
        public Type SpecType
        {
            get;
        }
        internal IBattleEffectHandler Handler
        {
            get;
        }

        private BattleEffectProcessorRegistration(string effectId, Type specType, IBattleEffectHandler handler)
        {
            EffectId = effectId;
            SpecType = specType;
            Handler = handler;
        }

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

        private sealed class TypedHandler<TSpec> : IBattleEffectHandler where TSpec : BattleEffectSpec
        {
            private readonly IBattleEffectProcessor<TSpec> _processor;
            public string EffectId
            {
                get;
            }

            internal TypedHandler(string effectId, IBattleEffectProcessor<TSpec> processor)
            {
                EffectId = effectId;
                _processor = processor;
            }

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

            public IReadOnlyList<BattleEffectOutcome> Resolve(
                BattleEffectContext context,
                BattleEffectDefinition effect
            )
            {
                return _processor.Resolve(context, RequireSpec(effect));
            }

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

    /// <summary>旧 handler 接收旧输入或可精确投影的内置 Spec；自定义 Spec 不能静默丢失专用字段。</summary>
    internal sealed class BattleLegacyEffectHandlerAdapter : IBattleEffectHandler
    {
        private readonly IBattleEffectHandler _handler;
        public string EffectId
        {
            get;
        }

        internal BattleLegacyEffectHandlerAdapter(IBattleEffectHandler handler)
        {
            _handler = handler;
            EffectId = handler.EffectId;
        }

        public void Validate(BattleEffectDefinition effect)
        {
            RequireLegacy(effect);
            _handler.Validate(effect);
        }

        public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect)
        {
            RequireLegacy(effect);
            return _handler.Resolve(context, effect);
        }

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
