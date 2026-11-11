using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>内置无状态效果处理器的注册工厂；所有结果交回事务校验与写入。</summary>
    internal static class BattleBuiltInEffectProcessors
    {
        /// <summary>
        /// 按固定顺序生成六种内置处理器的注册绑定；每次枚举创建新的无状态处理器实例。
        /// </summary>
        internal static IEnumerable<BattleEffectProcessorRegistration> Create()
        {
            yield return BattleEffectProcessorRegistration.Create(BattleEffectIds.PhysicalDamage, new PhysicalDamageProcessor());
            yield return BattleEffectProcessorRegistration.Create(BattleEffectIds.MagicDamage, new MagicDamageProcessor());
            yield return BattleEffectProcessorRegistration.Create(BattleEffectIds.DirectDamage, new DirectDamageProcessor());
            yield return BattleEffectProcessorRegistration.Create(BattleEffectIds.Heal, new HealProcessor());
            yield return BattleEffectProcessorRegistration.Create(BattleEffectIds.Defend, new DefendProcessor());
            yield return BattleEffectProcessorRegistration.Create(BattleEffectIds.ApplyStatus, new ApplyStatusProcessor());
            foreach (var registration in BattleBuffEffectProcessors.Create())
            {
                yield return registration;
            }
        }

        /// <summary>读取来源物攻和目标物防的纯计算处理器。</summary>
        private sealed class PhysicalDamageProcessor : IBattleEffectProcessor<BattlePhysicalDamageSpec>
        {
            /// <summary>
            /// 准备阶段校验固定数量、倍率分子非负且分母为正；非法配置抛出准备异常。
            /// </summary>
            public void Validate(BattlePhysicalDamageSpec effect)
            {
                BattleEffectAmounts.ValidateScale(effect.Amount, effect.Numerator, effect.Denominator);
            }

            /// <summary>
            /// 先计算固定值与攻击倍率减防后的伤害，再乘状态层数并处理防御姿态，返回当前目标的请求。
            /// </summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(
                BattleEffectContext context,
                BattlePhysicalDamageSpec effect
            )
            {
                return Single(
                    BattleEffectAmounts.Damage(
                        context,
                        BattleEffectAmounts.ScaledDamage(
                            effect.Amount,
                            effect.Numerator,
                            effect.Denominator,
                            context.Source.Attributes.Attack,
                            context.Target.Attributes.Defense
                        ),
                        true
                    )
                );
            }
        }

        /// <summary>读取来源魔攻和目标魔防的纯计算处理器。</summary>
        private sealed class MagicDamageProcessor : IBattleEffectProcessor<BattleMagicDamageSpec>
        {
            /// <summary>
            /// 准备阶段校验固定数量、倍率分子非负且分母为正；非法配置抛出准备异常。
            /// </summary>
            public void Validate(BattleMagicDamageSpec effect)
            {
                BattleEffectAmounts.ValidateScale(effect.Amount, effect.Numerator, effect.Denominator);
            }

            /// <summary>
            /// 先计算固定值与攻击倍率减防后的伤害，再乘状态层数并处理防御姿态，返回当前目标的请求。
            /// </summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleMagicDamageSpec effect)
            {
                return Single(
                    BattleEffectAmounts.Damage(
                        context,
                        BattleEffectAmounts.ScaledDamage(
                            effect.Amount,
                            effect.Numerator,
                            effect.Denominator,
                            context.Source.Attributes.MagicAttack,
                            context.Target.Attributes.MagicDefense
                        ),
                        true
                    )
                );
            }
        }

        /// <summary>忽略双防与防御姿态的固定伤害处理器。</summary>
        private sealed class DirectDamageProcessor : IBattleEffectProcessor<BattleDirectDamageSpec>
        {
            /// <summary>
            /// 准备阶段拒绝负的固定伤害；允许零伤害。
            /// </summary>
            public void Validate(BattleDirectDamageSpec effect)
            {
                BattleEffectAmounts.ValidateAmount(effect.Amount);
            }

            /// <summary>
            /// 按当前状态层数放大固定伤害，忽略双防与防御姿态，只返回当前目标。
            /// </summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(
                BattleEffectContext context,
                BattleDirectDamageSpec effect
            )
            {
                return Single(BattleEffectAmounts.Damage(context, effect.Amount, false));
            }
        }

        /// <summary>按当前状态层数放大固定治疗量的处理器；最终可恢复量由运行时决定。</summary>
        private sealed class HealProcessor : IBattleEffectProcessor<BattleHealSpec>
        {
            /// <summary>
            /// 准备阶段拒绝负的固定治疗量。
            /// </summary>
            public void Validate(BattleHealSpec effect)
            {
                BattleEffectAmounts.ValidateAmount(effect.Amount);
            }

            /// <summary>
            /// 以 checked 乘法按当前状态层数放大治疗量；最终可恢复量由运行时按缺失 HP 裁剪。
            /// </summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleHealSpec effect)
            {
                return Single(
                    new BattleHealOutcome(
                        context.Target.ActorId,
                        checked(effect.Amount * (context.Status?.Stacks ?? 1))
                    )
                );
            }
        }

        /// <summary>生成防御姿态请求的无参数处理器。</summary>
        private sealed class DefendProcessor : IBattleEffectProcessor<BattleDefendSpec>
        {
            /// <summary>
            /// 防御 Spec 不含可变参数，准备阶段无需额外数值校验。
            /// </summary>
            public void Validate(BattleDefendSpec effect)
            {
            }

            /// <summary>
            /// 为当前目标生成进入防御姿态的请求；实际写入和事件发布属于事务。
            /// </summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleDefendSpec effect)
            {
                return Single(new BattleDefenseOutcome(context.Target.ActorId));
            }
        }

        /// <summary>生成有限状态施加请求的处理器；状态目录引用与层数上限另由准备校验确认。</summary>
        private sealed class ApplyStatusProcessor : IBattleEffectProcessor<BattleApplyStatusSpec>
        {
            /// <summary>
            /// 准备阶段检查状态 ID 格式与正层数；目录存在性和层数上限由内容校验器继续检查。
            /// </summary>
            public void Validate(BattleApplyStatusSpec effect)
            {
                if (!BattleContentValidator.ValidId(effect.StatusId) || effect.Stacks <= 0)
                {
                    throw new BattlePreparationException("Effects.apply-status: 状态 ID 或层数非法");
                }
            }

            /// <summary>
            /// 为当前目标生成一次独立状态施加请求，不在处理器中创建或缓存运行实例。
            /// </summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleApplyStatusSpec effect)
            {
                return Single(new BattleApplyStatusOutcome(context.Target.ActorId, effect.StatusId, effect.Stacks));
            }
        }

        /// <summary>
        /// 将一个受控结果包装为只读列表；结果仍需由事务校验与应用。
        /// </summary>
        private static IReadOnlyList<BattleEffectOutcome> Single(BattleEffectOutcome outcome)
        {
            return Frozen.Copy(new[] { outcome });
        }
    }

    /// <summary>内置公式的唯一来源；准备阶段以零防御求保守上界，执行阶段读取实际目标快照。</summary>
    internal static class BattleEffectAmounts
    {
        /// <summary>
        /// 拒绝负的固定数量，供固定伤害与治疗的准备校验共用。
        /// </summary>
        internal static void ValidateAmount(int amount)
        {
            if (amount < 0)
            {
                throw new BattlePreparationException("Effects.Amount: 必须非负");
            }
        }

        /// <summary>
        /// 拒绝负数量、负倍率分子和非正分母，避免执行期公式出现非法倍率。
        /// </summary>
        internal static void ValidateScale(int amount, int numerator, int denominator)
        {
            if (amount < 0 || numerator < 0 || denominator <= 0)
            {
                throw new BattlePreparationException("Effects: 数量和倍率 schema 非法");
            }
        }

        /// <summary>
        /// 用长整数计算固定值加攻击乘分子除分母，再减防御，最后取至少 1；整数除法先于减防和保底。
        /// </summary>
        internal static long ScaledDamage(int amount, int numerator, int denominator, int attack, int defense)
        {
            return Math.Max(1L, checked((long)amount + (long)attack * numerator / denominator - defense));
        }

        /// <summary>
        /// 先乘当前状态层数；需服从防御时再按冻结除数向上取整且至少 1，最后 checked 转为 Int32 请求。
        /// </summary>
        internal static BattleDamageOutcome Damage(BattleEffectContext context, long raw, bool respectsDefending)
        {
            raw = checked(raw * (context.Status?.Stacks ?? 1));
            if (respectsDefending && context.Target.IsDefending)
            {
                raw = Math.Max(
                    1L,
                    checked(raw + context.Rules.DefenseDamageDivisor - 1) / context.Rules.DefenseDamageDivisor
                );
            }

            return new BattleDamageOutcome(context.Target.ActorId, checked((int)raw));
        }

        /// <summary>
        /// 为内置伤害和治疗求未乘层数的保守上界；双防按零处理，未知或非数量效果返回假。
        /// </summary>
        internal static bool TryMaximum(BattleEffectSpec spec, ActorDefinition source, out long maximum)
        {
            if (spec is BattlePhysicalDamageSpec physical)
            {
                maximum = ScaledDamage(physical.Amount, physical.Numerator, physical.Denominator, source.Attack, 0);
            }
            else if (spec is BattleMagicDamageSpec magic)
            {
                maximum = ScaledDamage(magic.Amount, magic.Numerator, magic.Denominator, source.MagicAttack, 0);
            }
            else if (spec is BattleDirectDamageSpec direct)
            {
                maximum = direct.Amount;
            }
            else if (spec is BattleHealSpec heal)
            {
                maximum = heal.Amount;
            }
            else
            {
                maximum = 0;
                return false;
            }

            return true;
        }
    }
}
