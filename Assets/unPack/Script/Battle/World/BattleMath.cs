using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 集中战斗核心使用的纯数值计算，统一整数 AT 的取整方式与 XZ 米制路径长度。
    /// 不读取或修改 World；非法数值与溢出交由调用处的准备或事务边界处理。
    /// </summary>
    internal static class BattleMath
    {
        /// <summary>
        /// 按速度基准折算基础 AT：先乘基准，再除速度并向上取整，结果至少为 1 AT。
        /// 整数余数判断保留非整除的进位；即使基础代价为零也不会产生零 AT 的排程。
        /// </summary>
        /// <param name="baseCost">尚未按速度折算的非负基础 AT。</param>
        /// <param name="speed">必须大于零的角色速度。</param>
        /// <exception cref="ArgumentOutOfRangeException">基础代价为负或速度不为正。</exception>
        /// <exception cref="OverflowException">乘速度基准或进位时超出 long 区间。</exception>
        internal static long SpeedAdjusted(long baseCost, int speed)
        {
            if (baseCost < 0 || speed <= 0)
            {
                throw new ArgumentOutOfRangeException();
            }

            var scaled = checked(baseCost * BattleRuleConstants.SpeedReference);
            var quotient = scaled / speed;
            if (scaled % speed != 0)
            {
                quotient = checked(quotient + 1);
            }

            return Math.Max(1L, quotient);
        }

        /// <summary>
        /// 累加相邻 XZ 路径点间的欧氏距离，返回以米为单位的折线路径长度。
        /// 零个或一个点的长度为零；端点、有限点和可走性由行动规划器另行校验。
        /// </summary>
        /// <exception cref="OverflowException">累加结果不是有限数。</exception>
        internal static double PathLength(IReadOnlyList<BattlePoint> path)
        {
            var length = 0.0;
            for (var index = 1; index < path.Count; index++)
            {
                length += path[index - 1].DistanceTo(path[index]);
            }

            if (double.IsNaN(length) || double.IsInfinity(length))
            {
                throw new OverflowException("路径长度溢出");
            }

            return length;
        }

        /// <summary>
        /// 把非负浮点移动 AT 向上取整成整数刻度，并在转换前拒绝非有限值和越界值。
        /// </summary>
        /// <param name="value">通常为路径米数乘每米基础 AT，尚未按速度折算。</param>
        /// <exception cref="OverflowException">输入为负、非有限或不小于 long 的上界。</exception>
        internal static long CheckedCeiling(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value >= (double)long.MaxValue || value < 0)
            {
                throw new OverflowException("移动AT溢出");
            }

            return checked((long)Math.Ceiling(value));
        }

        /// <summary>
        /// 返回从起点朝向终点的单位 XZ 方向；两点重合时保留原朝向，避免零距离除法。
        /// </summary>
        /// <param name="previous">零距离情况下保留的已有朝向。</param>
        /// <param name="start">方向起点，单位米。</param>
        /// <param name="end">方向终点，单位米。</param>
        internal static BattlePoint Direction(BattlePoint start, BattlePoint end, BattlePoint previous)
        {
            var distance = start.DistanceTo(end);
            return distance == 0 ? previous : new BattlePoint(
                (end.X - start.X) / distance,
                (end.Z - start.Z) / distance
            );
        }
    }
}
