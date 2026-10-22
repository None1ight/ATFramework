using System.Diagnostics;
using UnityEngine;

namespace ATFramework.Unity.Battle.Space
{
    /// <summary>Public port calls and native queries are counted separately; nested validation is not a second port call.</summary>
    public readonly struct BattleSpaceQueryStatistics
    {
        public long PathQueries { get; }
        public long PointQueries { get; }
        public long PathValidationQueries { get; }
        public long LineOfSightQueries { get; }
        public long NativeQueries { get; }
        public long TotalQueries => PathQueries + PointQueries + PathValidationQueries + LineOfSightQueries;
        public double ElapsedMilliseconds { get; }
        internal BattleSpaceQueryStatistics(long paths, long points, long validations, long lines, long nativeQueries, long elapsedTicks)
        {
            PathQueries = paths;
            PointQueries = points;
            PathValidationQueries = validations;
            LineOfSightQueries = lines;
            NativeQueries = nativeQueries;
            ElapsedMilliseconds = elapsedTicks * 1000.0 / Stopwatch.Frequency;
        }
    }

    /// <summary>Last physical LOS ray, including the actual rule wall hit, for debug drawing and logs.</summary>
    public readonly struct BattleLineOfSightQuery
    {
        public Vector3 Start { get; }
        public Vector3 Destination { get; }
        public bool Blocked { get; }
        public string HitWall { get; }
        public Vector3 HitPoint { get; }
        public int RuleWallLayer { get; }
        internal BattleLineOfSightQuery(Vector3 start, Vector3 destination, bool blocked,
            string hitWall, Vector3 hitPoint, int ruleWallLayer)
        {
            Start = start;
            Destination = destination;
            Blocked = blocked;
            HitWall = hitWall ?? "";
            HitPoint = hitPoint;
            RuleWallLayer = ruleWallLayer;
        }
    }
}
