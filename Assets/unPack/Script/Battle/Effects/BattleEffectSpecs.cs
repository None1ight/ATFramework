using System;

namespace ATFramework.Battle
{
    /// <summary>
    /// 类型化效果配置只保存不可变标量与稳定 ID。外部实现必须保持不可变，不能持有 World、Actor 或服务对象。
    /// 配置合法性留在准备阶段校验；构造配置本身不读取当前战斗。
    /// </summary>
    public abstract class BattleEffectSpec
    {
        public string EffectId
        {
            get;
        }

        protected BattleEffectSpec(string effectId)
        {
            EffectId = effectId;
        }
    }

    /// <summary>物理伤害：先加固定值和攻击倍率，再减物防；至少为 1，最后处理状态层数和防御。</summary>
    public sealed class BattlePhysicalDamageSpec : BattleEffectSpec
    {
        public int Amount
        {
            get;
        }
        public int Numerator
        {
            get;
        }
        public int Denominator
        {
            get;
        }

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

    public sealed class BattleMagicDamageSpec : BattleEffectSpec
    {
        public int Amount
        {
            get;
        }
        public int Numerator
        {
            get;
        }
        public int Denominator
        {
            get;
        }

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

    /// <summary>固定直接伤害允许为零，忽略防御姿态和双防，只按有限状态层数放大。</summary>
    public sealed class BattleDirectDamageSpec : BattleEffectSpec
    {
        public int Amount
        {
            get;
        }

        public BattleDirectDamageSpec(int amount) : base(BattleEffectIds.DirectDamage)
        {
            Amount = amount;
        }
    }

    public sealed class BattleHealSpec : BattleEffectSpec
    {
        public int Amount
        {
            get;
        }

        public BattleHealSpec(int amount) : base(BattleEffectIds.Heal)
        {
            Amount = amount;
        }
    }

    public sealed class BattleDefendSpec : BattleEffectSpec
    {
        public BattleDefendSpec() : base(BattleEffectIds.Defend)
        {
        }
    }

    /// <summary>只引用已冻结的有限状态定义；不携带状态实例，也不决定刷新或合并规则。</summary>
    public sealed class BattleApplyStatusSpec : BattleEffectSpec
    {
        public string StatusId
        {
            get;
        }
        public int Stacks
        {
            get;
        }

        public BattleApplyStatusSpec(string statusId, int stacks = 1) : base(BattleEffectIds.ApplyStatus)
        {
            StatusId = statusId;
            Stacks = stacks;
        }
    }

    internal static class BattleBuiltInEffectSpecs
    {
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

        internal static bool HasLegacyProjection(BattleEffectSpec spec)
        {
            return spec != null && BuiltInType(spec.EffectId) == spec.GetType();
        }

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

        private static Type BuiltInType(string id)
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
