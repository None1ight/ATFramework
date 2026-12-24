using System;

namespace ATFramework.Battle
{
    /// <summary>类型化效果配置的基类；外部实现须只保存不可变标量、参数键与稳定 ID，不持有 World、Actor 或服务对象。</summary>
    public abstract class BattleEffectSpec
    {
        /// <summary>本注册表内唯一的稳定效果 ID，用于选择处理器。</summary>
        public string EffectId
        {
            get;
        }

        /// <summary>
        /// 保存供注册表精确匹配的稳定效果 ID；派生配置须保持不可变，合法性由准备阶段校验。
        /// </summary>
        protected BattleEffectSpec(string effectId)
        {
            EffectId = effectId;
        }
    }

    /// <summary>
    /// 物理伤害纯行为配置：从宿主 BattleEffectParameters 读取基础值与攻击万分比倍率后减物防，至少为 1，
    /// 再乘状态层数并处理防御姿态。多效果宿主可通过 ValueKey / ScaleKey 绑定扩展命名槽。
    /// </summary>
    public sealed class BattlePhysicalDamageSpec : BattleEffectSpec
    {
        /// <summary>可选固定值参数键；为空时读取宿主主 BaseValue。</summary>
        public string ValueKey
        {
            get;
        }

        /// <summary>可选缩放万分比参数键；为空时读取宿主主 ScaleBp（10000 = 100%）。</summary>
        public string ScaleKey
        {
            get;
        }

        /// <summary>创建纯行为物理伤害配置，具体数值由宿主 BattleEffectParameters 决定。</summary>
        public BattlePhysicalDamageSpec(string valueKey = null, string scaleKey = null)
            : base(BattleEffectIds.PhysicalDamage)
        {
            ValueKey = string.IsNullOrEmpty(valueKey) ? null : valueKey;
            ScaleKey = string.IsNullOrEmpty(scaleKey) ? null : scaleKey;
        }
    }

    /// <summary>
    /// 魔法伤害纯行为配置：从宿主 BattleEffectParameters 读取基础值与魔攻万分比倍率后减魔防，至少为 1，
    /// 再乘状态层数并处理防御姿态。多效果宿主可通过 ValueKey / ScaleKey 绑定扩展命名槽。
    /// </summary>
    public sealed class BattleMagicDamageSpec : BattleEffectSpec
    {
        /// <summary>可选固定值参数键；为空时读取宿主主 BaseValue。</summary>
        public string ValueKey
        {
            get;
        }

        /// <summary>可选缩放万分比参数键；为空时读取宿主主 ScaleBp（10000 = 100%）。</summary>
        public string ScaleKey
        {
            get;
        }

        /// <summary>创建纯行为魔法伤害配置，具体数值由宿主 BattleEffectParameters 决定。</summary>
        public BattleMagicDamageSpec(string valueKey = null, string scaleKey = null)
            : base(BattleEffectIds.MagicDamage)
        {
            ValueKey = string.IsNullOrEmpty(valueKey) ? null : valueKey;
            ScaleKey = string.IsNullOrEmpty(scaleKey) ? null : scaleKey;
        }
    }

    /// <summary>固定直接伤害纯行为配置；允许为零，忽略双防与防御姿态，数值由宿主 BattleEffectParameters 提供。</summary>
    public sealed class BattleDirectDamageSpec : BattleEffectSpec
    {
        /// <summary>可选固定值参数键；为空时读取宿主主 BaseValue。</summary>
        public string ValueKey
        {
            get;
        }

        /// <summary>创建纯行为直伤配置，具体固定伤害由宿主 BattleEffectParameters 决定。</summary>
        public BattleDirectDamageSpec(string valueKey = null)
            : base(BattleEffectIds.DirectDamage)
        {
            ValueKey = string.IsNullOrEmpty(valueKey) ? null : valueKey;
        }
    }

    /// <summary>固定治疗纯行为配置；数值由宿主 BattleEffectParameters 提供，最终可恢复量由运行时裁剪到缺失 HP。</summary>
    public sealed class BattleHealSpec : BattleEffectSpec
    {
        /// <summary>可选固定值参数键；为空时读取宿主主 BaseValue。</summary>
        public string ValueKey
        {
            get;
        }

        /// <summary>创建纯行为治疗配置，具体治疗量由宿主 BattleEffectParameters 决定。</summary>
        public BattleHealSpec(string valueKey = null)
            : base(BattleEffectIds.Heal)
        {
            ValueKey = string.IsNullOrEmpty(valueKey) ? null : valueKey;
        }
    }

    /// <summary>进入防御姿态的无参数配置；减伤除数读取本场冻结规则。</summary>
    public sealed class BattleDefendSpec : BattleEffectSpec
    {
        /// <summary>创建不含额外参数的防御配置；实际减伤读取本场规则。</summary>
        public BattleDefendSpec()
            : base(BattleEffectIds.Defend)
        {
        }
    }

    /// <summary>引用本场有限状态定义的过渡配置（将于 Phase 4 随旧 BattleStatus 收拢移除）。</summary>
    public sealed class BattleApplyStatusSpec : BattleEffectSpec
    {
        /// <summary>本场状态目录中的稳定定义 ID，与一次施加产生的实例编号不同。</summary>
        public string StatusId
        {
            get;
        }

