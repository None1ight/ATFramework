using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 默认公式之后、上下文倍率与暴击之前的候选结果加工契约。
    /// 实现须无状态、确定且无外部副作用；输入是只读快照，追加行动使用落地后的反应系统。
    /// </summary>
    public interface IBattleEffectPostProcessor<TSpec> where TSpec : BattleEffectSpec
    {
        /// <summary>准备时校验匹配配置；非法配置抛出 BattlePreparationException。</summary>
        void Validate(TSpec effect);

        /// <summary>按输入次序返回替换结果；只能作用于当前目标，空集合表示取消本次效果。</summary>
        IReadOnlyList<BattleEffectOutcome> Process(
            BattleEffectContext context,
            TSpec effect,
            IReadOnlyList<BattleEffectOutcome> outcomes
        );
    }

    /// <summary>
    /// 后处理器的显式冻结绑定；精确类型内按优先级降序、稳定 ID 序数升序执行。
    /// 可用已有 Spec 字段选择 Key，不依赖反射扫描，也不改变配表协议。
    /// </summary>
    public sealed class BattleEffectPostProcessorRegistration
    {
        /// <summary>与稳定配置标识长度一致，限制 Key 的配置及诊断规模。</summary>
        private const int MaxKeyLength = 96;

        /// <summary>注册表内唯一的后处理器 ID，用于稳定排序及故障定位。</summary>
        public string ProcessorId { get; }

        /// <summary>需要先完成默认公式的效果 ID。</summary>
        public string EffectId { get; }

        /// <summary>必须与默认处理器一致的 sealed Spec 精确类型。</summary>
        public Type SpecType { get; }

        /// <summary>数值越大越先执行；相同优先级不依赖注册顺序。</summary>
        public int Priority { get; }

        /// <summary>需要匹配的已有配置字段值；空值表示匹配该类型的所有配置。</summary>
        public string Key { get; }

        /// <summary>封装精确类型及可选 Key 校验的纯选择器。</summary>
        private readonly Func<BattleEffectDefinition, bool> _matches;
        /// <summary>匹配配置的类型化准备校验端口。</summary>
        private readonly Action<BattleEffectDefinition> _validate;
        /// <summary>保留外部无状态处理器的类型化调用，不授予世界写权限。</summary>
        private readonly Func<BattleEffectContext, BattleEffectDefinition,
            IReadOnlyList<BattleEffectOutcome>, IReadOnlyList<BattleEffectOutcome>> _process;

        /// <summary>固定匹配身份和调用适配器，所有输入由泛型工厂完成校验。</summary>
        private BattleEffectPostProcessorRegistration(
            string processorId,
            string effectId,
            Type specType,
            int priority,
            string key,
            Func<BattleEffectDefinition, bool> matches,
            Action<BattleEffectDefinition> validate,
            Func<BattleEffectContext, BattleEffectDefinition,
                IReadOnlyList<BattleEffectOutcome>, IReadOnlyList<BattleEffectOutcome>> process
        )
        {
            ProcessorId = processorId;
            EffectId = effectId;
            SpecType = specType;
            Priority = priority;
            Key = key;
            _matches = matches;
            _validate = validate;
            _process = process;
        }

        /// <summary>为一个精确效果类型注册通用后处理器。</summary>
        public static BattleEffectPostProcessorRegistration Create<TSpec>(
            string processorId,
            string effectId,
            IBattleEffectPostProcessor<TSpec> processor,
            int priority = 0
        ) where TSpec : BattleEffectSpec
        {
            return Build(processorId, effectId, processor, priority, null, null);
        }

        /// <summary>
        /// 按已有配置字段精确分派；例如以 BattleApplyBuffSpec.BuffId 为 Key。
        /// selector 须为无状态纯函数；返回空字符串可跳过，返回 null 视为契约错误。
        /// </summary>
        public static BattleEffectPostProcessorRegistration CreateForKey<TSpec>(
            string processorId,
            string effectId,
            string key,
            Func<TSpec, string> keySelector,
            IBattleEffectPostProcessor<TSpec> processor,
            int priority = 0
        ) where TSpec : BattleEffectSpec
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > MaxKeyLength || keySelector == null)
            {
                throw new BattlePreparationException("EffectPostProcessor[" + processorId + "]: Key 或选择器非法");
            }

            return Build(processorId, effectId, processor, priority, key, keySelector);
        }

        /// <summary>统一构造通用及按 Key 的绑定，保证适配前后的 Spec 语义一致。</summary>
        private static BattleEffectPostProcessorRegistration Build<TSpec>(
            string processorId,
            string effectId,
            IBattleEffectPostProcessor<TSpec> processor,
            int priority,
            string key,
            Func<TSpec, string> keySelector
        ) where TSpec : BattleEffectSpec
        {
            if (!BattleContentValidator.ValidId(processorId) || !BattleContentValidator.ValidId(effectId)
                || processor == null || !typeof(TSpec).IsSealed)
            {
                throw new BattlePreparationException("EffectPostProcessor[" + processorId + "]: ID、处理器或 sealed Spec 非法");
            }

            BattleBuiltInEffectSpecs.ValidateRegistration(effectId, typeof(TSpec));
            return new BattleEffectPostProcessorRegistration(
                processorId, effectId, typeof(TSpec), priority, key,
                effect =>
                {
                    var spec = RequireSpec<TSpec>(effect, effectId);
                    if (keySelector == null)
                    {
                        return true;
                    }

                    var selected = keySelector(spec);
                    if (selected == null)
                    {
                        throw new BattlePreparationException("EffectPostProcessor[" + processorId + "]: Key 选择器返回 null");
                    }

                    return string.Equals(key, selected, StringComparison.Ordinal);
                },
                effect => processor.Validate(RequireSpec<TSpec>(effect, effectId)),
                (context, effect, outcomes) => processor.Process(context, RequireSpec<TSpec>(effect, effectId), outcomes)
            );
        }

        /// <summary>拒绝 ID 或精确类型不一致的输入，不按继承关系猜测分派。</summary>
        private static TSpec RequireSpec<TSpec>(BattleEffectDefinition effect, string effectId) where TSpec : BattleEffectSpec
        {
            if (effect == null || effect.EffectId != effectId || effect.Spec == null
                || effect.Spec.GetType() != typeof(TSpec) || effect.Spec.EffectId != effectId)
            {
                throw new BattlePreparationException("EffectPostProcessor[" + effectId + "]: Spec 精确类型不匹配");
            }

            return (TSpec)effect.Spec;
        }

        /// <summary>准备与执行共用匹配规则；映射冻结无法替代外部选择器的无状态约定。</summary>
        internal bool Matches(BattleEffectDefinition effect)
        {
            return _matches(effect);
        }

        /// <summary>匹配成功后执行静态配置校验。</summary>
        internal void Validate(BattleEffectDefinition effect)
        {
            _validate(effect);
        }

        /// <summary>将只读阶段结果交给外部处理器；返回值继续经过核心安全校验。</summary>
        internal IReadOnlyList<BattleEffectOutcome> Process(
            BattleEffectContext context,
            BattleEffectDefinition effect,
            IReadOnlyList<BattleEffectOutcome> outcomes
        )
        {
            return _process(context, effect, outcomes);
        }
    }
}
