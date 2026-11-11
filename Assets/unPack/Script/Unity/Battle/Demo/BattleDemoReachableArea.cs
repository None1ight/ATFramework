using System.Collections.Generic;
using ATFramework.Battle;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>每个决策缓存一次保守可达填色；每个小格的四角与中心均通过同一空间/预算校验。</summary>
    internal sealed class BattleDemoReachableArea
    {
        private const float CellMetres = 0.3f;
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly Material material;
        public void SetVisible(bool visible) => root.SetActive(visible);
        public BattleDemoReachableArea(Transform parent, Material template)
        {
            root = new GameObject("TurnReachableArea"); root.transform.SetParent(parent, false);
            mesh = new Mesh { name = "TurnReachableCells" };
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            material = new Material(template) { name = "TurnReachableTint", color = Color.white };
            // 标记模板是双面不透明线材质；范围单独用透明实例，不能覆盖草地与脚底圈。
            material.SetFloat("_Surface", 1); material.SetFloat("_ZWrite", 0);
            material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.SetOverrideTag("RenderType", "Transparent"); material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            var renderer = root.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; renderer.receiveShadows = false;
        }
        public void Rebuild(BattleDemoTurnDraft draft, ActorDefinition actor, IBattleSpace space, BattleViewSnapshot snapshot)
        {
            var vertices = new List<Vector3>(); var triangles = new List<int>(); var colors = new List<Color>();
            var movementBudget = snapshot.GetActor(actor.ActorId).Attributes.MovementBudget;
            var reach = (float)movementBudget;
            for (var x = -reach; x < reach; x += CellMetres)
            for (var z = -reach; z < reach; z += CellMetres)
            {
                var corners = new[] { new BattlePoint(draft.TurnOrigin.X + x, draft.TurnOrigin.Z + z),
                    new BattlePoint(draft.TurnOrigin.X + x, draft.TurnOrigin.Z + z + CellMetres),
                    new BattlePoint(draft.TurnOrigin.X + x + CellMetres, draft.TurnOrigin.Z + z + CellMetres),
                    new BattlePoint(draft.TurnOrigin.X + x + CellMetres, draft.TurnOrigin.Z + z) };
                var center = new BattlePoint(draft.TurnOrigin.X + x + CellMetres / 2, draft.TurnOrigin.Z + z + CellMetres / 2);
                if (!Reachable(center)) continue;
                var legal = true;
                foreach (var point in corners) if (!Reachable(point)) { legal = false; break; }
                if (!legal || !space.IsPathWalkable(new[] { corners[0], corners[1], corners[2], corners[3], corners[0] }, actor.Radius)) continue;
                var occupied = false;
                foreach (var other in snapshot.Actors)
                    if (other.ActorId != actor.ActorId && other.IsAlive && center.DistanceTo(other.Position) <
                        actor.Radius + other.Definition.Radius - BattleRuleConstants.OccupancyToleranceMetres) occupied = true;
                var tint = occupied ? new Color(1, 0.22f, 0.15f, 0.28f) : new Color(0.12f, 0.65f, 1, 0.18f);
                var first = vertices.Count;
                foreach (var point in corners) { vertices.Add(new Vector3((float)point.X, 0.045f, (float)point.Z)); colors.Add(tint); }
                triangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
            }
            mesh.Clear(); mesh.SetVertices(vertices); mesh.SetTriangles(triangles, 0); mesh.SetColors(colors); mesh.RecalculateBounds();
            bool Reachable(BattlePoint point)
            {
                if (draft.TurnOrigin.DistanceTo(point) > movementBudget || !space.IsPointWalkable(point, actor.Radius)) return false;
                var path = space.FindPath(draft.TurnOrigin, point, actor.Radius);
                if (path.Status != BattlePathStatus.Complete || !space.IsPathWalkable(path.Points, actor.Radius)) return false;
                double length = 0; for (var i = 1; i < path.Points.Count; i++) length += path.Points[i - 1].DistanceTo(path.Points[i]);
                return length <= movementBudget;
            }
        }
        public void Dispose() { Object.Destroy(root); Object.Destroy(mesh); Object.Destroy(material); }
    }
}
