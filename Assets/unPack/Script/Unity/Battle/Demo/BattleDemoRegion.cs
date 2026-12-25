using System;
using ATFramework.Presentation;
using ATFramework.Unity.Battle.Space;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>Demo 地图的平面规则与连接关系；美术 writer 和运行时共用这一份布局。</summary>
    [CreateAssetMenu(menuName = "ATFramework/Battle/Demo Region")]
    public sealed class BattleDemoRegion : ScriptableObject
    {
        [Header("区域基本信息")]
        [InspectorLabel("区域标识 ID")]
        public string RegionId;
        [InspectorLabel("区域显示名称")]
        public string DisplayName;
        [InspectorLabel("对应场景路径")]
        public string ScenePath;

        [Header("战斗与导航空间")]
        [InspectorLabel("战斗边界区域")]
        public Rect BattleArea = new Rect(-7, -6, 17, 12);
        [InspectorLabel("可走地面区域列表")]
        public Rect[] GroundAreas = { new Rect(-12, -8, 24, 16) };
        [InspectorLabel("规则墙体碰撞列表")]
        public Bounds[] Walls = Array.Empty<Bounds>();

        [Header("出生点与巡逻配置")]
        [InspectorLabel("领队出生坐标（XZ）")]
        public Vector2 LeaderSpawn = new Vector2(-9, 0);
        [InspectorLabel("跟随队友出生坐标（XZ）")]
        public Vector2 FollowerSpawn = new Vector2(-10.2f, 0);
        [InspectorLabel("敌人 1 出生坐标（XZ）")]
        public Vector2 EnemyOneSpawn = new Vector2(5, -1);
        [InspectorLabel("敌人 2 出生坐标（XZ）")]
        public Vector2 EnemyTwoSpawn = new Vector2(7, 2);
        [InspectorLabel("敌人巡逻终点（XZ）")]
        public Vector2 PatrolEnd = new Vector2(5, 2);

        [Header("交互调查点")]
        [InspectorLabel("调查点坐标（XZ）")]
        public Vector2 InvestigationPoint = new Vector2(-6, -3);
        [InspectorLabel("调查弹窗标题")]
        public string InvestigationTitle;
        [InspectorLabel("调查弹窗正文")]
        [TextArea] public string InvestigationText;

        [Header("跨图连通出口")]
        [InspectorLabel("区域出口列表")]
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
        [InspectorLabel("目标区域配置")]
        public BattleDemoRegion Destination;
        [InspectorLabel("出口触发坐标（XZ）")]
        public Vector2 Position;
        [InspectorLabel("出口触发半径（米）")]
        [Min(0.5f)] public float RadiusMeters = 1.6f;
        [InspectorLabel("到达后领队坐标（XZ）")]
        public Vector2 ArrivalLeader;
        [InspectorLabel("到达后队友坐标（XZ）")]
        public Vector2 ArrivalFollower;
    }
}
