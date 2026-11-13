using System;

namespace ATFramework.Battle
{
    /// <summary>类型化效果配置的基类；外部实现须只保存不可变标量与稳定 ID，不持有 World、Actor 或服务对象。</summary>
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

    /// <summary>物理伤害配置：固定值加攻击倍率后减物防，至少为 1，再乘状态层数并处理防御姿态。</summary>
    public sealed class BattlePhysicalDamageSpec : BattleEffectSpec
    {
        /// <summary>未乘状态层数的固定数量；由对应效果类型决定伤害或治疗语义。</summary>
        public int Amount
        {
            get;
        }
        /// <summary>攻击属性倍率的非负分子；乘法使用长整数，除法按整数截断。</summary>
        public int Numerator
        {
            get;
        }
        /// <summary>攻击属性倍率的正分母；准备阶段拒绝零或负值。</summary>
        public int Denominator
        {
            get;
        }

        /// <summary>
        /// 保存固定伤害与攻击属性倍率；构造时不读取战斗，非负数量和正分母由处理器在准备阶段校验。
        /// </summary>
        public BattlePhysicalDamageSpec(
            int amount = 0,
            int numerator = 1,
            int denominator = 1
        ) : base(
            BattleEffectIds.PhysicalDamage
        )
        {
            Amount = amount;
            Numerator = numerator;
            Denominator = denominator;
        }
    }

    /// <summary>魔法伤害配置：固定值加魔攻倍率后减魔防，至少为 1，再乘状态层数并处理防御姿态。</summary>
    public sealed class BattleMagicDamageSpec : BattleEffectSpec
    {
        /// <summary>未乘状态层数的固定数量；由对应效果类型决定伤害或治疗语义。</summary>
        public int Amount
        {
            get;
        }
        /// <summary>攻击属性倍率的非负分子；乘法使用长整数，除法按整数截断。</summary>
        public int Numerator
        {
            get;
        }
        /// <summary>攻击属性倍率的正分母；准备阶段拒绝零或负值。</summary>
        public int Denominator
        {
            get;
        }

        /// <summary>
        /// 保存固定伤害与攻击属性倍率；构造时不读取战斗，非负数量和正分母由处理器在准备阶段校验。
        /// </summary>
        public BattleMagicDamageSpec(
            int amount = 0,
            int numerator = 1,
            int denominator = 1
        ) : base(
            BattleEffectIds.MagicDamage
        )
        {
            Amount = amount;
            Numerator = numerator;
            Denominator = denominator;
        }
    }

    /// <summary>固定直接伤害配置；允许为零，忽略双防与防御姿态，仅按当前状态层数放大。</summary>
    public sealed class BattleDirectDamageSpec : BattleEffectSpec
    {
        /// <summary>未乘状态层数的固定数量；由对应效果类型决定伤害或治疗语义。</summary>
        public int Amount
        {
            get;
        }

        /// <summary>
        /// 保存非负固定伤害；层数放大在执行时进行，双防和防御姿态均不参与。
        /// </summary>
        public BattleDirectDamageSpec(int amount) : base(BattleEffectIds.DirectDamage)
        {
            Amount = amount;
        }
    }

    /// <summary>固定治疗量配置；先按当前状态层数放大，再由运行时裁剪到目标缺失 HP。</summary>
    public sealed class BattleHealSpec : BattleEffectSpec
    {
        /// <summary>未乘状态层数的固定数量；由对应效果类型决定伤害或治疗语义。</summary>
        public int Amount
        {
            get;
        }

        /// <summary>
        /// 保存非负固定治疗量；层数放大及缺失 HP 裁剪分别在公式和运行时阶段处理。
        /// </summary>
        public BattleHealSpec(int amount) : base(BattleEffectIds.Heal)
        {
            Amount = amount;
        }
    }

