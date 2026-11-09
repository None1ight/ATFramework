using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    internal static class BattleBuiltInEffectProcessors
    {
        internal static IEnumerable<BattleEffectProcessorRegistration> Create()
        {
            yield return BattleEffectProcessorRegistration.Create(BattleEffectIds.PhysicalDamage, new PhysicalDamage());
            yield return BattleEffectProcessorRegistration.Create(BattleEffectIds.MagicDamage, new MagicDamage());
            yield return BattleEffectProcessorRegistration.Create(BattleEffectIds.DirectDamage, new DirectDamage());
            yield return BattleEffectProcessorRegistration.Create(BattleEffectIds.Heal, new Heal());
            yield return BattleEffectProcessorRegistration.Create(BattleEffectIds.Defend, new Defend());
            yield return BattleEffectProcessorRegistration.Create(BattleEffectIds.ApplyStatus, new ApplyStatus());
        }

        private sealed class PhysicalDamage : IBattleEffectProcessor<BattlePhysicalDamageSpec>
        {
            public void Validate(BattlePhysicalDamageSpec effect)
            {
                BattleEffectAmounts.ValidateScale(effect.Amount, effect.Numerator, effect.Denominator);
            }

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
                            context.Source.Definition.Attack,
                            context.Target.Definition.Defense
                        ),
                        true
                    )
                );
            }
        }

        private sealed class MagicDamage : IBattleEffectProcessor<BattleMagicDamageSpec>
        {
            public void Validate(BattleMagicDamageSpec effect)
            {
                BattleEffectAmounts.ValidateScale(effect.Amount, effect.Numerator, effect.Denominator);
            }

            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleMagicDamageSpec effect)
            {
                return Single(
                    BattleEffectAmounts.Damage(
                        context,
                        BattleEffectAmounts.ScaledDamage(
                            effect.Amount,
                            effect.Numerator,
                            effect.Denominator,
                            context.Source.Definition.MagicAttack,
                            context.Target.Definition.MagicDefense
                        ),
                        true
                    )
                );
            }
        }

        private sealed class DirectDamage : IBattleEffectProcessor<BattleDirectDamageSpec>
        {
            public void Validate(BattleDirectDamageSpec effect)
            {
                BattleEffectAmounts.ValidateAmount(effect.Amount);
            }

            public IReadOnlyList<BattleEffectOutcome> Resolve(
                BattleEffectContext context,
                BattleDirectDamageSpec effect
            )
            {
                return Single(BattleEffectAmounts.Damage(context, effect.Amount, false));
            }
        }

        private sealed class Heal : IBattleEffectProcessor<BattleHealSpec>
        {
            public void Validate(BattleHealSpec effect)
            {
                BattleEffectAmounts.ValidateAmount(effect.Amount);
            }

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

        private sealed class Defend : IBattleEffectProcessor<BattleDefendSpec>
        {
            public void Validate(BattleDefendSpec effect)
            {
            }

            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleDefendSpec effect)
            {
                return Single(new BattleDefenseOutcome(context.Target.ActorId));
            }
        }

        private sealed class ApplyStatus : IBattleEffectProcessor<BattleApplyStatusSpec>
        {
            public void Validate(BattleApplyStatusSpec effect)
            {
                if (!BattleContentValidator.ValidId(effect.StatusId) || effect.Stacks <= 0)
                {
                    throw new BattlePreparationException("Effects.apply-status: 状态 ID 或层数非法");
                }
            }

            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleApplyStatusSpec effect)
            {
                return Single(new BattleApplyStatusOutcome(context.Target.ActorId, effect.StatusId, effect.Stacks));
            }
        }

        private static IReadOnlyList<BattleEffectOutcome> Single(BattleEffectOutcome outcome)
        {
            return Frozen.Copy(new[] { outcome });
        }
    }

    /// <summary>内置公式的唯一来源；准备阶段以零防御求保守上界，执行阶段使用实际只读目标。</summary>
    internal static class BattleEffectAmounts
    {
        internal static void ValidateAmount(int amount)
        {
            if (amount < 0)
            {
                throw new BattlePreparationException("Effects.Amount: 必须非负");
            }
        }

        internal static void ValidateScale(int amount, int numerator, int denominator)
        {
            if (amount < 0 || numerator < 0 || denominator <= 0)
            {
                throw new BattlePreparationException("Effects: 数量和倍率 schema 非法");
            }
        }

        internal static long ScaledDamage(int amount, int numerator, int denominator, int attack, int defense)
        {
            return Math.Max(1L, checked((long)amount + (long)attack * numerator / denominator - defense));
        }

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
