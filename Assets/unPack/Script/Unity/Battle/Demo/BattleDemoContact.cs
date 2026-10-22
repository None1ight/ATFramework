using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>First relative trajectory intersection; both actors stop at the same fraction of this update.</summary>
    public static class BattleDemoContact
    {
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
                // Moving away must remain possible after a failed encounter.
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
