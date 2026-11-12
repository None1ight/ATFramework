using System;
using ATFramework.Unity.Battle.Space;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>Demo 地图的平面规则与连接关系；美术 writer 和运行时共用这一份布局。</summary>
    [CreateAssetMenu(menuName = "ATFramework/Battle/Demo Region")]
    public sealed class BattleDemoRegion : ScriptableObject
    {
        public string RegionId;
        public string DisplayName;
        public string ScenePath;
        public Rect BattleArea = new Rect(-7, -6, 17, 12);
        public Rect[] GroundAreas = { new Rect(-12, -8, 24, 16) };
        public Bounds[] Walls = Array.Empty<Bounds>();
        public Vector2 LeaderSpawn = new Vector2(-9, 0);
        public Vector2 FollowerSpawn = new Vector2(-10.2f, 0);
        public Vector2 EnemyOneSpawn = new Vector2(5, -1);
        public Vector2 EnemyTwoSpawn = new Vector2(7, 2);
        public Vector2 PatrolEnd = new Vector2(5, 2);
        public Vector2 InvestigationPoint = new Vector2(-6, -3);
        public string InvestigationTitle;
        [TextArea] public string InvestigationText;
        public BattleDemoRegionExit[] Exits = Array.Empty<BattleDemoRegionExit>();

        public UnityBattleSpaceConfiguration CreateSpace()
        {
            return new UnityBattleSpaceConfiguration(BattleArea, GroundAreas, Walls);
        }

        /// <summary>仅覆盖地图调参；角色、技能、UI 和资源引用继续来自共用战斗配置。</summary>
        public void ApplyTo(BattleDemoConfiguration target)
        {
            target.LeaderSpawn = LeaderSpawn;
            target.FollowerSpawn = FollowerSpawn;
            target.EnemyOneSpawn = EnemyOneSpawn;
            target.EnemyTwoSpawn = EnemyTwoSpawn;
            target.EnemyPatrolStart = EnemyOneSpawn;
            target.EnemyPatrolEnd = PatrolEnd;
            target.InvestigationPoint = InvestigationPoint;
        }

        public void ValidateOrThrow()
        {
            if (string.IsNullOrWhiteSpace(RegionId) || string.IsNullOrWhiteSpace(DisplayName)
                || string.IsNullOrWhiteSpace(ScenePath) || Exits == null)
            {
                throw new InvalidOperationException(name + " 缺少区域标识、名称、场景或出口数组。");
            }

            var geometry = CreateSpace();
            foreach (var exit in Exits)
            {
                if (exit == null || !exit.Destination || !IsFinite(exit.RadiusMeters)
                    || exit.RadiusMeters < 0.5f || !new BattleDemoGeometry(geometry).IsStandingPointClear(exit.Position)
                    || !new BattleDemoGeometry(exit.Destination.CreateSpace()).IsStandingPointClear(exit.ArrivalLeader)
                    || !new BattleDemoGeometry(exit.Destination.CreateSpace()).IsStandingPointClear(exit.ArrivalFollower)
                    || Vector2.Distance(exit.ArrivalLeader, exit.ArrivalFollower) < BattleDemoGeometry.ActorRadius * 2)
                {
                    throw new InvalidOperationException(name + " 的出口或到达坐标非法。");
                }
            }
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }

    [Serializable]
    public sealed class BattleDemoRegionExit
    {
        public BattleDemoRegion Destination;
        public Vector2 Position;
        [Min(0.5f)] public float RadiusMeters = 1.6f;
        public Vector2 ArrivalLeader;
        public Vector2 ArrivalFollower;
    }
}
