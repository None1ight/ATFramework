using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    internal static class BattleMath
    {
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

        internal static long CheckedCeiling(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value >= (double)long.MaxValue || value < 0)
            {
                throw new OverflowException("移动AT溢出");
            }

            return checked((long)Math.Ceiling(value));
        }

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
