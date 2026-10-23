using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ATFramework.Presentation;
using UnityEditor;
using UnityEngine;

namespace ATFramework.Editor.Environment
{
    /// <summary>两个 Demo 共用的森林布景；原模型与色表保持原样，派生材质在独立目录。</summary>
    public static class ForestClearingArtAssets
    {
        public const string Root = ForestEnvironmentAssets.Root + "/ForestClearing";
        public const string SceneryPath = Root + "/ForestClearingScenery.prefab";
        public const string RockPath = Root + "/ForestBarrierRock.prefab";
        public const string SignPath = Root + "/ForestTrailSign.prefab";
        public const string SettingsPath = Root + "/ForestClearingSettings.asset";
        private const float ModelSmoothness = 0.05f;
        private const float CampTentHeightMeters = 2.1f;
        private const float BorderRockHeightMeters = 1.2f;
        private const int TrailSamplesPerSegment = 8;
        private static readonly Vector2[] ShrubPositionsXZ = {
            new Vector2(-13, -5), new Vector2(-13, 3), new Vector2(-10, 7), new Vector2(-4, 7.2f),
            new Vector2(3, 7.3f), new Vector2(9, 7.6f), new Vector2(13, 3), new Vector2(13, -5),
            new Vector2(-6, -6.6f), new Vector2(6, -6.7f) };

