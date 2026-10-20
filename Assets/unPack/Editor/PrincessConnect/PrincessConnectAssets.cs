using System;
using System.IO;
using System.Linq;
using ATFramework.Presentation;
using Spine.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ATFramework.Editor
{
    public static class PrincessConnectAssets
    {
        public const string Root = "Assets/Load/Characters/PrincessConnect";
        public const string PreviewScene = "Assets/unPack/Scene/PrincessConnectPreview.unity";

        [MenuItem("ATFramework/美术/生成公主连结角色与预览场景")]
        public static void BuildAssets()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请退出 Play 后生成资源");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            AssetDatabase.Refresh();
            var prefabs = new[]
            {
                CreateCharacter("100361", "怜", "04", "100301_joyResult", "100301_skill1"),
                CreateCharacter("100261", "优衣", "07", "100201_joyResult", "100201_skill1"),
                CreateCharacter("109731", "蕾姆", "24", "109701_joyResult", "109701_skill1"),
                CreateCharacter("109831", "拉姆", "24", "109801_joyResult", "109801_skill1"),
                CreateCharacter("109931", "爱蜜莉雅", "23", "109901_joyResult", "109901_skill1"),
                CreateCharacter("107531", "佩可（夏日）", "05", "107501_joyResult", "107501_skill1"),
                CreateCharacter("107631", "可可萝（夏日）", "06", "107601_joyResult", "107601_skill1"),
                CreateCharacter("107831", "凯露（夏日）", "07", "107801_joyResult", "107801_skill1"),
                CreateCharacter("112031", "凯露（新年）", "21", "112001_joyResult", "112001_skill1")
            };
            CreatePreview(prefabs);
            AssetDatabase.SaveAssets();
            Debug.Log("[ATFramework] Princess Connect assets generated: " + string.Join(", ", prefabs.Select(value => value.name)));
        }

        [MenuItem("ATFramework/美术/打开公主连结预览场景")]
        public static void OpenPreview()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(PreviewScene);
        }

        public static void BuildPreviewPlayer()
        {
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { PreviewScene },
                locationPathName = "Builds/PrincessConnectPreview/ATFramework.app",
                target = BuildTarget.StandaloneOSX,
                options = BuildOptions.Development
            });
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new InvalidOperationException("公主连结预览 Player 构建失败");
        }

        private static GameObject CreateCharacter(string id, string displayName, string prefix, string victory, string skill)
        {
            var folder = Root + "/" + displayName + "_" + id;
            var texturePath = folder + "/" + id + ".png";
            var importer = (TextureImporter)AssetImporter.GetAtPath(texturePath);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            // 原图为 PMA；不要让 Unity 再进行透明边缘扩色。
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = 2048;
            importer.SaveAndReimport();

            var shader = Shader.Find("ATFramework/Spine36 Unlit URP");
            if (!shader) throw new InvalidOperationException("缺少 Spine 3.6 URP 着色器");
            var material = LoadOrCreate<Material>(folder + "/" + displayName + "_Material.mat", () => new Material(shader));
            material.name = displayName + "_Material";
            material.shader = shader;
            material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            EditorUtility.SetDirty(material);

            var atlas = LoadOrCreate<AtlasAsset>(folder + "/" + displayName + "_Atlas.asset");
            atlas.name = displayName + "_Atlas";
            atlas.atlasFile = AssetDatabase.LoadAssetAtPath<TextAsset>(folder + "/" + id + ".atlas.txt");
            atlas.materials = new[] { material };
            atlas.Clear();
            if (atlas.GetAtlas() == null) throw new InvalidOperationException(id + " 图集绑定失败");
            EditorUtility.SetDirty(atlas);

            var data = LoadOrCreate<SkeletonDataAsset>(folder + "/" + displayName + "_SkeletonData.asset");
            data.name = displayName + "_SkeletonData";
            data.atlasAssets = new[] { atlas };
            data.skeletonJSON = AssetDatabase.LoadAssetAtPath<TextAsset>(folder + "/" + id + ".skel.bytes");
            data.scale = 0.004f;
            data.defaultMix = 0.1f;
            data.Clear();
            var skeletonData = data.GetSkeletonData(false);
            if (skeletonData == null) throw new InvalidOperationException(id + " 骨骼读取失败");
            if (skeletonData.Version != "3.6.39") throw new InvalidOperationException(id + " 非预期骨骼版本");
            EditorUtility.SetDirty(data);

            var profile = LoadOrCreate<CharacterAnimationProfile>(folder + "/" + displayName + "_Motion.asset");
            profile.name = displayName + "_Motion";
            profile.CharacterId = id;
            profile.DisplayName = displayName;
            profile.SkeletonData = data;
            profile.MixDuration = 0.1f;
            profile.Motions = new[]
            {
                Binding(CharacterMotion.Idle, prefix + "_idle", true),
                Binding(CharacterMotion.Walk, prefix + "_walk", true),
                Binding(CharacterMotion.Run, prefix + "_run", true),
                Binding(CharacterMotion.Attack, prefix + "_attack"),
                Binding(CharacterMotion.Hurt, prefix + "_damage"),
                Binding(CharacterMotion.Down, prefix + "_die"),
                Binding(CharacterMotion.Victory, victory),
                Binding(CharacterMotion.Skill, skill)
            };
            foreach (var binding in profile.Motions)
                if (skeletonData.FindAnimation(binding.Animation) == null)
                    throw new InvalidOperationException(id + " 缺少 " + binding.Animation);
            EditorUtility.SetDirty(profile);

            var root = new GameObject(displayName);
            try
            {
                var visual = new GameObject("Visual");
                visual.transform.SetParent(root.transform, false);
                var animation = SkeletonAnimation.AddToGameObject(visual, data);
                animation.AnimationName = prefix + "_idle";
                animation.loop = true;
                animation.pmaVertexColors = true;
                animation.Update(0);
                animation.LateUpdate();
                var bounds = GetVisibleBounds(animation.Skeleton);
                var feet = GetVisibleBounds(animation.Skeleton, feetOnly: true);
                // 用待机姿态确定脚底，后续动作不逐帧重置内部骨骼位移。
                visual.transform.localPosition = new Vector3(0, -feet.y, 0);
                root.AddComponent<SpineCharacterView>().Configure(profile, animation);
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, folder + "/" + displayName + ".prefab");
                Directory.CreateDirectory("Logs");
                File.WriteAllText("Logs/PrincessConnect-" + id + ".json", JsonUtility.ToJson(new AssetReport
                {
                    CharacterId = id, SpineVersion = skeletonData.Version,
                    IdleBounds = bounds,
                    FootBaseline = feet.y,
                    Animations = skeletonData.Animations.Select(value => value.Name).ToArray()
                }, true));
                return prefab;
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static CharacterMotionBinding Binding(CharacterMotion motion, string animation, bool loop = false)
            => new CharacterMotionBinding { Motion = motion, Animation = animation, Loop = loop, Speed = 1 };

        private static Vector4 GetVisibleBounds(Spine.Skeleton skeleton, bool feetOnly = false)
        {
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var slot in skeleton.DrawOrder)
            {
                if (slot.A <= 0) continue;
                float[] vertices;
                var region = slot.Attachment as Spine.RegionAttachment;
                var mesh = slot.Attachment as Spine.MeshAttachment;
                if (region != null)
                {
                    if (region.A <= 0 || region.RegionWidth <= 1 || region.RegionHeight <= 1) continue;
                    vertices = new float[8];
                    region.ComputeWorldVertices(slot.Bone, vertices, 0);
                }
                else if (mesh != null)
                {
                    if (mesh.A <= 0 || mesh.RegionWidth <= 1 || mesh.RegionHeight <= 1) continue;
                    vertices = new float[mesh.WorldVerticesLength];
                    mesh.ComputeWorldVertices(slot, 0, vertices.Length, vertices, 0);
                }
                else continue;
                if (feetOnly)
                {
                    var path = region != null ? region.Path : mesh.Path;
                    // 当前素材将鞋与小腿合在 legB / legF 附件中。
                    if (!path.StartsWith("leg", StringComparison.Ordinal)) continue;
                }
                for (var i = 0; i < vertices.Length; i += 2)
                {
                    var vertex = new Vector2(vertices[i], vertices[i + 1]);
                    min = Vector2.Min(min, vertex);
                    max = Vector2.Max(max, vertex);
                }
            }
            if (float.IsInfinity(min.x)) throw new InvalidOperationException("待机没有可见附件");
            return new Vector4(min.x, min.y, max.x - min.x, max.y - min.y);
        }

        private static T LoadOrCreate<T>(string path, Func<T> create = null) where T : UnityEngine.Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset) return asset;
            asset = create != null ? create() : (T)(UnityEngine.Object)ScriptableObject.CreateInstance(typeof(T));
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static void CreatePreview(GameObject[] prefabs)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PreviewScene));
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.orthographic = true;
            camera.orthographicSize = 6.2f;
            camera.transform.position = new Vector3(0, 4, -15);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.15f, 0.19f, 0.25f);
            var light = new GameObject("Directional Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(45, -30, 0);

            var views = prefabs.Select((prefab, index) =>
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                instance.transform.position = new Vector3((index % 3 - 1) * 4, (2 - index / 3) * 3.2f, 0);
                return instance.GetComponent<SpineCharacterView>();
            }).ToArray();
            for (var row = 0; row < 3; row++)
            {
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.name = "Preview Ground " + row;
                ground.transform.position = new Vector3(0, row * 3.2f - 0.1f, 0.8f);
                ground.transform.localScale = new Vector3(15, 0.15f, 2);
            }
            var sequence = new GameObject("Character Preview").AddComponent<CharacterPreviewSequence>();
            sequence.Configure(views);
            EditorSceneManager.SaveScene(scene, PreviewScene);
        }

        [Serializable]
        private sealed class AssetReport
        {
            public string CharacterId;
            public string SpineVersion;
            public Vector4 IdleBounds;
            public float FootBaseline;
            public string[] Animations;
        }
    }
}
