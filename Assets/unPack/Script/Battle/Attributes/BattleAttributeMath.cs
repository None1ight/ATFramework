using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>属性与上下文倍率共用的精确数值边界；调用者显式决定各阶段何时取整。</summary>
    public static class BattleAttributeMath
    {
        /// <summary>万分比的单位值，10000 BP 表示 100%。</summary>
        public const int BasisPoints = 10000;

        /// <summary>
        /// 基础非负整数乘以全部非负 BP 倍率，最后 Floor 一次并 checked 转 int。
        /// ContextRule 与暴击应分别调用，保留各阶段独立取整；超界抛出 OverflowException。
        /// </summary>
        public static int ScaleBasisPoints(int basis, IEnumerable<int> multiplierBp)
        {
            if (basis < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(basis));
            }

            if (multiplierBp == null)
            {
                throw new ArgumentNullException(nameof(multiplierBp));
            }

            var result = BattleExactRational.Integer(basis);
            foreach (var multiplier in multiplierBp)
            {
                if (multiplier < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(multiplierBp), "倍率不得为负");
                }

                result = result.Multiply(BattleExactRational.Ratio(multiplier, BasisPoints));
            }

            return result.FloorToInt32Checked();
        }
    }
}