    /// <summary>进入防御姿态的无参数配置；减伤除数读取本场冻结规则。</summary>
    public sealed class BattleDefendSpec : BattleEffectSpec
    {
        /// <summary>
        /// 创建不含额外参数的防御配置；实际减伤读取本场规则。
        /// </summary>
        public BattleDefendSpec() : base(BattleEffectIds.Defend)
        {
        }
    }

    /// <summary>引用本场有限状态定义的配置；不携带状态实例，也不决定刷新或合并规则。</summary>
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

        /// <summary>
        /// 保存状态目录 ID 与请求层数；引用存在性和最大层数由准备校验确认。
        /// </summary>
        public BattleApplyStatusSpec(string statusId, int stacks = 1) : base(BattleEffectIds.ApplyStatus)
        {
            StatusId = statusId;
            Stacks = stacks;
        }
    }

    /// <summary>旧标量与内置 Spec 的双向兼容投影；只转换数据形态，伤害公式由 BattleEffectAmounts 统一实现。</summary>
    internal static class BattleBuiltInEffectSpecs
    {
        /// <summary>
        /// 为内置稳定 ID 创建对应 Spec；未知 ID 返回空值，保留给旧 handler 处理。
        /// </summary>
        internal static BattleEffectSpec FromLegacy(BattleEffectDefinition effect)
        {
            switch (effect.EffectId)
            {
                case BattleEffectIds.PhysicalDamage:
                    return new BattlePhysicalDamageSpec(effect.Amount, effect.Numerator, effect.Denominator);
                case BattleEffectIds.MagicDamage:
                    return new BattleMagicDamageSpec(effect.Amount, effect.Numerator, effect.Denominator);
                case BattleEffectIds.DirectDamage:
                    return new BattleDirectDamageSpec(effect.Amount);
                case BattleEffectIds.Heal:
                    return new BattleHealSpec(effect.Amount);
                case BattleEffectIds.Defend:
                    return new BattleDefendSpec();
                case BattleEffectIds.ApplyStatus:
                    return new BattleApplyStatusSpec(effect.StatusId, effect.Stacks);
                default:
                    return null;
            }
        }

        // 旧公开字段继续提供内置配置的精确投影，供既有校验及调用方迁移；公式不在这里实现。
        /// <summary>
        /// 把内置 Spec 的标量投影到兼容字段；自定义类型保留默认投影，不在此实现任何公式。
        /// </summary>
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
            if (spec is BattlePhysicalDamageSpec physical)
            {
                amount = physical.Amount;
                numerator = physical.Numerator;
                denominator = physical.Denominator;
            }
            else if (spec is BattleMagicDamageSpec magic)
            {
                amount = magic.Amount;
                numerator = magic.Numerator;
                denominator = magic.Denominator;
            }
            else if (spec is BattleDirectDamageSpec direct)
            {
                amount = direct.Amount;
            }
            else if (spec is BattleHealSpec heal)
            {
                amount = heal.Amount;
            }
            else if (spec is BattleApplyStatusSpec status)
            {
                statusId = status.StatusId;
                stacks = status.Stacks;
            }
        }

        /// <summary>
        /// 确认 Spec 的 ID 与精确内置类型配对；只有这种类型化输入可安全交给旧 handler。
        /// </summary>
        internal static bool HasLegacyProjection(BattleEffectSpec spec)
        {
            return spec != null && BuiltInType(spec.EffectId) == spec.GetType();
        }

        /// <summary>
        /// 保护内置 ID 与 Spec 的一对一关系；禁止借用内置 ID 或将内置 Spec 注册成其他 ID。
        /// </summary>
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
            }

            )
            {
                if (BuiltInType(id) == specType && id != effectId)
                {
                    throw new BattlePreparationException("EffectRegistry[" + effectId + "]: 内置 Spec 必须使用对应的稳定 ID");
                }
            }
        }

        /// <summary>
        /// 查询内置 ID 对应的精确 Spec 类型；自定义或未知 ID 返回空值。
        /// </summary>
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
