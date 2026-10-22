using System.Collections.Generic;
using ATFramework.Battle;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    public static class BattleDemoDrawing
    {
        public static LineRenderer CreateLine(string name, Transform parent, Material material, float width)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(parent, false);
            line.sharedMaterial = material;
            line.useWorldSpace = false;
            line.widthMultiplier = width;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        public static void SetCircle(LineRenderer line, Vector3 center, float radius, bool loop = true)
        {
            line.loop = loop; line.positionCount = 64;
            for (var i = 0; i < 64; i++)
            {
                var angle = i * Mathf.PI * 2 / 64;
                line.SetPosition(i, center + new Vector3(Mathf.Cos(angle) * radius, 0, Mathf.Sin(angle) * radius));
            }
        }

        public static void SetPath(LineRenderer line, IReadOnlyList<BattlePoint> path)
        {
            line.loop = false; line.positionCount = path.Count;
            for (var i = 0; i < path.Count; i++) line.SetPosition(i, new Vector3((float)path[i].X, 0.06f, (float)path[i].Z));
        }
    }
}