        public static GameObject Build()
        {
            Directory.CreateDirectory(Root + "/Materials");
            AssetDatabase.Refresh();
            var settings = AssetDatabase.LoadAssetAtPath<ForestClearingSettings>(SettingsPath);
            if (!settings) { settings = ScriptableObject.CreateInstance<ForestClearingSettings>(); AssetDatabase.CreateAsset(settings, SettingsPath); }
            settings.ValidateOrThrow();
            var colors = new Dictionary<string, Color> {
                { "grass", settings.GrassColor }, { "leafsGreen", settings.LeafColor }, { "leafsDark", settings.DarkLeafColor },
                { "woodBark", settings.BarkColor }, { "woodBarkDark", settings.BarkColor * 0.85f },
                { "wood", settings.WoodColor }, { "woodDark", settings.BarkColor }, { "woodInner", settings.WoodColor * 1.2f },
                { "dirt", settings.PathColor }, { "dirtDark", settings.BarkColor }, { "stone", settings.RockColor },
                { "colorRed", settings.TentColor }, { "colorRedDark", settings.TentColor * 0.8f }, { "_defaultMat", Color.white } };
            var materials = colors.ToDictionary(pair => pair.Key, pair => WriteMaterial(pair.Key, pair.Value));
            var root = new GameObject("ForestClearingScenery");
            try
            {
                var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
                ground.name = "DecorativeForestFloor";
                ground.transform.SetParent(root.transform, false);
                ground.transform.position = Vector3.up * settings.GroundSurfaceHeightMeters;
                // Unity 内置 Plane 的边长为 10 米。
                const float BuiltInPlaneSideMeters = 10;
                ground.transform.localScale = new Vector3(settings.DecorativeGroundSizeMeters.x / BuiltInPlaneSideMeters, 1,
                    settings.DecorativeGroundSizeMeters.y / BuiltInPlaneSideMeters);
                ground.GetComponent<Renderer>().sharedMaterial = materials["grass"];
                UnityEngine.Object.DestroyImmediate(ground.GetComponent<Collider>());
                CreatePath(root.transform, settings, materials["dirt"]);
                CreateRearSlope(root.transform, settings, materials["grass"]);
                var forest = new GameObject("LayeredBackgroundForest").transform;
                forest.SetParent(root.transform, false);
                for (var row = 0; row < settings.BackgroundTreeRows; row++)
                    for (var column = 0; column < settings.TreesPerRow; column++)
                    {
                        var x = (column - (settings.TreesPerRow - 1) * 0.5f) * settings.TreeColumnSpacingMeters + row * 0.9f;
                        var z = settings.FirstTreeRowDepthMeters + row * settings.TreeRowSpacingMeters + (column % 3) * 0.55f;
                        Place(column % 3 == 0 ? "tree_oak" : "tree_pineRoundA", forest,
                            new Vector3(x, row * settings.RearRowElevationMeters, z),
                            settings.TreeBaseHeightMeters + (column % 3) * settings.TreeHeightVariationMeters, column * 47, materials);
                    }
                var banks = new GameObject("RaisedRearRockBanks").transform;
                banks.SetParent(root.transform, false);
                const int RearBankRockCount = 5;
                const float RearBankSpacingMeters = 9;
                for (var index = 0; index < RearBankRockCount; index++)
                    Place(index % 2 == 0 ? "rock_largeA" : "rock_largeB", banks,
                        new Vector3((index - RearBankRockCount / 2) * RearBankSpacingMeters, 0, settings.FirstTreeRowDepthMeters + 3),
                        BorderRockHeightMeters + (index % 3) * 0.15f, index * 37, materials);
                foreach (var side in new[] { -1, 1 })
                    foreach (var depth in new[] { -7f, 2f, 10f })
                        Place("tree_oak", forest, new Vector3(side * 15, 0, depth), settings.TreeBaseHeightMeters, side * 32, materials);
                var camp = new GameObject("TrailsideCamp").transform;
                camp.SetParent(root.transform, false);
                Place("tent_smallOpen", camp, new Vector3(-7, 0, settings.CampDepthMeters), CampTentHeightMeters, 160, materials);
                Place("log", camp, new Vector3(-5, 0, settings.CampDepthMeters), 0.55f, 65, materials);
                Place("stump_round", camp, new Vector3(-8.5f, 0, settings.CampDepthMeters - 1), 0.45f, 0, materials);
                var undergrowth = new GameObject("ClearingEdgeUndergrowth").transform;
                undergrowth.SetParent(root.transform, false);
                foreach (var point in ShrubPositionsXZ)
                {
                    Place("plant_bush", undergrowth, new Vector3(point.x, 0, point.y), 0.5f, point.x * 17, materials);
                    Place("grass", undergrowth, new Vector3(point.x + 0.8f, 0, point.y + 0.2f), 0.35f, 0, materials);
                }
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, SceneryPath);
                WritePropPrefab("rock_largeA", RockPath, materials);
                WritePropPrefab("sign", SignPath, materials);
                return prefab;
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static Material WriteMaterial(string sourceColorName, Color color)
        {
            var path = Root + "/Materials/Forest_" + sourceColorName + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material) { material = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(material, path); }
            material.color = color;
            material.SetFloat("_Smoothness", ModelSmoothness);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static GameObject Place(string model, Transform parent, Vector3 position, float heightMeters, float yawDegrees, IReadOnlyDictionary<string, Material> materials)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(ForestEnvironmentAssets.Root + "/Prefabs/" + model + ".prefab");
            if (!source) throw new InvalidOperationException("森林布景缺少模型 " + model);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(source, parent);
            instance.name = model;
            foreach (var collider in instance.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(collider);
            var renderers = instance.GetComponentsInChildren<Renderer>();
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers)
            {
                bounds.Encapsulate(renderer.bounds);
                renderer.sharedMaterials = renderer.sharedMaterials.Select(material =>
                    materials[model.StartsWith("rock_", StringComparison.Ordinal) ? "stone" : material.name]).ToArray();
            }
            instance.transform.localScale = Vector3.one * (heightMeters / bounds.size.y);
            instance.transform.position = position;
            instance.transform.rotation = Quaternion.Euler(0, yawDegrees, 0);
            return instance;
        }

