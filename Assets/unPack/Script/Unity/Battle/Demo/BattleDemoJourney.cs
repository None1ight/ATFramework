using System.Collections.Generic;
using ATFramework.Application;
using ATFramework.Battle;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>一次 Play 内的地图交接；静态槽仅在已接纳的异步切图期间持有旅程。</summary>
    internal sealed class BattleDemoJourney
    {
        internal sealed class Progress
        {
            public bool EnemiesCleared;
            public bool InvestigationRead;
        }

        private static BattleDemoJourney pending;
        private string destinationId;
        private readonly Dictionary<string, Progress> regions = new Dictionary<string, Progress>();
        public RunState Run { get; }
        public PartyState Party { get; }
        public Vector2 ArrivalLeader { get; private set; }
        public Vector2 ArrivalFollower { get; private set; }

        public BattleDemoJourney(RunState run, PartyState party)
        {
            Run = run;
            Party = party;
        }

        public Progress GetProgress(string regionId)
        {
            return regions.TryGetValue(regionId, out var progress) ? progress : null;
        }

        public void Save(string regionId, bool enemiesCleared, bool investigationRead)
        {
            regions[regionId] = new Progress
            {
                EnemiesCleared = enemiesCleared,
                InvestigationRead = investigationRead
            };
        }

        public void Stage(BattleDemoRegionExit exit)
        {
            destinationId = exit.Destination.RegionId;
            ArrivalLeader = exit.ArrivalLeader;
            ArrivalFollower = exit.ArrivalFollower;
            pending = this;
        }

        public static BattleDemoJourney Consume(BattleDemoRegion region)
        {
            var transfer = pending;
            pending = null;
            return region && transfer?.destinationId == region.RegionId ? transfer : null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ClearPending()
        {
            pending = null;
        }
    }
}
