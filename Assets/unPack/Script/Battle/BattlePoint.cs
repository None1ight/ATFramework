using System;

namespace ATFramework.Battle
{
    /// <summary>以米为单位的逻辑地面 X/Z 值；不持有 Unity Transform，高度与坐标转换由空间适配层负责。</summary>
    public readonly struct BattlePoint : IEquatable<BattlePoint>
    {
        /// <summary>逻辑地面 X 坐标，单位米。</summary>
        public double X
        {
            get;
        }
        /// <summary>逻辑地面 Z 坐标，单位米。</summary>
        public double Z
        {
            get;
        }
        /// <summary>
        /// 两个坐标均不是 NaN 或无穷大时为真；范围与可走性另由空间规则校验。
        /// </summary>
        public bool IsFinite => !double.IsNaN(X) && !double.IsInfinity(X) && !double.IsNaN(Z) && !double.IsInfinity(Z);

        /// <summary>
        /// 保存米制 X/Z 值；构造时不限制有限值，调用边界负责拒绝非法坐标。
        /// </summary>
        public BattlePoint(double x, double z)
        {
            X = x;
            Z = z;
        }

        /// <summary>
        /// 返回地面 X/Z 欧氏距离，单位米；不包含寻路绕行或高度差，非法输入会传播非有限值。
        /// </summary>
        public double DistanceTo(BattlePoint other)
        {
            var x = X - other.X;
            var z = Z - other.Z;
            return Math.Sqrt(x * x + z * z);
        }

        /// <summary>
        /// 按 double 精确值比较 X/Z，不使用占位或候选去重容差。
        /// </summary>
        public bool Equals(BattlePoint other)
        {
            return X.Equals(other.X) && Z.Equals(other.Z);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is BattlePoint other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            unchecked
            {
                return (X.GetHashCode() * 397) ^ Z.GetHashCode();
            }
        }

        /// <summary>
        /// 按坐标精确相等判断，不采用距离容差。
        /// </summary>
        public static bool operator ==(BattlePoint a, BattlePoint b)
        {
            return a.Equals(b);
        }

        /// <summary>
        /// 按坐标精确不等判断，不采用距离容差。
        /// </summary>
        public static bool operator !=(BattlePoint a, BattlePoint b)
        {
            return !a.Equals(b);
        }

        /// <summary>
        /// 以固定文化和可往返 double 格式输出 X/Z，供日志追溯，单位仍为米。
        /// </summary>
        public override string ToString()
        {
            return "(" + X.ToString(
                "R",
                System.Globalization.CultureInfo.InvariantCulture
            ) + ", " + Z.ToString(
                "R",
                System.Globalization.CultureInfo.InvariantCulture
            ) + ")";
        }
    }
}
