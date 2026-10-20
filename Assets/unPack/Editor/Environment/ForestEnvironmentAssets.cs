using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ATFramework.Presentation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ATFramework.Editor.Environment
{
    /// <summary>原型森林美术接入；不承担探索、导航或战斗规则。</summary>
    public static class ForestEnvironmentAssets
    {
        public const string Root = "Assets/Load/Environments/KenneyNature";
        public const string PreviewScene = "Assets/unPack/Scene/ForestEnvironmentPreview.unity";
        private const string Output = "work/forest-environment";
        private static readonly string[] Models =
        {
            "ground_grass", "ground_pathStraight", "ground_pathCross",
            "tree_oak", "tree_pineRoundA", "tree_default", "rock_largeA", "rock_largeB",
            "rock_smallA", "rock_tallA", "stone_tallA", "sign", "stump_round", "log",
            "plant_bush", "grass", "flower_redA", "tent_smallOpen"
        };

        [MenuItem("ATFramework/美术/生成原型森林资源与预览场景")]
        public static void BuildAssets()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请退出 Play 后生成森林资源。");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            AssetDatabase.Refresh();
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("URP Lit Shader 不可用。");
            Directory.CreateDirectory(Root + "/Materials");
            Directory.CreateDirectory(Root + "/Prefabs");
            AssetDatabase.Refresh();
            var text = AssetDatabase.LoadAssetAtPath<TextAsset>(Root + "/KenneyPalette.json");
            if (!text) throw new InvalidOperationException("缺少来自官方 MTL 的颜色表。");
            var colors = JsonUtility.FromJson<Palette>(text.text).colors;
            var materials = colors.ToDictionary(c => c.name,
                c => Material(c.name, new Color(c.r, c.g, c.b), shader));
            foreach (var model in Models) CreatePrefab(model, materials);
            CreatePreview(shader);
            AssetDatabase.SaveAssets();
            ValidateAssets();
            Debug.Log("[ATFramework] Forest assets ready: 18 models, " + colors.Length + " source colors.");
        }

        [MenuItem("ATFramework/美术/打开原型森林预览场景")]
        public static void OpenPreview()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(PreviewScene);
        }

        private static Material Material(string name, Color color, Shader shader)
        {
            var path = Root + "/Materials/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material) { material = new Material(shader); AssetDatabase.CreateAsset(material, path); }
            material.shader = shader;
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0.05f);
            material.SetFloat("_Metallic", 0);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void CreatePrefab(string name, IReadOnlyDictionary<string, Material> materials)
        {
            var path = Root + "/Models/" + name + ".fbx";
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!source) throw new InvalidOperationException("无法导入模型：" + path);
            var root = new GameObject(name);
            try
            {
                var visual = UnityEngine.Object.Instantiate(source, root.transform);
                visual.name = "Visual";
                foreach (var renderer in visual.GetComponentsInChildren<Renderer>(true))
                {
                    renderer.sharedMaterials = renderer.sharedMaterials.Select(m =>
                    {
                        var key = m ? m.name.Replace(" (Instance)", "") : "_defaultMat";
                        if (!materials.TryGetValue(key, out var replacement))
                            throw new InvalidOperationException(name + " 材质未映射：" + key);
                        return replacement;
                    }).ToArray();
                }
                var bounds = BoundsOf(visual);
                // 统一资源根为脚底中心，保留原模型文件和网格。
                visual.transform.localPosition -= new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                bounds = BoundsOf(visual);
                if (!name.StartsWith("ground_", StringComparison.Ordinal) && name != "grass" && name != "flower_redA")
                {
                    var collider = root.AddComponent<BoxCollider>();
                    collider.center = bounds.center;
                    collider.size = bounds.size;
                    if (name.StartsWith("tree_", StringComparison.Ordinal))
                    {
                        collider.center = new Vector3(0, bounds.size.y * 0.22f, 0);
                        collider.size = new Vector3(bounds.size.x * 0.18f, bounds.size.y * 0.44f, bounds.size.z * 0.18f);
                    }
                }
                PrefabUtility.SaveAsPrefabAsset(root, Root + "/Prefabs/" + name + ".prefab");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static Bounds BoundsOf(GameObject obj)
        {
            var renderers = obj.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) throw new InvalidOperationException(obj.name + " 无可见 Renderer。");
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            if (bounds.size.sqrMagnitude < 0.000001f) throw new InvalidOperationException(obj.name + " 网格尺寸为零。");
            return bounds;
        }

        private static GameObject Place(string model, Transform parent, Vector3 position, float height, float yaw = 0)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "/Prefabs/" + model + ".prefab");
            var obj = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            var bounds = BoundsOf(obj);
            obj.transform.localScale = Vector3.one * (height / bounds.size.y);
            obj.transform.position = position;
            obj.transform.rotation = Quaternion.Euler(0, yaw, 0);
            return obj;
        }

        private static void CreatePreview(Shader shader)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.60f, 0.65f, 0.67f);
            RenderSettings.fog = false;
            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.orthographic = true;
            camera.orthographicSize = 11.2f;
            camera.transform.position = new Vector3(0, 18, -22);
            camera.transform.LookAt(Vector3.zero);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.19f, 0.21f);
            camera.farClipPlane = 100;
            var light = new GameObject("Directional Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.4f;
            light.shadows = LightShadows.Soft;
            light.transform.rotation = Quaternion.Euler(50, -35, 0);

            var level = new GameObject("ForestEnvironment").transform;
            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "Ground_24x16";
            ground.transform.SetParent(level);
            ground.transform.position = new Vector3(0, -0.16f, 0);
            ground.transform.localScale = new Vector3(24, 0.3f, 16);
            ground.GetComponent<Renderer>().sharedMaterial = Material("PreviewGround", new Color(0.31f, 0.47f, 0.23f), shader);
            var tiles = new GameObject("GroundTiles_Decoration").transform;
            tiles.SetParent(level);
            for (var x = -10; x <= 10; x += 4)
                for (var z = -6; z <= 6; z += 4)
                {
                    var source = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "/Prefabs/ground_grass.prefab");
                    var tile = (GameObject)PrefabUtility.InstantiatePrefab(source, tiles);
                    var b = BoundsOf(tile);
                    // 官方草地是零厚度平面，只缩放 XZ，避免除以零高度。
                    tile.transform.localScale = new Vector3(4 / b.size.x, 1, 4 / b.size.z);
                    tile.transform.position = new Vector3(x, 0, z);
                }

            var wall = new GameObject("CentralObstacle_1x4");
            wall.transform.SetParent(level);
            wall.transform.position = new Vector3(0.5f, 0, 0);
            var wallCollider = wall.AddComponent<BoxCollider>();
            wallCollider.center = new Vector3(0, 0.65f, 0);
            wallCollider.size = new Vector3(1, 1.3f, 4);
            for (var z = -1.5f; z <= 1.5f; z += 1)
            {
                var rock = Place("rock_largeA", wall.transform, new Vector3(0.5f, 0, z), 1.3f);
                var size = BoundsOf(rock).size;
                rock.transform.localScale = Vector3.Scale(rock.transform.localScale, new Vector3(0.95f / size.x, 1, 0.98f / size.z));
                var nested = rock.GetComponent<Collider>();
                if (nested) nested.enabled = false;
            }

            var trees = new GameObject("PerimeterTrees").transform;
            trees.SetParent(level);
            for (var i = 0; i < 9; i++)
            {
                var x = -10.5f + i * 2.6f;
                Place(i % 2 == 0 ? "tree_oak" : "tree_pineRoundA", trees, new Vector3(x, 0, 6.9f), 3.1f + i % 3 * 0.3f, i * 31);
            }
            foreach (var x in new[] { -11f, 11f })
                foreach (var z in new[] { -5f, 0f, 4f })
                    Place("tree_default", trees, new Vector3(x, 0, z), 3.3f, z * 15);
            Place("tree_oak", trees, new Vector3(-3.5f, 0, -6.4f), 3.1f);
            Place("tree_oak", trees, new Vector3(7, 0, -6.2f), 3.4f, 60);

            var props = new GameObject("Props").transform;
            props.SetParent(level);
            Place("sign", props, new Vector3(-8, 0, -4), 1.2f, 180).name = "InvestigationSign_VisualOnly";
            Place("tent_smallOpen", props, new Vector3(-8, 0, 4), 1.8f, 160);
            Place("log", props, new Vector3(-6, 0, 4), 0.65f, 60);
            Place("stump_round", props, new Vector3(-8.5f, 0, 2), 0.45f);
            Place("stone_tallA", props, new Vector3(8.5f, 0, 4.5f), 1.8f);
            foreach (var p in new[] { new Vector3(-6, 0, -5), new Vector3(5.5f, 0, 5), new Vector3(9, 0, -4.8f) })
            {
                Place("plant_bush", props, p, 0.6f);
                Place("flower_redA", props, p + Vector3.right * 0.9f, 0.4f);
            }

            var markers = new GameObject("LayoutMarkers_TransformsOnly").transform;
            markers.SetParent(level);
            Marker(markers, "ExplorationSpawn", new Vector3(-10, 0, 0));
            Marker(markers, "EncounterMin_XZ", new Vector3(-7, 0, -6));
            Marker(markers, "EncounterMax_XZ", new Vector3(10, 0, 6));
            for (var i = 0; i < 4; i++) Marker(markers, "DeploymentCandidate_" + i, new Vector3(-5 + i, 0, 2.5f));

            var actors = new GameObject("SpineScaleReference_VisualOnly").transform;
            actors.SetParent(level);
            Character("100361", "H01_Rei", actors, new Vector3(-3, 0, -1.2f), false, camera);
            Character("100261", "H02_Yui", actors, new Vector3(-5, 0, 0.8f), false, camera);
            Character("109731", "E01_Rem", actors, new Vector3(4, 0, -1), true, camera);
            Character("109931", "E02_Emilia", actors, new Vector3(6, 0, 1.4f), true, camera);
            Directory.CreateDirectory(Path.GetDirectoryName(PreviewScene));
            EditorSceneManager.SaveScene(scene, PreviewScene);
        }

        private static void Marker(Transform parent, string name, Vector3 position)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent);
            obj.transform.position = position;
        }

        private static void Character(string id, string name, Transform parent, Vector3 position, bool left, Camera camera)
        {
            // 资源目录／显示名可以整理，角色身份只取现有动作配置的稳定 ID。
            var matches = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Load/Characters/PrincessConnect" })
                .Select(guid => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(prefab =>
                {
                    var candidate = prefab ? prefab.GetComponent<SpineCharacterView>() : null;
                    return candidate && candidate.Profile && candidate.Profile.CharacterId == id;
                }).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("角色 " + id + " 需要唯一 Prefab，实际找到 " + matches.Length);
            var prefab = matches[0];
            var actor = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            actor.name = name;
            actor.transform.position = position;
            actor.transform.rotation = camera.transform.rotation;
            var view = actor.GetComponent<SpineCharacterView>();
            view.Play(CharacterMotion.Idle);
            view.SetFacing(left);
            view.Animation.Update(0);
            view.Animation.LateUpdate();
            var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "FootReference";
            ring.transform.SetParent(parent);
            ring.transform.position = position + Vector3.up * 0.015f;
            ring.transform.localScale = new Vector3(0.7f, 0.01f, 0.7f);
            ring.GetComponent<Renderer>().sharedMaterial = Material(left ? "EnemyFoot" : "AllyFoot",
                left ? new Color(0.85f, 0.30f, 0.25f) : new Color(0.25f, 0.65f, 0.85f), Shader.Find("Universal Render Pipeline/Lit"));
            UnityEngine.Object.DestroyImmediate(ring.GetComponent<Collider>());
        }

        public static void ValidateAssets()
        {
            var problems = new List<string>();
            foreach (var model in Models)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "/Prefabs/" + model + ".prefab");
                if (!prefab) { problems.Add(model + " prefab missing"); continue; }
                foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
                    if (renderer.sharedMaterials.Any(m => !m || !m.shader || !m.shader.isSupported || m.shader.name != "Universal Render Pipeline/Lit"))
                        problems.Add(model + " invalid material");
                foreach (var dependency in AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(prefab), true))
                    if (!dependency.StartsWith(Root + "/", StringComparison.Ordinal) && !dependency.StartsWith("Packages/", StringComparison.Ordinal) && !dependency.StartsWith("Resources/", StringComparison.Ordinal))
                        problems.Add(model + " unexpected dependency " + dependency);
            }
            if (SceneManager.GetActiveScene().path != PreviewScene)
                problems.Add("validation requires the forest preview scene");
            else
            {
                var wall = GameObject.Find("CentralObstacle_1x4");
                var collider = wall ? wall.GetComponent<BoxCollider>() : null;
                if (!collider || collider.size != new Vector3(1, 1.3f, 4)) problems.Add("central collider mismatch");
                if (UnityEngine.Object.FindObjectsByType<SpineCharacterView>().Length != 4) problems.Add("expected four Spine references");
            }
            if (problems.Count > 0) throw new InvalidOperationException(string.Join("\n", problems));
            Directory.CreateDirectory(Output);
            File.WriteAllText(Output + "/validation.txt", "PASS: 18 imported model prefabs, supported URP materials, scoped dependencies; scene has 4 Spine references and central collider.\n");
        }

        /// <summary>命令行入口：生成资源并输出相机离屏预览，不等同于 Game View 或玩法验收。</summary>
        public static void BuildAndCapture()
        {
            try
            {
                BuildAssets();
                var camera = Camera.main;
                var texture = RenderTexture.GetTemporary(1440, 900, 24, RenderTextureFormat.ARGB32);
                var previous = RenderTexture.active;
                Texture2D pixels = null;
                var oldPipeline = QualitySettings.renderPipeline;
                try
                {
                    QualitySettings.renderPipeline = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>("Assets/BasePack/Configs/Rendering/PC_RPAsset.asset");
                    var request = new RenderPipeline.StandardRequest { destination = texture };
                    if (!RenderPipeline.SupportsRenderRequest(camera, request)) throw new InvalidOperationException("当前管线不支持离屏预览。");
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    RenderTexture.active = texture;
                    pixels = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
                    pixels.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                    pixels.Apply();
                    File.WriteAllBytes(Output + "/forest-camera-preview.png", pixels.EncodeToPNG());
                }
                finally
                {
                    QualitySettings.renderPipeline = oldPipeline;
                    RenderTexture.active = previous;
                    if (pixels) UnityEngine.Object.DestroyImmediate(pixels);
                    RenderTexture.ReleaseTemporary(texture);
                }
                Debug.Log("[ATFramework] Forest import validation and camera preview complete.");
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                if (Application.isBatchMode) EditorApplication.Exit(1);
                else throw;
            }
        }

        [Serializable] private sealed class Palette { public PaletteColor[] colors; }
        [Serializable] private sealed class PaletteColor { public string name; public float r, g, b; }
    }
}
