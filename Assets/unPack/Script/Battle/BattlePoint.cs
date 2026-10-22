using System;

namespace ATFramework.Battle
{
    /// <summary>Logical ground position in metres. X/Z never depend on Unity transforms.</summary>
    public readonly struct BattlePoint : IEquatable<BattlePoint>
    {
        public double X { get; }
        public double Z { get; }
        public bool IsFinite => !double.IsNaN(X) && !double.IsInfinity(X) && !double.IsNaN(Z) && !double.IsInfinity(Z);
        public BattlePoint(double x, double z) { X = x; Z = z; }
        public double DistanceTo(BattlePoint other)
        {
            var x = X - other.X;
            var z = Z - other.Z;
            return Math.Sqrt(x * x + z * z);
        }
        public bool Equals(BattlePoint other) => X.Equals(other.X) && Z.Equals(other.Z);
        public override bool Equals(object obj) => obj is BattlePoint other && Equals(other);
        public override int GetHashCode() { unchecked { return (X.GetHashCode() * 397) ^ Z.GetHashCode(); } }
        public static bool operator ==(BattlePoint a, BattlePoint b) => a.Equals(b);
        public static bool operator !=(BattlePoint a, BattlePoint b) => !a.Equals(b);
        public override string ToString() => "(" + X.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ", " + Z.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ")";
    }
}