        /// <summary>本次效果或状态实例的层数；必须为正，状态上限由对应定义约束。</summary>
        public int Stacks
        {
            get;
        }

        /// <summary>保存状态目录 ID 与请求层数；引用存在性和最大层数由准备校验确认。</summary>
        public BattleApplyStatusSpec(string statusId, int stacks = 1)
            : base(BattleEffectIds.ApplyStatus)
        {
            StatusId = statusId;
            Stacks = stacks;
        }
    }

    /// <summary>旧标量入口与内置纯行为 Spec 的映射助手；只转换行为模板，具体数值走宿主或内联参数包。</summary>
    internal static class BattleBuiltInEffectSpecs
    {
        /// <summary>为内置稳定 ID 创建对应纯行为 Spec；未知 ID 返回空值，保留给旧 handler 处理。</summary>
        internal static BattleEffectSpec FromLegacy(BattleEffectDefinition effect)
        {
            switch (effect.EffectId)
            {
                case BattleEffectIds.PhysicalDamage:
                    return new BattlePhysicalDamageSpec();
                case BattleEffectIds.MagicDamage:
                    return new BattleMagicDamageSpec();
                case BattleEffectIds.DirectDamage:
                    return new BattleDirectDamageSpec();
                case BattleEffectIds.Heal:
                    return new BattleHealSpec();
                case BattleEffectIds.Defend:
                    return new BattleDefendSpec();
                case BattleEffectIds.ApplyStatus:
                    return new BattleApplyStatusSpec(effect.StatusId, effect.Stacks);
                default:
                    return null;
            }
        }

        /// <summary>从旧标量构造参数提取过渡内联参数包，供尚未迁移到宿主参数包的调用方保持行为等价。</summary>
        internal static BattleEffectParameters LegacyParameters(
            string effectId,
            int amount,
            int numerator,
            int denominator,
            int stacks,
            out bool invalidScale
        )
        {
            invalidScale = false;
            switch (effectId)
            {
                case BattleEffectIds.PhysicalDamage:
                case BattleEffectIds.MagicDamage:
                    if (amount < 0 || numerator < 0 || denominator <= 0)
                    {
                        invalidScale = true;
                        return new BattleEffectParameters(amount, -1, stacks);
                    }

                    return new BattleEffectParameters(amount, BattleEffectParameters.ToScaleBp(numerator, denominator), stacks);
                case BattleEffectIds.DirectDamage:
                case BattleEffectIds.Heal:
                    if (amount < 0)
                    {
                        invalidScale = true;
                    }

                    return new BattleEffectParameters(amount, BattleEffectParameters.DefaultScaleBp, stacks);
                default:
                    return null;
            }
        }

        /// <summary>将状态 Spec 的过渡字段投影到兼容属性；数值类 Spec 已剥离硬编码数值，返回默认值。</summary>
        internal static void Project(
            BattleEffectSpec spec,
            out int amount,
            out int numerator,
            out int denominator,
            out string statusId,
            out int stacks
        )
        {
            amount = 0;
            numerator = 1;
            denominator = 1;
            statusId = null;
            stacks = 1;
            if (spec is BattleApplyStatusSpec status)
            {
                statusId = status.StatusId;
                stacks = status.Stacks;
            }
        }

        /// <summary>确认 Spec 的 ID 与精确内置类型配对；只有这种类型化输入可安全交给旧 handler。</summary>
        internal static bool HasLegacyProjection(BattleEffectSpec spec)
        {
            return spec != null && BuiltInType(spec.EffectId) == spec.GetType();
        }

        /// <summary>保护内置 ID 与 Spec 的一对一关系；禁止借用内置 ID 或将内置 Spec 注册成其他 ID。</summary>
        internal static void ValidateRegistration(string effectId, Type specType)
        {
            var expected = BuiltInType(effectId);
            if (expected != null && expected != specType)
            {
                throw new BattlePreparationException("EffectRegistry[" + effectId + "]: 内置 ID 与 Spec 类型不匹配");
            }

            foreach (var id in new[]
            {
                BattleEffectIds.PhysicalDamage,
                BattleEffectIds.MagicDamage,
                BattleEffectIds.DirectDamage,
                BattleEffectIds.Heal,
                BattleEffectIds.Defend,
                BattleEffectIds.ApplyStatus
            })
            {
                if (BuiltInType(id) == specType && id != effectId)
                {
                    throw new BattlePreparationException("EffectRegistry[" + effectId + "]: 内置 Spec 必须使用对应的稳定 ID");
                }
            }
        }

        /// <summary>查询内置 ID 对应的精确 Spec 类型；自定义或未知 ID 返回空值。</summary>
        internal static Type BuiltInType(string id)
        {
            switch (id)
            {
                case BattleEffectIds.PhysicalDamage:
                    return typeof(BattlePhysicalDamageSpec);
                case BattleEffectIds.MagicDamage:
                    return typeof(BattleMagicDamageSpec);
                case BattleEffectIds.DirectDamage:
                    return typeof(BattleDirectDamageSpec);
                case BattleEffectIds.Heal:
                    return typeof(BattleHealSpec);
                case BattleEffectIds.Defend:
                    return typeof(BattleDefendSpec);
                case BattleEffectIds.ApplyStatus:
                    return typeof(BattleApplyStatusSpec);
                default:
                    return null;
            }
        }
    }
}
