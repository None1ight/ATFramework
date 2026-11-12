using System;
using System.IO;
using System.Linq;
using ATFramework.Editor.Environment;
using ATFramework.Presentation;
using ATFramework.Unity.Battle.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace ATFramework.Editor.Battle
{
    /// <summary>目标级区域 writer；不重写战斗配置、UI Prefab 或既有森林模型。</summary>
    public static class BattleDemoRegionAssets
    {
        public const string Root = "Assets/Load/Environments/Regions";
        public const string TownScenePath = "Assets/BasePack/Scene/ATTownDemo.unity";
        public const string RuinsScenePath = "Assets/BasePack/Scene/ATRuinsDemo.unity";
        private const string ForestVisualPath = "Assets/Load/Environments/KenneyNature/Rendering/ForestExplorationVisualSettings.asset";
        private const float GroundSurfaceHeightMeters = -0.04f;

        [MenuItem("ATFramework/Battle Demo/Build Connected Regions")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("请先退出 Play，再生成区域资产。");
            }

            for (var index = 0; index < SceneManager.sceneCount; index++)
            {
                if (SceneManager.GetSceneAt(index).isDirty)
                {
                    throw new InvalidOperationException("请先保存正在编辑的场景，writer 不覆盖未保存修改。");
                }
            }

            Directory.CreateDirectory(Root + "/Materials");
            Directory.CreateDirectory(Root + "/Meshes");
            AssetDatabase.Refresh();
            var forest = Region("Forest", "forest", "森林营地", BattleDemoAssets.ScenePath);
            var town = Region("Town", "town", "琥珀小镇", TownScenePath);
            var ruins = Region("Ruins", "ruins", "回声遗迹", RuinsScenePath);
            forest.Walls = new[] { new Bounds(new Vector3(0.5f, 1, 0), new Vector3(1, 2, 4)) };
            forest.LeaderSpawn = new Vector2(-10, 0);
            forest.FollowerSpawn = new Vector2(-11.2f, 0);
            forest.InvestigationPoint = new Vector2(-8, -4);
            forest.InvestigationTitle = "调查营地路牌";
            forest.InvestigationText = "旅人将下一站标为琥珀小镇。沿营地向东，穿过金色路标即可抵达。\n\n"
                + "队伍的 HP / EP 和本次旅程进度会随地图切换保留。";
            town.Walls = new[]
            {
                Box(-7, 5.6f, 4, 3.5f, 3.2f), Box(-1.5f, 5.6f, 4, 3.5f, 3.2f),
                Box(6, 5.6f, 4.4f, 4, 3.2f), Box(-3, -6, 4, 0.9f, 2),
                Box(6.5f, -6, 4.4f, 0.9f, 2), Box(0.5f, 0, 2.2f, 1.4f, 2.2f)
            };
            town.InvestigationTitle = "阅读小镇公告";
            town.InvestigationText = "镇民说，东边的庭院曾是观星者的神殿。喷泉与屋舍会挡住行进和视线，"
                + "请沿广场道路前进。\n\n向西返回森林，向东进入回声遗迹。";
            ruins.Walls = new[]
            {
                Box(-5, 4.5f, 1.4f, 3.8f, 1.4f), Box(0, 4.5f, 1.4f, 3.8f, 1.4f),
                Box(5, 4.5f, 1.4f, 3.8f, 1.4f), Box(-2, -4, 1.5f, 2.2f, 1.5f),
                Box(3, -4, 1.5f, 1.6f, 1.5f), Box(0.5f, 0, 1.4f, 1.8f, 3)
            };
            ruins.InvestigationTitle = "解读遗迹铭文";
            ruins.InvestigationText = "铭文记载着森林与小镇共同守护的星火。断柱与古墙划分了庭院，中央石座会遮挡视线。\n\n"
                + "此处是本次探索的终点；清理守卫后可以原路返回，已清除的敌人不会重复出现。";
            forest.Exits = new[] { Exit(town, new Vector2(10, -3), false) };
            town.Exits = new[] { Exit(forest, new Vector2(-10, 0), true), Exit(ruins, new Vector2(10, -3), false) };
            ruins.Exits = new[] { Exit(town, new Vector2(-10, 0), true) };
            foreach (var region in new[] { forest, town, ruins })
            {
                region.ValidateOrThrow();
                EditorUtility.SetDirty(region);
                AssetDatabase.SaveAssetIfDirty(region);
            }

            var townArt = BuildScenery(town, false);
            var ruinsArt = BuildScenery(ruins, true);
            WriteScene(town, townArt, Visuals("Town", false));
            WriteScene(ruins, ruinsArt, Visuals("Ruins", true));
            WriteScene(forest, null, null);
            var scenes = EditorBuildSettings.scenes.ToList();
            foreach (var path in new[] { BattleDemoAssets.ScenePath, TownScenePath, RuinsScenePath })
            {
                var registered = scenes.FirstOrDefault(scene => scene.path == path);
                if (registered != null)
                {
                    registered.enabled = true;
                }
                else
                {
                    scenes.Add(new EditorBuildSettingsScene(path, true));
                }
            }

            EditorBuildSettings.scenes = scenes.ToArray();
            Debug.Log("[ATFramework] Connected regions generated: forest / town / ruins.");
        }

        private static Bounds Box(float horizontal, float depth, float width, float height, float length)
        {
            return new Bounds(new Vector3(horizontal, height / 2, depth), new Vector3(width, height, length));
        }

        private static BattleDemoRegion Region(string assetName, string regionId, string displayName, string scenePath)
        {
            var path = Root + "/" + assetName + "Region.asset";
            var region = AssetDatabase.LoadAssetAtPath<BattleDemoRegion>(path);
            if (!region)
            {
                region = ScriptableObject.CreateInstance<BattleDemoRegion>();
                AssetDatabase.CreateAsset(region, path);
            }

            region.RegionId = regionId;
            region.DisplayName = displayName;
            region.ScenePath = scenePath;
            return region;
        }

        private static BattleDemoRegionExit Exit(BattleDemoRegion destination, Vector2 position, bool arriveFromEast)
        {
            return new BattleDemoRegionExit
            {
                Destination = destination,
                Position = position,
                ArrivalLeader = arriveFromEast ? new Vector2(9, -3) : new Vector2(-8.5f, 0),
                ArrivalFollower = arriveFromEast ? new Vector2(10.2f, -3) : new Vector2(-9.7f, 0)
            };
        }

        private static ExplorationVisualSettings Visuals(string assetName, bool ruins)
        {
            var path = Root + "/" + assetName + "ExplorationVisualSettings.asset";
            var settings = AssetDatabase.LoadAssetAtPath<ExplorationVisualSettings>(path);
            if (!settings)
            {
                settings = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ExplorationVisualSettings>(ForestVisualPath));
                settings.name = assetName + "ExplorationVisualSettings";
                settings.CameraPitchDegrees = 32;
                settings.VerticalFieldOfViewDegrees = 34;
                settings.FollowDistanceMeters = 21;
                settings.DepthOfFieldApertureFNumber = 12;
                settings.DepthOfFieldFocalLengthMillimeters = 65;
                settings.AmbientLightColor = ruins ? new Color(0.54f, 0.64f, 0.72f) : new Color(0.72f, 0.65f, 0.51f);
                settings.FogColor = ruins ? new Color(0.20f, 0.30f, 0.38f) : new Color(0.58f, 0.64f, 0.55f);
                settings.SunlightColor = ruins ? new Color(0.76f, 0.88f, 1) : new Color(1, 0.86f, 0.65f);
                settings.SunlightIntensity = ruins ? 1.1f : 1.5f;
                settings.FogStartDistanceMeters = 35;
                settings.FogEndDistanceMeters = 65;
                AssetDatabase.CreateAsset(settings, path);
            }

            settings.ValidateOrThrow();
            return settings;
        }

        private static Material Material(string assetName, Color color)
        {
            var path = Root + "/Materials/" + assetName + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                material.SetColor("_BaseColor", color);
                material.SetFloat("_Smoothness", 0.12f);
                AssetDatabase.CreateAsset(material, path);
            }

            return material;
        }

        private static GameObject Shape(Transform parent, string name, PrimitiveType type, Vector3 position,
            Vector3 size, Material material)
        {
            var item = GameObject.CreatePrimitive(type);
            item.name = name;
            item.transform.SetParent(parent, false);
            item.transform.localPosition = position;
            item.transform.localScale = size;
            item.GetComponent<Renderer>().sharedMaterial = material;
            Object.DestroyImmediate(item.GetComponent<Collider>());
            return item;
        }

        private static GameObject Cube(Transform parent, string name, Vector3 position, Vector3 size, Material material)
        {
            return Shape(parent, name, PrimitiveType.Cube, position, size, material);
        }

        private static Mesh RoofMesh()
        {
            var path = Root + "/Meshes/GabledRoof.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh)
            {
                return mesh;
            }

            mesh = new Mesh { name = "GabledRoof" };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0, -0.5f), new Vector3(0, 1, -0.5f), new Vector3(0.5f, 0, -0.5f),
                new Vector3(-0.5f, 0, 0.5f), new Vector3(0, 1, 0.5f), new Vector3(0.5f, 0, 0.5f)
            };
            mesh.triangles = new[] { 0, 1, 2, 5, 4, 3, 0, 3, 4, 0, 4, 1, 1, 4, 5, 1, 5, 2, 0, 2, 5, 0, 5, 3 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        private static void House(Transform parent, Bounds bounds, int index, Material plaster, Material timber,
            Material roof, Material window)
        {
            var building = new GameObject("TownHouse_" + index).transform;
            building.SetParent(parent, false);
            Cube(building, "PlasterWalls", bounds.center, bounds.size, plaster);
            var roofObject = new GameObject("GabledRoof", typeof(MeshFilter), typeof(MeshRenderer));
            roofObject.transform.SetParent(building, false);
            roofObject.transform.localPosition = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
            roofObject.transform.localScale = new Vector3(bounds.size.x + 0.6f, 1.65f, bounds.size.z + 0.65f);
            roofObject.GetComponent<MeshFilter>().sharedMesh = RoofMesh();
            roofObject.GetComponent<MeshRenderer>().sharedMaterial = roof;
            var front = bounds.min.z - 0.035f;
            foreach (var horizontal in new[] { bounds.min.x + 0.1f, bounds.max.x - 0.1f })
            {
                Cube(building, "TimberUpright", new Vector3(horizontal, bounds.center.y, front),
                    new Vector3(0.16f, bounds.size.y, 0.16f), timber);
            }

            Cube(building, "TimberCrossbeam", new Vector3(bounds.center.x, bounds.max.y - 0.35f, front),
                new Vector3(bounds.size.x, 0.16f, 0.16f), timber);
            Cube(building, "Door", new Vector3(bounds.center.x, 0.85f, front - 0.02f), new Vector3(0.85f, 1.7f, 0.12f), timber);
            foreach (var offset in new[] { -1.15f, 1.15f })
            {
                Cube(building, "WindowFrame", new Vector3(bounds.center.x + offset, 1.65f, front - 0.02f),
                    new Vector3(0.82f, 1, 0.12f), timber);
                Cube(building, "AmberWindow", new Vector3(bounds.center.x + offset, 1.65f, front - 0.09f),
                    new Vector3(0.62f, 0.8f, 0.05f), window);
            }

            Cube(building, "Chimney", new Vector3(bounds.center.x + 1, bounds.max.y + 1.1f, bounds.center.z + 0.5f),
                new Vector3(0.5f, 1.8f, 0.6f), plaster);
        }

        private static GameObject BuildScenery(BattleDemoRegion region, bool ruins)
        {
            var stone = Material(ruins ? "RuinsLimestone" : "TownSandstone",
                ruins ? new Color(0.44f, 0.54f, 0.57f) : new Color(0.60f, 0.48f, 0.32f));
            var lightStone = Material("PaleStone", new Color(0.70f, 0.73f, 0.68f));
            var ground = Material(ruins ? "RuinsGround" : "TownGround",
                ruins ? new Color(0.23f, 0.33f, 0.31f) : new Color(0.42f, 0.46f, 0.26f));
            var paving = Material(ruins ? "RuinsPaving" : "TownPaving",
                ruins ? new Color(0.42f, 0.48f, 0.47f) : new Color(0.70f, 0.61f, 0.43f));
            var timber = Material("DarkTimber", new Color(0.24f, 0.15f, 0.10f));
            var plaster = Material("WarmPlaster", new Color(0.88f, 0.76f, 0.53f));
            var roof = Material("TerracottaRoof", new Color(0.56f, 0.20f, 0.13f));
            var blueRoof = Material("BlueSlateRoof", new Color(0.17f, 0.31f, 0.36f));
            var amber = Material("AmberGlass", new Color(1, 0.72f, 0.28f));
            var water = Material("TurquoiseWater", new Color(0.16f, 0.58f, 0.62f));
            var root = new GameObject(region.RegionId + "Scenery");
            try
            {
                Cube(root.transform, "DecorativeGround", new Vector3(0, GroundSurfaceHeightMeters - 0.1f, 0),
                    new Vector3(90, 0.2f, 90), ground);
                Cube(root.transform, "MainRoad", new Vector3(0, -0.025f, 0), new Vector3(24, 0.03f, 5.5f), paving);
                for (var horizontal = -11; horizontal <= 11; horizontal += 2)
                {
                    for (var depth = -2; depth <= 2; depth += 2)
                    {
                        Cube(root.transform, "PavingSlab", new Vector3(horizontal, -0.001f, depth),
                            new Vector3(1.88f, 0.035f, 1.88f), (horizontal + depth) % 3 == 0 ? stone : paving);
                    }
                }

                for (var index = 0; index < region.Walls.Length; index++)
                {
                    var bounds = region.Walls[index];
                    if (!ruins && index < 3)
                    {
                        House(root.transform, bounds, index, plaster, timber, index % 2 == 0 ? roof : blueRoof, amber);
                    }
                    else if (!ruins && index < 5)
                    {
                        Cube(root.transform, "MarketCounter", bounds.center, bounds.size, timber);
                        Cube(root.transform, "CanvasCounterTop", new Vector3(bounds.center.x, bounds.max.y, bounds.center.z),
                            new Vector3(bounds.size.x + 0.1f, 0.08f, bounds.size.z + 0.1f), index % 2 == 0 ? blueRoof : roof);
                        for (var crate = 0; crate < 4; crate++)
                        {
                            Shape(root.transform, "ProduceBasket", PrimitiveType.Sphere,
                                new Vector3(bounds.min.x + 0.6f + crate * 0.85f, 1.08f, bounds.center.z),
                                new Vector3(0.45f, 0.28f, 0.45f), amber);
                        }
                    }
                    else if (!ruins)
                    {
                        Cube(root.transform, "FountainBase", Vector3.Scale(bounds.center, new Vector3(1, 0, 1)) + Vector3.up * 0.2f,
                            new Vector3(bounds.size.x, 0.4f, bounds.size.z), stone);
                        Shape(root.transform, "FountainWater", PrimitiveType.Cylinder, new Vector3(bounds.center.x, 0.43f, bounds.center.z),
                            new Vector3(1.9f, 0.04f, 1.9f), water);
                        Shape(root.transform, "FountainPillar", PrimitiveType.Cylinder, bounds.center + Vector3.up * 0.1f,
                            new Vector3(0.38f, 0.7f, 0.38f), lightStone);
                        Shape(root.transform, "FountainCrown", PrimitiveType.Sphere,
                            new Vector3(bounds.center.x, 1.45f, bounds.center.z), Vector3.one * 0.45f, amber);
                    }
                    else
                    {
                        Cube(root.transform, "ColumnFoot", new Vector3(bounds.center.x, 0.18f, bounds.center.z),
                            new Vector3(bounds.size.x, 0.36f, bounds.size.z), stone);
                        Cube(root.transform, "WeatheredColumn", bounds.center,
                            Vector3.Scale(bounds.size, new Vector3(0.76f, 1, 0.76f)), lightStone);
                        Cube(root.transform, "ColumnCapital", new Vector3(bounds.center.x, bounds.max.y - 0.15f, bounds.center.z),
                            new Vector3(bounds.size.x, 0.3f, bounds.size.z), stone);
                    }
                }

                if (ruins)
                {
                    Cube(root.transform, "AncientLintel", new Vector3(-2.5f, 4.15f, 4.5f), new Vector3(6.7f, 0.6f, 1.5f), stone);
                    Cube(root.transform, "BrokenLintel", new Vector3(3.6f, 4.05f, 4.5f), new Vector3(2.8f, 0.45f, 1.4f), stone);
                    for (var index = 0; index < 7; index++)
                    {
                        Cube(root.transform, "BackdropWall", new Vector3(-10 + index * 3.3f, 0.65f + index % 2 * 0.4f, 8.8f),
                            new Vector3(3, 1.3f + index % 2 * 0.8f, 0.9f), stone);
                    }

                    Shape(root.transform, "StarfireCrystal", PrimitiveType.Sphere, new Vector3(0.5f, 2.4f, 0),
                        new Vector3(0.7f, 1.2f, 0.7f), water);
                }
                else
                {
                    for (var index = 0; index < 3; index++)
                    {
                        Cube(root.transform, "MarketTable", new Vector3(-10 + index * 1.2f, 0.6f, 5.6f),
                            new Vector3(0.95f, 1.2f, 0.7f), timber);
                        Shape(root.transform, "MarketProduce", PrimitiveType.Sphere,
                            new Vector3(-10 + index * 1.2f, 1.35f, 5.6f), Vector3.one * 0.45f, amber);
                    }
                }

                for (var index = 0; index < 9; index++)
                {
                    Foliage(root.transform, new Vector3(-13 + index * 3.2f, 0, 10.2f),
                        index % 2 == 0 ? "tree_oak" : "tree_pineRoundA", 1.8f);
                }

                foreach (var position in new[]
                    { new Vector3(-12.8f, 0, -5), new Vector3(12.8f, 0, 4),
                        new Vector3(-8, 0, -7.4f), new Vector3(10.7f, 0, -7.6f) })
                {
                    Foliage(root.transform, position, "plant_bush", 1.4f);
                }

                Gateways(root.transform, region, timber, ruins ? water : amber);
                var path = Root + "/" + (ruins ? "RuinsCourtyard" : "AmberTown") + "Scenery.prefab";
                return PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void Foliage(Transform parent, Vector3 position, string assetName, float scale)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Load/Environments/KenneyNature/Prefabs/" + assetName + ".prefab");
            if (!source)
            {
                throw new InvalidOperationException("缺少已入库植被：" + assetName);
            }

            var item = Object.Instantiate(source, parent);
            item.transform.localPosition = position;
            item.transform.localScale *= scale;
            foreach (var collider in item.GetComponentsInChildren<Collider>())
            {
                Object.DestroyImmediate(collider);
            }
        }

        private static void Gateways(Transform parent, BattleDemoRegion region, Material timber, Material marker)
        {
            foreach (var exit in region.Exits)
            {
                var origin = new Vector3(exit.Position.x, 0, exit.Position.y);
                foreach (var side in new[] { -1, 1 })
                {
                    Cube(parent, "TravelPost", origin + new Vector3(0, 1.15f, side * 1.1f), new Vector3(0.18f, 2.3f, 0.18f), timber);
                    Shape(parent, "TravelLantern", PrimitiveType.Sphere,
                        origin + new Vector3(0, 2.35f, side * 1.1f), Vector3.one * 0.3f, marker);
                }

                Cube(parent, "TravelThreshold", origin + Vector3.up * 0.015f, new Vector3(0.45f, 0.035f, 2), marker);
                var text = new GameObject("TravelDestination", typeof(TextMesh));
                text.transform.SetParent(parent, false);
                text.transform.localPosition = origin + new Vector3(0, 2.9f, 0);
                text.transform.localRotation = Quaternion.Euler(25, 0, 0);
                var label = text.GetComponent<TextMesh>();
                label.text = "[F] " + exit.Destination.RegionId.ToUpperInvariant();
                label.fontSize = 48;
                label.characterSize = 0.05f;
                label.anchor = TextAnchor.MiddleCenter;
                label.color = new Color(1, 0.92f, 0.65f);
            }
        }

        /// <summary>旧森林 writer 重建时恢复已生成的区域引用与出口，避免全量更新切断地图连接。</summary>
        public static void BindExistingForest(Scene scene)
        {
            var region = AssetDatabase.LoadAssetAtPath<BattleDemoRegion>(Root + "/ForestRegion.asset");
            if (!region)
            {
                return;
            }

            var controller = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<BattleDemoController>(true)).Single();
            controller.ConfigureRegion(region);
            var existing = scene.GetRootGameObjects().FirstOrDefault(root => root.name == "RegionGateways");
            if (existing)
            {
                Object.DestroyImmediate(existing);
            }

            var gateways = new GameObject("RegionGateways");
            SceneManager.MoveGameObjectToScene(gateways, scene);
            Gateways(gateways.transform, region, Material("DarkTimber", new Color(0.24f, 0.15f, 0.10f)),
                Material("AmberGlass", new Color(1, 0.72f, 0.28f)));
        }

        private static void WriteScene(BattleDemoRegion region, GameObject scenery, ExplorationVisualSettings settings)
        {
            if (!File.Exists(region.ScenePath) && !AssetDatabase.CopyAsset(BattleDemoAssets.ScenePath, region.ScenePath))
            {
                throw new InvalidOperationException("无法复制已有 Demo 场景：" + region.ScenePath);
            }

            var previous = SceneManager.GetActiveScene();
            var scene = SceneManager.GetSceneByPath(region.ScenePath);
            var openedHere = !scene.isLoaded;
            if (openedHere)
            {
                scene = EditorSceneManager.OpenScene(region.ScenePath, OpenSceneMode.Additive);
            }

            try
            {
                SceneManager.SetActiveScene(scene);
                var controller = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<BattleDemoController>(true)).Single();
                controller.ConfigureRegion(region);
                if (scenery)
                {
                    var inheritedGateways = scene.GetRootGameObjects().FirstOrDefault(root => root.name == "RegionGateways");
                    if (inheritedGateways)
                    {
                        Object.DestroyImmediate(inheritedGateways);
                    }

                    var presentation = controller.GetComponent<ForestScenePresentation>();
                    presentation.SceneryPrefab = scenery;
                    presentation.AuthoredObstacleVisuals = true;
                    presentation.VisualSettings = settings;
                    var camera = controller.ViewCamera;
                    camera.GetComponent<BattleDemoCameraRig>().SetVisualSettings(settings);
                    camera.backgroundColor = settings.FogColor;
                    camera.farClipPlane = settings.CameraFarClipDistanceMeters;
                    camera.fieldOfView = settings.VerticalFieldOfViewDegrees;
                    var profilePath = Root + "/" + region.RegionId + "DepthOfFieldProfile.asset";
                    var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(profilePath);
                    if (!profile)
                    {
                        profile = Object.Instantiate(presentation.DepthOfFieldVolume.sharedProfile);
                        AssetDatabase.CreateAsset(profile, profilePath);
                        foreach (var component in profile.components.ToArray())
                        {
                            var copy = Object.Instantiate(component);
                            profile.components[profile.components.IndexOf(component)] = copy;
                            AssetDatabase.AddObjectToAsset(copy, profile);
                        }
                    }

                    if (profile.TryGet<DepthOfField>(out var depthOfField))
                    {
                        depthOfField.focalLength.Override(settings.DepthOfFieldFocalLengthMillimeters);
                        depthOfField.aperture.Override(settings.DepthOfFieldApertureFNumber);
                        EditorUtility.SetDirty(depthOfField);
                    }

                    EditorUtility.SetDirty(profile);
                    AssetDatabase.SaveAssetIfDirty(profile);
                    presentation.DepthOfFieldVolume.sharedProfile = profile;
                    RenderSettings.ambientMode = AmbientMode.Flat;
                    RenderSettings.ambientLight = settings.AmbientLightColor;
                    RenderSettings.fog = true;
                    RenderSettings.fogMode = FogMode.Linear;
                    RenderSettings.fogColor = settings.FogColor;
                    RenderSettings.fogStartDistance = settings.FogStartDistanceMeters;
                    RenderSettings.fogEndDistance = settings.FogEndDistanceMeters;
                    var light = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Light>())
                        .First(item => item.type == LightType.Directional);
                    light.color = settings.SunlightColor;
                    light.intensity = settings.SunlightIntensity;
                    light.transform.rotation = Quaternion.Euler(settings.SunlightEulerDegrees);
                }
                else
                {
                    BindExistingForest(scene);
                }

                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene))
                {
                    throw new InvalidOperationException("区域场景保存失败：" + region.ScenePath);
                }
            }
            finally
            {
                SceneManager.SetActiveScene(previous);
                if (openedHere)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }
    }
}
