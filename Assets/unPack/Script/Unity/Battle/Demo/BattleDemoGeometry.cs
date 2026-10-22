using System.Collections.Generic;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Space;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>样例固定阵容和受支持的站立几何；边界、规则层来自空间配置。</summary>
    public sealed class BattleDemoGeometry
    {
        public const int ActorCount = 4;
        public const float MaximumTickSeconds = 0.05f;
        // Demo 交互的实现上限，防止有限但不可完成的入场/攻击等待；不是核心战斗规则。
        public const float MaximumInteractionDurationSeconds = 60;
        public const float BodyHeight = 1.4f;
        public const float GroundStickSpeed = 2;
        public const float CollisionInsetMetres = 0.005f;
        public const float TrailSampleDistance = 0.06f;
        public const int MaximumTrailSamples = 400;
        public const float MovementEpsilonSquared = 0.000001f;
        // 空间接口按 double 精确识别受支持烘焙半径，不能从 Unity float 半径扩宽回 double。
        public static double NavigationRadius => UnityBattleSpaceConfiguration.SupportedActorRadius;
        public static float ActorRadius => (float)NavigationRadius;
        public static float MinimumSeparation => ActorRadius * 2 - (float)BattleRuleConstants.OccupancyToleranceMetres;
        private readonly UnityBattleSpaceConfiguration configuration;
        public BattleDemoGeometry(UnityBattleSpaceConfiguration value) { configuration = value; }

        public bool ContainsGround(Vector2 point)
        {
            foreach (var area in configuration.GroundAreas)
                if (ContainsInset(area, point)) return true;
            return false;
        }

        public bool IsStandingPointClear(Vector2 point)
        {
            if (!ContainsGround(point)) return false;
            foreach (var wall in configuration.Walls)
            {
                var nearest = new Vector2(Mathf.Clamp(point.x, wall.min.x, wall.max.x), Mathf.Clamp(point.y, wall.min.z, wall.max.z));
                if ((nearest - point).sqrMagnitude < ActorRadius * ActorRadius) return false;
            }
            return true;
        }

        private static bool ContainsInset(Rect area, Vector2 point) => point.x >= area.xMin + ActorRadius &&
            point.x <= area.xMax - ActorRadius && point.y >= area.yMin + ActorRadius && point.y <= area.yMax - ActorRadius;

        public Vector2 SafeDelta(Vector2 origin, Vector2 desired)
        {
            var end = origin + desired;
            if (!ContainsGround(end))
            {
                var nearestDistance = float.PositiveInfinity;
                var nearest = origin;
                foreach (var area in configuration.GroundAreas)
                {
                    var candidate = new Vector2(Mathf.Clamp(end.x, area.xMin + ActorRadius, area.xMax - ActorRadius),
                        Mathf.Clamp(end.y, area.yMin + ActorRadius, area.yMax - ActorRadius));
                    var distance = (candidate - end).sqrMagnitude;
                    if (distance < nearestDistance) { nearestDistance = distance; nearest = candidate; }
                }
                end = nearest;
            }
            var delta = end - origin;
            if (delta.sqrMagnitude < MovementEpsilonSquared) return Vector2.zero;
            var direction = new Vector3(delta.x, 0, delta.y);
            if (Physics.SphereCast(new Vector3(origin.x, configuration.GroundHeight + BodyHeight / 2, origin.y), ActorRadius,
                direction.normalized, out var hit, direction.magnitude + CollisionInsetMetres,
                1 << configuration.RuleWallLayer, QueryTriggerInteraction.Ignore))
                return delta.normalized * Mathf.Max(0, hit.distance - CollisionInsetMetres);
            return delta;
        }

        /// <summary>攻击时领队静止。可见性只会在目标跨过墙角射线或墙边时改变，枚举这些边界而非细分时间。</summary>
        public IEnumerable<float> VisibilityBoundaries(Vector2 leader, Vector2 enemy, Vector2 enemyDelta)
        {
            foreach (var wall in configuration.Walls)
            {
                var min = wall.min; var max = wall.max;
                foreach (var corner in new[] { new Vector2(min.x, min.z), new Vector2(min.x, max.z), new Vector2(max.x, min.z), new Vector2(max.x, max.z) })
                {
                    var ray = corner - leader;
                    var denominator = Cross(enemyDelta, ray);
                    if (Mathf.Abs(denominator) > 0.0000001f) yield return -Cross(enemy - leader, ray) / denominator;
                }
                if (Mathf.Abs(enemyDelta.x) > 0.0000001f)
                { yield return (min.x - enemy.x) / enemyDelta.x; yield return (max.x - enemy.x) / enemyDelta.x; }
                if (Mathf.Abs(enemyDelta.y) > 0.0000001f)
                { yield return (min.z - enemy.y) / enemyDelta.y; yield return (max.z - enemy.y) / enemyDelta.y; }
            }
        }
        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    }
}
