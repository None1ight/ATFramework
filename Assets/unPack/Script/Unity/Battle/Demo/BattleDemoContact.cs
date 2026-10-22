using System;
using System.Collections.Generic;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>相对轨迹的连续交点；双方按同一个 Tick 比例停下。</summary>
    public static class BattleDemoContact
    {
        private const float FractionTolerance = 0.000001f;
        private const int MaximumVisibilityBoundaryRefinementSteps = 24;

        /// <summary>只在 Tick 与有效窗口的交集中求最早扇形命中，visibilityBoundaries 是视线可能变化的有限候选。</summary>
        public static bool TryFirstSectorHit(Vector2 leader, Vector2 leaderDelta, Vector2 enemy, Vector2 enemyDelta,
            Vector2 facing, float range, float halfAngleDegrees, float elapsed, float deltaTime,
            float windowStart, float windowEnd, Func<float, bool> visible, IEnumerable<float> visibilityBoundaries, out float fraction)
        {
            fraction = 0;
            if (deltaTime <= 0 || elapsed > windowEnd || elapsed + deltaTime < windowStart) return false;
            var start = Mathf.Clamp01((windowStart - elapsed) / deltaTime);
            var end = Mathf.Clamp01((windowEnd - elapsed) / deltaTime);
            var offset = enemy - leader;
            var relative = enemyDelta - leaderDelta;
            var boundaries = new List<float> { start, end };
            var a = Vector2.Dot(relative, relative);
            var b = 2 * Vector2.Dot(offset, relative);
            var c = Vector2.Dot(offset, offset) - range * range;
            if (a > 0)
            {
                var discriminant = (double)b * b - 4d * a * c;
                if (discriminant >= 0)
                {
                    var root = (float)Math.Sqrt(discriminant);
                    AddBoundary(boundaries, (-b - root) / (2 * a), start, end);
                    AddBoundary(boundaries, (-b + root) / (2 * a), start, end);
                }
            }
            var direction = facing.normalized;
            var angle = halfAngleDegrees * Mathf.Deg2Rad;
            var perpendicular = new Vector2(-direction.y, direction.x);
            foreach (var edge in new[] { direction * Mathf.Cos(angle) + perpendicular * Mathf.Sin(angle),
                direction * Mathf.Cos(angle) - perpendicular * Mathf.Sin(angle) })
            {
                var denominator = Cross(relative, edge);
                if (Mathf.Abs(denominator) > 0.0000001f)
                    AddBoundary(boundaries, -Cross(offset, edge) / denominator, start, end);
            }
            if (visibilityBoundaries != null)
                foreach (var boundary in visibilityBoundaries) AddBoundary(boundaries, boundary, start, end);
            boundaries.Sort();
            var cosine = Mathf.Cos(angle);
            for (var index = 0; index < boundaries.Count; index++)
            {
                var at = boundaries[index];
                if (Inside(offset + relative * at, direction, range, cosine) && (visible == null || visible(at)))
                { fraction = at; return true; }
                if (index + 1 >= boundaries.Count || boundaries[index + 1] - at <= FractionTolerance) continue;
                var next = boundaries[index + 1];
                var middle = (at + next) / 2;
                if (!Inside(offset + relative * middle, direction, range, cosine) || visible != null && !visible(middle)) continue;
                // 开区间的边界本身可能被物理射线判为墙面；取进入区间后的浮点邻域。
                var entered = Mathf.Min(middle, at + FractionTolerance);
                if (Inside(offset + relative * entered, direction, range, cosine) && (visible == null || visible(entered)))
                { fraction = entered; return true; }
                // 物理射线在墙边有自身容差；只在已经证明可见的单一区间内做有界边界收敛。
                var blocked = at; var clear = middle;
                for (var refinement = 0; refinement < MaximumVisibilityBoundaryRefinementSteps && clear - blocked > FractionTolerance; refinement++)
                {
                    var probe = (blocked + clear) / 2;
                    if (Inside(offset + relative * probe, direction, range, cosine) && (visible == null || visible(probe))) clear = probe;
                    else blocked = probe;
                }
                fraction = clear; return true;
            }
            return false;
        }

        /// <summary>窗口前的接触立即打断；窗口内按最早事件，真正同刻时保留先制优先。</summary>
        public static bool HitPrecedesContact(float hitFraction, float contactFraction, float elapsed, float deltaTime, float windowStart) =>
            float.IsPositiveInfinity(contactFraction) || elapsed + deltaTime * contactFraction >= windowStart && hitFraction <= contactFraction + FractionTolerance;

        private static bool Inside(Vector2 offset, Vector2 facing, float range, float cosine)
        {
            var distance = offset.magnitude;
            return distance <= range + FractionTolerance && (distance <= FractionTolerance || Vector2.Dot(offset, facing) >= distance * cosine - FractionTolerance);
        }
        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        private static void AddBoundary(List<float> values, float value, float start, float end)
        { if (!float.IsNaN(value) && value >= start && value <= end) values.Add(value); }

        public static bool TryFirstContact(Vector2 leader, Vector2 leaderDelta, Vector2 enemy,
            Vector2 enemyDelta, float distance, out float fraction)
        {
            fraction = 0;
            var offset = leader - enemy;
            var relative = leaderDelta - enemyDelta;
            var c = Vector2.Dot(offset, offset) - distance * distance;
            var b = 2 * Vector2.Dot(offset, relative);
            if (c <= 0.000001f)
            {
                // 失败恢复后允许背离接触点，避免角色被接触门禁锁死。
                return b <= 0.000001f;
            }
            var a = Vector2.Dot(relative, relative);
            if (a < 0.0000001f || b >= 0) return false;
            var discriminant = b * b - 4 * a * c;
            if (discriminant < 0) return false;
            var first = (-b - Mathf.Sqrt(discriminant)) / (2 * a);
            if (first < 0 || first > 1) return false;
            fraction = first;
            return true;
        }
    }
}
