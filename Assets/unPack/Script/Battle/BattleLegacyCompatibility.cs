using System;

namespace ATFramework.Battle
{
    /// <summary>旧四指令规则的准备适配；保留既有诊断和取整顺序，显式能力目录不依赖这些专用字段。</summary>
    internal static class BattleLegacyCompatibility
    {
        /// <summary>
        /// 仅为旧默认目录检查专用四指令规则；在运行态创建前确认 AT、距离及火球倍率合法。
        /// </summary>
        internal static void ValidateRules(BattleRules rules)
        {
            At(rules.AttackRecovery, "Rules.AttackRecovery");
            At(rules.DefendRecovery, "Rules.DefendRecovery");
            At(rules.WaitRecovery, "Rules.WaitRecovery");
            At(rules.FireballCast, "Rules.FireballCast");
            At(rules.FireballRecovery, "Rules.FireballRecovery");
            Check(rules.FireballEp >= 0, "Rules.FireballEp", "必须非负");
            Distance(rules.FireballRange, "Rules.FireballRange");
            Distance(rules.FireballRadius, "Rules.FireballRadius");
            Check(rules.FireballBaseDamage >= 0, "Rules.FireballBaseDamage", "必须非负");
            Check(rules.FireballMagicNumerator >= 0, "Rules.FireballMagicNumerator", "必须非负");
            Check(rules.FireballMagicDenominator > 0, "Rules.FireballMagicDenominator", "必须大于零");
        }

        /// <summary>
        /// 检查旧四指令与角色属性组合的伤害、移动恢复和吟唱 AT 上界；保留既有拒绝顺序与诊断路径。
        /// </summary>
        /// <remarks>movementAt 是按移动预算计算并向上取整的基础 AT，尚未按速度折算。</remarks>
        internal static void ValidateActor(ActorDefinition actor, BattleRules rules, double movementAt, string path)
        {
            // 保留旧四指令准备诊断与取整顺序；通用目录另按实际授予定义校验。
            var maximumMagicDamage = (long)rules.FireballBaseDamage
                + (long)actor.MagicAttack
                * rules.FireballMagicNumerator
                / rules.FireballMagicDenominator;
            Check(maximumMagicDamage <= int.MaxValue, path + ".MagicAttack", "与 Rules 火球倍率组合后的伤害超过 Int32 上限");
            var maximumRecovery = Math.Max(
                Math.Max(rules.AttackRecovery, rules.DefendRecovery),
                Math.Max(rules.WaitRecovery, rules.FireballRecovery)
            );
            try
            {
                BattleRuntime.SpeedAdjusted(checked(maximumRecovery + (long)movementAt), actor.Speed);
            }
            catch (OverflowException)
            {
                throw new BattlePreparationException(path + ".MovementBudget: 移动 AT 与 Rules 恢复 AT 的总和超出可折算区间");
            }

            if (!actor.CanUseFireball)
            {
                return;
            }

            try
            {
                var castAt = BattleRuntime.SpeedAdjusted(rules.FireballCast, actor.Speed);
                var recoveryAt = BattleRuntime.SpeedAdjusted(
                    checked(rules.FireballRecovery + (long)movementAt),
                    actor.Speed
                );
                _ = checked(castAt + recoveryAt);
            }
            catch (OverflowException)
            {
                throw new BattlePreparationException(
                    path + ".Speed / Rules.FireballCast / Rules.FireballRecovery: 吟唱与移动恢复分别按速度折算后的总 AT 溢出"
                );
            }
        }

        /// <summary>
        /// 检查基础 AT 非负且乘速度基准不会溢出；path 用于定位原始配置字段。
        /// </summary>
        private static void At(long value, string path)
        {
            Check(value >= 0 && value <= long.MaxValue / BattleRuleConstants.SpeedReference, path, "必须非负且乘速度基准后不溢出");
        }

        /// <summary>
        /// 检查米制距离有限非负且转换毫米不溢出；不进行任何空间查询。
        /// </summary>
        private static void Distance(double value, string path)
        {
            Check(
                !double.IsNaN(
                    value
                ) && !double.IsInfinity(
                    value
                ) && value >= 0 && value * BattleRuleConstants.MillimetresPerMetre < (double)long.MaxValue,
                path,
                "必须为有限非负数且毫米换算不溢出"
            );
        }

        /// <summary>
        /// 条件失败时按原字段路径抛出准备异常，保持旧输入诊断格式。
        /// </summary>
        private static void Check(bool valid, string path, string reason)
        {
            if (!valid)
            {
                throw new BattlePreparationException(path + ": " + reason);
            }
        }
    }
}
