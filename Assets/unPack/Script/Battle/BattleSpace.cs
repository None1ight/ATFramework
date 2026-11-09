using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ATFramework.Battle
{
    public enum BattlePathStatus
    {
        Complete,
        Partial,
        Invalid
    }

    public sealed class BattlePathResult
    {
        public BattlePathStatus Status
        {
            get;
        }
        public IReadOnlyList<BattlePoint> Points
        {
            get;
        }
        public string Diagnostic
        {
            get;
        }

        public BattlePathResult(BattlePathStatus status, IEnumerable<BattlePoint> points, string diagnostic = "")
        {
            Status = status;
            Points = new ReadOnlyCollection<BattlePoint>(new List<BattlePoint>(points ?? Array.Empty<BattlePoint>()));
            Diagnostic = diagnostic ?? "";
        }
    }

    /// <summary>Static ground, area and wall queries. Actor occupancy belongs exclusively to BattleRuntime.</summary>
    public interface IBattleSpace
    {
        long MapVersion
        {
            get;
        }

        BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius);
        bool IsPointWalkable(BattlePoint point, double actorRadius);
        /// <summary>Checks every complete segment against the inset battle area and static volume.</summary>
        bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double actorRadius);
        bool HasLineOfSight(BattlePoint start, BattlePoint destination);
    }

    /// <summary>Monotonic active planning milliseconds; callers pause their clock while the app is paused.</summary>
    public interface IBattlePlanningClock
    {
        double ElapsedMilliseconds
        {
            get;
        }
    }
}