        private static void WritePropPrefab(string model, string path, IReadOnlyDictionary<string, Material> materials)
        {
            var instance = Place(model, null, Vector3.zero, 1, 0, materials);
            if (model == "sign") instance.transform.rotation = Quaternion.Euler(0, 180, 0);
            try { PrefabUtility.SaveAsPrefabAsset(instance, path); }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        private static void CreatePath(Transform parent, ForestClearingSettings settings, Material material)
        {
            var points = SampleTrail(settings.PathCentersXZ);
            var vertices = new Vector3[points.Length * 2];
            var indices = new int[(points.Length - 1) * 6];
            for (var index = 0; index < points.Length; index++)
            {
                var tangent = (points[Mathf.Min(index + 1, points.Length - 1)] - points[Mathf.Max(0, index - 1)]).normalized;
                const float WidthVariationFraction = 0.06f;
                var width = settings.PathWidthMeters * (1 + Mathf.Sin(index * 0.7f) * WidthVariationFraction);
                var side = new Vector2(-tangent.y, tangent.x) * (width * 0.5f);
                var a = points[index] + side;
                var b = points[index] - side;
                vertices[index * 2] = new Vector3(a.x, settings.PathSurfaceHeightMeters, a.y);
                vertices[index * 2 + 1] = new Vector3(b.x, settings.PathSurfaceHeightMeters, b.y);
                if (index == points.Length - 1) continue;
                var start = index * 2;
                var offset = index * 6;
                indices[offset] = start; indices[offset + 1] = start + 2; indices[offset + 2] = start + 1;
                indices[offset + 3] = start + 1; indices[offset + 4] = start + 2; indices[offset + 5] = start + 3;
            }
            var path = Root + "/ForestTrailMesh.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (!mesh) { mesh = new Mesh { name = "ForestTrailMesh" }; AssetDatabase.CreateAsset(mesh, path); }
            mesh.Clear(); mesh.vertices = vertices; mesh.triangles = indices; mesh.RecalculateNormals(); mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            var trail = new GameObject("WindingForestTrail", typeof(MeshFilter), typeof(MeshRenderer));
            trail.transform.SetParent(parent, false);
            trail.GetComponent<MeshFilter>().sharedMesh = mesh;
            trail.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private static Vector2[] SampleTrail(Vector2[] centers)
        {
            var samples = new List<Vector2>();
            for (var segment = 0; segment < centers.Length - 1; segment++)
            {
                var previous = centers[Mathf.Max(0, segment - 1)];
                var start = centers[segment];
                var end = centers[segment + 1];
                var next = centers[Mathf.Min(centers.Length - 1, segment + 2)];
                for (var step = 0; step < TrailSamplesPerSegment; step++)
                {
                    var t = step / (float)TrailSamplesPerSegment;
                    // Catmull-Rom 只平滑装饰道路，不用于角色导航。
                    samples.Add(0.5f * ((2 * start) + (end - previous) * t +
                        (2 * previous - 5 * start + 4 * end - next) * t * t +
                        (-previous + 3 * start - 3 * end + next) * t * t * t));
                }
            }
            samples.Add(centers[centers.Length - 1]);
            return samples.ToArray();
        }

        private static void CreateRearSlope(Transform parent, ForestClearingSettings settings, Material material)
        {
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            var halfWidth = settings.DecorativeGroundSizeMeters.x * 0.5f;
            for (var row = 0; row <= settings.BackgroundTreeRows; row++)
            {
                var depth = settings.FirstTreeRowDepthMeters + row * settings.TreeRowSpacingMeters;
                var height = settings.GroundSurfaceHeightMeters + row * settings.RearRowElevationMeters;
                vertices.Add(new Vector3(-halfWidth, height, depth));
                vertices.Add(new Vector3(halfWidth, height, depth));
                if (row == settings.BackgroundTreeRows) continue;
                var start = row * 2;
                indices.AddRange(new[] { start, start + 2, start + 1, start + 1, start + 2, start + 3 });
            }
            var path = Root + "/ForestRearSlopeMesh.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (!mesh) { mesh = new Mesh { name = "ForestRearSlopeMesh" }; AssetDatabase.CreateAsset(mesh, path); }
            mesh.Clear(); mesh.SetVertices(vertices); mesh.SetTriangles(indices, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            var slope = new GameObject("DecorativeRearSlope", typeof(MeshFilter), typeof(MeshRenderer));
            slope.transform.SetParent(parent, false);
            slope.GetComponent<MeshFilter>().sharedMesh = mesh;
            slope.GetComponent<MeshRenderer>().sharedMaterial = material;
        }
    }
}
