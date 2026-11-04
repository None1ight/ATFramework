using System.Collections.Generic;
using System.Linq;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Space;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>只规划 Demo 固定阵容的入场位置；不移动视图，也不创建战斗或修改队伍资源。</summary>
    public sealed class BattleDemoDeployment
    {
        private readonly BattleDemoConfiguration configuration;
        private readonly UnityBattleSpaceConfiguration spatialConfiguration;
        private readonly IBattleSpace space;

        public BattleDemoDeployment(BattleDemoConfiguration configuration,
            UnityBattleSpaceConfiguration spatialConfiguration, IBattleSpace space)
        {
            this.configuration = configuration;
            this.spatialConfiguration = spatialConfiguration;
            this.space = space;
        }

        /// <summary>
        /// 领队和接触敌人保持原位，其余按 ActorId 依次占位。仅成功时消费整份计划；失败不修改输入位置。
        /// 调用方提供已经准备校验的配置及完整阵容，1/2 为玩家、3/4 为敌人的约定只属于本 Demo。
        /// </summary>
        public bool TryPlan(IReadOnlyDictionary<int, Vector2> currentPositions, int leaderId, int contactId,
            out Dictionary<int, BattlePoint> positions)
        {
            positions = new Dictionary<int, BattlePoint>();
            var leader = currentPositions[leaderId];
            var contact = currentPositions[contactId];
            var origin = Point(leader);
            if (!space.IsPointWalkable(origin, BattleDemoGeometry.NavigationRadius) ||
                !space.IsPointWalkable(Point(contact), BattleDemoGeometry.NavigationRadius) ||
                Vector2.Distance(leader, contact) < BattleDemoGeometry.MinimumSeparation ||
                space.FindPath(origin, Point(contact), BattleDemoGeometry.NavigationRadius).Status != BattlePathStatus.Complete) return false;
            positions.Add(leaderId, origin);
            positions.Add(contactId, Point(contact));
            foreach (var actorId in currentPositions.Keys.OrderBy(id => id))
            {
                if (positions.ContainsKey(actorId)) continue;
                var candidates = Candidates(actorId, currentPositions[actorId], leader);
                if (!TryChoosePosition(actorId, origin, candidates, positions.Values, out var selected)) return false;
                positions.Add(actorId, selected);
            }
            return true;
        }

        private List<BattlePoint> Candidates(int actorId, Vector2 current, Vector2 leader)
        {
            var candidates = new List<BattlePoint> { Point(current) };
            // 先按 Unity float 坐标相加，再转换为核心 double 坐标，保持场景现有候选精度。
            candidates.AddRange(configuration.DeploymentOffsets.Select(offset => Point(leader + offset)));
            if (actorId > 2)
            {
                var area = spatialConfiguration.BattleArea;
                var spacing = configuration.DeploymentGridSpacing;
                for (var x = area.xMin + spacing / 2; x < area.xMax; x += spacing)
                    for (var z = area.yMin + spacing / 2; z < area.yMax; z += spacing)
                        candidates.Add(new BattlePoint(x, z));
            }
            return candidates;
        }

        private bool TryChoosePosition(int actorId, BattlePoint origin, IReadOnlyList<BattlePoint> candidates,
            IEnumerable<BattlePoint> occupied, out BattlePoint selected)
        {
            selected = default;
            var found = false;
            var shortestPathLength = double.PositiveInfinity;
            for (var index = 0; index < candidates.Count; index++)
            {
                var candidate = candidates[index];
                if (!space.IsPointWalkable(candidate, BattleDemoGeometry.NavigationRadius) ||
                    occupied.Any(other => other.DistanceTo(candidate) < BattleDemoGeometry.MinimumSeparation)) continue;
                var path = space.FindPath(origin, candidate, BattleDemoGeometry.NavigationRadius);
                if (path.Status != BattlePathStatus.Complete) continue;
                var length = PathLength(path.Points);
                if (actorId <= 2 && length > configuration.DeploymentPlayerPathLimit) continue;
                // 第一项始终是原位。合法原位直接保留，不再用负路径长度表达优先级。
                if (index == 0) { selected = candidate; return true; }
                // 同长时保留较早候选；仍检查后续候选以维持空间查询顺序。
                if (!found || length < shortestPathLength)
                { selected = candidate; shortestPathLength = length; found = true; }
            }
            return found;
        }

        private static double PathLength(IReadOnlyList<BattlePoint> points)
        {
            double length = 0;
            for (var index = 1; index < points.Count; index++) length += points[index - 1].DistanceTo(points[index]);
            return length;
        }

        private static BattlePoint Point(Vector2 value) => new BattlePoint(value.x, value.y);
    }
}
