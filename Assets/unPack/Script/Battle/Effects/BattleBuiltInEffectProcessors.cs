using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>内置无状态效果处理器的注册工厂；数值全部从上下文的宿主参数包解析，所有结果交回事务校验与写入。</summary>
    internal static class BattleBuiltInEffectProcessors
    {
        /// <summary>按固定顺序生成六种内置处理器的注册绑定；每次枚举创建新的无状态处理器实例。</summary>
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

        /// <summary>读取来源物攻、目标物防和宿主参数包的纯计算处理器。</summary>
        private sealed class PhysicalDamageProcessor : IBattleEffectProcessor<BattlePhysicalDamageSpec>
        {
            /// <summary>纯行为 Spec 本身只保存可选参数键；实际数值合法性由准备阶段结合宿主参数包校验。</summary>
            public void Validate(BattlePhysicalDamageSpec effect)
            {
                BattleEffectAmounts.ValidateKeyName(effect.ValueKey, "ValueKey");
                BattleEffectAmounts.ValidateKeyName(effect.ScaleKey, "ScaleKey");
            }

            /// <summary>从宿主参数包读取固定值与万分比攻击倍率减防后，再乘状态层数并处理防御姿态。</summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(
                BattleEffectContext context,
                BattlePhysicalDamageSpec effect
            )
            {
                var baseValue = context.Parameters.ResolveBaseValue(effect.ValueKey);
                var scaleBp = context.Parameters.ResolveScaleBp(effect.ScaleKey);
                return Single(
                    BattleEffectAmounts.Damage(
                        context,
                        BattleEffectAmounts.ScaledDamageBp(
                            baseValue,
                            scaleBp,
                            context.Source.Attributes.Attack,
                            context.Target.Attributes.Defense
                        ),
                        true
                    )
                );
            }
        }

        /// <summary>读取来源魔攻、目标魔防和宿主参数包的纯计算处理器。</summary>
        private sealed class MagicDamageProcessor : IBattleEffectProcessor<BattleMagicDamageSpec>
        {
            /// <summary>纯行为 Spec 本身只保存可选参数键；实际数值合法性由准备阶段结合宿主参数包校验。</summary>
            public void Validate(BattleMagicDamageSpec effect)
            {
                BattleEffectAmounts.ValidateKeyName(effect.ValueKey, "ValueKey");
                BattleEffectAmounts.ValidateKeyName(effect.ScaleKey, "ScaleKey");
            }

            /// <summary>从宿主参数包读取固定值与万分比魔攻倍率减魔防后，再乘状态层数并处理防御姿态。</summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleMagicDamageSpec effect)
            {
                var baseValue = context.Parameters.ResolveBaseValue(effect.ValueKey);
                var scaleBp = context.Parameters.ResolveScaleBp(effect.ScaleKey);
                return Single(
                    BattleEffectAmounts.Damage(
                        context,
                        BattleEffectAmounts.ScaledDamageBp(
                            baseValue,
                            scaleBp,
                            context.Source.Attributes.MagicAttack,
                            context.Target.Attributes.MagicDefense
                        ),
                        true
                    )
                );
            }
        }

        /// <summary>忽略双防与防御姿态的固定伤害处理器；数值读取自宿主参数包。</summary>
        private sealed class DirectDamageProcessor : IBattleEffectProcessor<BattleDirectDamageSpec>
        {
            /// <summary>校验可选参数键名称合法性；实际数值由准备阶段结合宿主参数包校验。</summary>
            public void Validate(BattleDirectDamageSpec effect)
            {
                BattleEffectAmounts.ValidateKeyName(effect.ValueKey, "ValueKey");
            }

            /// <summary>从宿主参数包读取固定伤害，按当前状态层数放大，忽略双防与防御姿态。</summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(
                BattleEffectContext context,
                BattleDirectDamageSpec effect
            )
            {
                var baseValue = context.Parameters.ResolveBaseValue(effect.ValueKey);
                return Single(BattleEffectAmounts.Damage(context, baseValue, false));
            }
        }

        /// <summary>从宿主参数包读取固定治疗量并按状态层数放大的处理器；最终可恢复量由运行时决定。</summary>
        private sealed class HealProcessor : IBattleEffectProcessor<BattleHealSpec>
        {
            /// <summary>校验可选参数键名称合法性；实际治疗量由准备阶段结合宿主参数包校验。</summary>
            public void Validate(BattleHealSpec effect)
            {
                BattleEffectAmounts.ValidateKeyName(effect.ValueKey, "ValueKey");
            }

            /// <summary>以 checked 乘法按当前状态层数放大宿主治疗量；最终可恢复量由运行时按缺失 HP 裁剪。</summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleHealSpec effect)
            {
                var baseValue = context.Parameters.ResolveBaseValue(effect.ValueKey);
                return Single(
                    new BattleHealOutcome(
                        context.Target.ActorId,
                        checked(baseValue * (context.Status?.Stacks ?? 1))
                    )
                );
            }
        }

        /// <summary>生成防御姿态请求的无参数处理器。</summary>
        private sealed class DefendProcessor : IBattleEffectProcessor<BattleDefendSpec>
        {
            /// <summary>防御 Spec 不含可变参数，准备阶段无需额外数值校验。</summary>
            public void Validate(BattleDefendSpec effect)
            {
            }

            /// <summary>为当前目标生成进入防御姿态的请求；实际写入和事件发布属于事务。</summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleDefendSpec effect)
            {
                return Single(new BattleDefenseOutcome(context.Target.ActorId));
            }
        }

        /// <summary>生成有限状态施加请求的过渡处理器（Phase 4 随旧状态体系移除）。</summary>
        private sealed class ApplyStatusProcessor : IBattleEffectProcessor<BattleApplyStatusSpec>
        {
            /// <summary>准备阶段检查状态 ID 格式与正层数；目录存在性和层数上限由内容校验器继续检查。</summary>
            public void Validate(BattleApplyStatusSpec effect)
            {
                if (!BattleContentValidator.ValidId(effect.StatusId) || effect.Stacks <= 0)
                {
                    throw new BattlePreparationException("Effects.apply-status: 状态 ID 或层数非法");
                }
            }

            /// <summary>为当前目标生成一次独立状态施加请求，不在处理器中创建或缓存运行实例。</summary>
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleApplyStatusSpec effect)
            {
                return Single(new BattleApplyStatusOutcome(context.Target.ActorId, effect.StatusId, effect.Stacks));
            }
        }

        /// <summary>将一个受控结果包装为只读列表；结果仍需由事务校验与应用。</summary>
        private static IReadOnlyList<BattleEffectOutcome> Single(BattleEffectOutcome outcome)
        {
            return Frozen.Copy(new[] { outcome });
        }
    }

    /// <summary>内置公式与宿主参数校验的唯一来源；准备阶段以零防御求保守上界，执行阶段读取实际目标快照。</summary>
    internal static class BattleEffectAmounts
    {
        /// <summary>校验可选参数键不能只包含空白字符。</summary>
        internal static void ValidateKeyName(string key, string fieldName)
        {
            if (key != null && string.IsNullOrWhiteSpace(key))
            {
                throw new BattlePreparationException("Effects." + fieldName + ": 参数键不能为空白");
            }
        }

        /// <summary>拒绝负的固定数量，供固定伤害与治疗的准备校验共用。</summary>
        internal static void ValidateAmount(int amount)
        {
            if (amount < 0)
            {
                throw new BattlePreparationException("Effects.Amount: 必须非负");
            }
        }

        /// <summary>拒绝负基础值或负万分比倍率，确保执行期公式安全。</summary>
        internal static void ValidateScaleBp(int baseValue, int scaleBp)
        {
            if (baseValue < 0 || scaleBp < 0)
            {
                throw new BattlePreparationException("Effects: 基础值与万分比倍率必须非负");
            }
        }

        /// <summary>
        /// 在准备阶段校验单项效果与宿主参数包的匹配性、参数键存在性与数值合法区间。
        /// </summary>
        internal static void ValidateHostParameters(
            BattleEffectDefinition effect,
            BattleEffectParameters hostParameters,
            string path
        )
        {
            if (effect == null)
            {
                return;
            }

            if (effect.HasInvalidLegacyScale)
            {
                throw new BattlePreparationException(path + ": 数量或倍率 schema 非法");
            }

            var parameters = ResolveEffectiveParameters(effect, hostParameters);
            try
            {
                if (effect.Spec is BattlePhysicalDamageSpec physical)
                {
                    ValidateScaleBp(
                        parameters.ResolveBaseValue(physical.ValueKey),
                        parameters.ResolveScaleBp(physical.ScaleKey)
                    );
                }
                else if (effect.Spec is BattleMagicDamageSpec magic)
                {
                    ValidateScaleBp(
                        parameters.ResolveBaseValue(magic.ValueKey),
                        parameters.ResolveScaleBp(magic.ScaleKey)
                    );
                }
                else if (effect.Spec is BattleDirectDamageSpec direct)
                {
                    ValidateAmount(parameters.ResolveBaseValue(direct.ValueKey));
                }
                else if (effect.Spec is BattleHealSpec heal)
                {
                    ValidateAmount(parameters.ResolveBaseValue(heal.ValueKey));
                }
                else if (effect.Spec is BattleEventAmountSpec eventAmount)
                {
                    var scaleBp = parameters.ResolveScaleBp(eventAmount.ScaleKey);
                    if (scaleBp < 0)
                    {
                        throw new BattlePreparationException(path + ": 实际损血比例万分比必须非负");
                    }
                }
                else if (effect.Spec is BattleApplyBuffSpec applyBuff)
                {
                    var stacks = parameters.ResolveStacks(applyBuff.StacksKey);
                    if (stacks < 1 || stacks > BattleFeatureLimits.MaxLayersPerBuff)
                    {
                        throw new BattlePreparationException(path + ": Buff 施加层数超出合法区间");
                    }
                }
            }
            catch (OverflowException)
            {
                throw new BattlePreparationException(path + ": 宿主参数超出 Int32 范围");
            }
        }

        /// <summary>
        /// 解析单条效果实际生效的参数包：宿主显式提供非默认参数包时以宿主为准，否则兼容旧内联标量参数。
        /// </summary>
        internal static BattleEffectParameters ResolveEffectiveParameters(
            BattleEffectDefinition effect,
            BattleEffectParameters hostParameters
        )
        {
            if (hostParameters != null && !hostParameters.IsDefault)
            {
                return hostParameters;
            }

            if (effect != null && effect.InlineParameters != null)
            {
                return effect.InlineParameters;
            }

            return hostParameters ?? BattleEffectParameters.Empty;
        }

        /// <summary>
        /// 用长整数计算固定值加攻击乘万分比除 10000，再减防御，最后取至少 1；整数除法先于减防和保底。
        /// </summary>
        internal static long ScaledDamageBp(int baseValue, int scaleBp, int attack, int defense)
        {
            return Math.Max(
                1L,
                checked((long)baseValue + (long)attack * scaleBp / BattleEffectParameters.DefaultScaleBp - defense)
            );
        }

        /// <summary>先乘当前状态层数；需服从防御时再按冻结除数向上取整且至少 1，最后 checked 转为 Int32 请求。</summary>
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

        /// <summary>为内置伤害和治疗结合宿主参数包求未乘层数的保守上界；双防按零处理，未知或非数量效果返回假。</summary>
        internal static bool TryMaximum(
            BattleEffectDefinition effect,
            BattleEffectParameters hostParameters,
            ActorDefinition source,
            out long maximum
        )
        {
            var parameters = ResolveEffectiveParameters(effect, hostParameters);
            var spec = effect?.Spec;
            if (spec is BattlePhysicalDamageSpec physical)
            {
                maximum = ScaledDamageBp(
                    parameters.ResolveBaseValue(physical.ValueKey),
                    parameters.ResolveScaleBp(physical.ScaleKey),
                    source.Attack,
                    0
                );
            }
            else if (spec is BattleMagicDamageSpec magic)
            {
                maximum = ScaledDamageBp(
                    parameters.ResolveBaseValue(magic.ValueKey),
                    parameters.ResolveScaleBp(magic.ScaleKey),
                    source.MagicAttack,
                    0
                );
            }
            else if (spec is BattleDirectDamageSpec direct)
            {
                maximum = parameters.ResolveBaseValue(direct.ValueKey);
            }
            else if (spec is BattleHealSpec heal)
            {
                maximum = parameters.ResolveBaseValue(heal.ValueKey);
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
