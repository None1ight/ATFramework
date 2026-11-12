using System;
using System.Collections.Generic;
using System.IO;
using ATFramework.Presentation;
using ATFramework.Unity.Battle.Demo;
using ATFramework.Unity.Battle.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ATFramework.Editor.Battle
{
    /// <summary>由既有面板 writer 调用；头像只从本工程角色资源生成并通过序列化引用消费。</summary>
    public static class BattleDemoTimelineAssets
    {
        public const string PortraitDirectory = "Assets/Load/Textures/Battle/Portraits";
        private const int PortraitPixels = 256;
        private const float PanelWidth = 252;
        private static readonly Color Gold = new Color(0.92f, 0.76f, 0.43f);

        [MenuItem("ATFramework/Battle/Regenerate AT Portraits")]
        public static void RegeneratePortraits()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("请退出 Play 后生成头像。");
            }

            var configuration = AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>(BattleDemoAssets.ConfigurationPath);
            foreach (var prefab in configuration.ActorPrefabs)
            {
                RenderPortrait(prefab, PortraitDirectory + "/" + prefab.name + "_ATPortrait.png");
            }

            Debug.Log("[ATBattle UI] Portraits regenerated from character face attachments.");
        }

        public static void Configure(BattleDemoPanel panel)
        {
            var configuration = AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>(BattleDemoAssets.ConfigurationPath);
            if (!configuration)
            {
                throw new InvalidOperationException("生成 AT 队列前需要 Demo 配置。请先创建配置，再运行面板 writer。");
            }

            var portraits = new List<BattleDemoPanel.ActorPortrait>();
            for (var index = 0; index < configuration.ActorPrefabs.Length; index++)
            {
                var prefab = configuration.ActorPrefabs[index];
                if (!prefab)
                {
                    throw new InvalidOperationException("AT 头像缺少角色 Prefab，位置 " + index);
                }

                var actorId = configuration.Actors[index].ActorId;
                var portraitPath = PortraitDirectory + "/" + prefab.name + "_ATPortrait.png";
                if (!File.Exists(portraitPath))
                {
                    RenderPortrait(prefab, portraitPath);
                }

                var portrait = AssetDatabase.LoadAssetAtPath<Sprite>(portraitPath);
                if (!portrait)
                {
                    throw new InvalidOperationException("AT 头像尚未正确导入：" + portraitPath);
                }

                portraits.Add(new BattleDemoPanel.ActorPortrait
                {
                    ActorId = actorId,
                    DisplayName = prefab.name,
                    Portrait = portrait
                });
            }

            panel.TimelinePortraits = portraits.ToArray();
            var area = (RectTransform)panel.TimelineArea.transform;
            area.sizeDelta = new Vector2(PanelWidth, 640);
            area.GetComponent<Image>().color = new Color(0.018f, 0.035f, 0.065f, 0.93f);
            area.GetComponent<Image>().raycastTarget = false;
            panel.Timeline.gameObject.SetActive(false);
            var previous = area.Find("PortraitTimeline");
            var content = previous ? (RectTransform)previous : Rect(area, "PortraitTimeline", 0, 0, PanelWidth, 640);
            content.anchorMin = Vector2.zero;
            content.anchorMax = Vector2.one;
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;
            for (var index = content.childCount - 1; index >= 0; index--)
            {
                UnityEngine.Object.DestroyImmediate(content.GetChild(index).gameObject);
            }

            Box(content, "TopRule", 0, 0, PanelWidth, 2, Gold);
            var title = Label(content, "Title", 14, 12, 132, 20, 15, "行动顺序");
            title.color = Gold;
            panel.TimelineClock = Label(content, "CurrentAT", 136, 11, 100, 22, 17, "AT  0000");
            panel.TimelineClock.alignment = TextAnchor.MiddleRight;
            var subtitle = Label(content, "Subtitle", 14, 34, 222, 18, 11, "ACTION ORDER   /   距离行动的 AT");
            subtitle.color = new Color(0.48f, 0.61f, 0.73f);
            var track = (RectTransform)Box(content, "Track", 22, 64, 1, 542,
                new Color(0.32f, 0.44f, 0.56f, 0.55f)).transform;
            track.anchorMin = Vector2.zero;
            track.anchorMax = new Vector2(0, 1);
            track.sizeDelta = new Vector2(1, -100);
            panel.TimelineRows = new BattleDemoPanel.TimelineRow[BattleDemoPanel.TimelineCapacity];
            for (var index = 0; index < panel.TimelineRows.Length; index++)
            {
                panel.TimelineRows[index] = CreateRow(content, index);
            }

            panel.TimelineEmpty = Label(content, "Empty", 24, 90, 206, 38, 17, "等待下一次行动");
            panel.TimelineEmpty.gameObject.SetActive(false);
            var bottomRule = (RectTransform)Box(content, "BottomRule", 12, 608, 228, 1,
                new Color(0.4f, 0.5f, 0.6f, 0.28f)).transform;
            bottomRule.anchorMin = Vector2.zero;
            bottomRule.anchorMax = Vector2.zero;
            bottomRule.anchoredPosition = new Vector2(12, 32);
            var footer = Label(content, "Legend", 14, 616, 224, 16, 11, "◆ 当前行动   ·   蓝 / 我方   红 / 敌方");
            footer.rectTransform.anchorMin = Vector2.zero;
            footer.rectTransform.anchorMax = Vector2.zero;
            footer.rectTransform.anchoredPosition = new Vector2(14, 24);
            footer.color = new Color(0.56f, 0.66f, 0.76f);
        }

        private static BattleDemoPanel.TimelineRow CreateRow(RectTransform parent, int index)
        {
            var root = Rect(parent, "Entry_" + index.ToString("D2"), 10,
                62 + index * BattleDemoPanel.TimelineRowHeight, 232, 56);
            var background = root.gameObject.AddComponent<Image>();
            background.color = new Color(0.045f, 0.075f, 0.115f, 0.92f);
            background.raycastTarget = false;
            var accent = Box(root, "TeamRail", 0, 0, 3, 56, Gold);
            var order = Label(root, "Order", 5, 18, 22, 22, 12, index.ToString("D2"));
            order.alignment = TextAnchor.MiddleCenter;
            Box(root, "PortraitFrame", 28, 3, 50, 50, new Color(0.24f, 0.35f, 0.47f));
            var portraitBackground = Box(root, "PortraitBackground", 29, 4, 48, 48,
                new Color(0.08f, 0.13f, 0.2f));
            portraitBackground.gameObject.AddComponent<RectMask2D>();
            var portrait = Box((RectTransform)portraitBackground.transform, "Portrait", 0, 0, 48, 48, Color.white);
            portrait.preserveAspect = true;
            var name = Label(root, "ActorName", 86, 3, 141, 20, 16, "角色");
            var time = Label(root, "Time", 86, 23, 141, 17, 13, "+0 AT / 0");
            var state = Label(root, "State", 86, 40, 141, 14, 10, "行动就绪");
            return new BattleDemoPanel.TimelineRow
            {
                Root = root.gameObject,
                Background = background,
                Accent = accent,
                Portrait = portrait,
                Order = order,
                Name = name,
                Time = time,
                State = state
            };
        }

        /// <summary>独立预览场景渲染上半身，避免截图时读取或改变正在编辑的场景。</summary>
        private static void RenderPortrait(GameObject prefab, string path)
        {
            Directory.CreateDirectory(PortraitDirectory);
            var scene = EditorSceneManager.NewPreviewScene();
            var target = RenderTexture.GetTemporary(PortraitPixels, PortraitPixels, 24, RenderTextureFormat.ARGB32);
            var previousTarget = RenderTexture.active;
            Texture2D pixels = null;
            try
            {
                var actor = UnityEngine.Object.Instantiate(prefab);
                SceneManager.MoveGameObjectToScene(actor, scene);
                actor.transform.position = Vector3.zero;
                actor.transform.rotation = Quaternion.identity;
                var view = actor.GetComponent<SpineCharacterView>();
                view.Play(CharacterMotion.Idle);
                view.AdvanceAnimation(0.2f);
                var bounds = FaceBounds(view);

                var cameraRoot = new GameObject("ATPortraitCamera", typeof(Camera));
                SceneManager.MoveGameObjectToScene(cameraRoot, scene);
                var camera = cameraRoot.GetComponent<Camera>();
                camera.scene = scene;
                camera.orthographic = true;
                camera.orthographicSize = Mathf.Max(bounds.size.x, bounds.size.y) * 0.66f;
                camera.aspect = 1;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.035f, 0.065f, 0.11f, 1);
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = 30;
                camera.transform.position = new Vector3(bounds.center.x, bounds.center.y + bounds.size.y * 0.08f, -10);
                camera.transform.rotation = Quaternion.identity;
                var request = new RenderPipeline.StandardRequest
                {
                    destination = target
                };
                if (!RenderPipeline.SupportsRenderRequest(camera, request))
                {
                    throw new InvalidOperationException("当前渲染管线不支持 AT 头像离屏渲染。");
                }

                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                pixels = new Texture2D(PortraitPixels, PortraitPixels, TextureFormat.RGBA32, false);
                pixels.ReadPixels(new Rect(0, 0, PortraitPixels, PortraitPixels), 0, 0);
                pixels.Apply();
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previousTarget;
                if (pixels)
                {
                    UnityEngine.Object.DestroyImmediate(pixels);
                }

                RenderTexture.ReleaseTemporary(target);
                EditorSceneManager.ClosePreviewScene(scene);
            }

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }

        private static Bounds FaceBounds(SpineCharacterView view)
        {
            Bounds? bounds = null;
            foreach (var slot in view.Animation.Skeleton.Slots)
            {
                var boneName = slot.Bone.Data.Name;
                if (boneName != "face" && boneName != "hairF" && boneName != "hairSideF" && boneName != "hairSideB")
                {
                    continue;
                }

                if (slot.Attachment is Spine.IHasRendererObject textured
                    && textured.RendererObject is Spine.AtlasRegion atlasRegion
                    && (atlasRegion.width <= 1 || atlasRegion.height <= 1))
                {
                    continue;
                }

                float[] positions;
                if (slot.Attachment is Spine.RegionAttachment region)
                {
                    positions = new float[8];
                    region.ComputeWorldVertices(slot.Bone, positions, 0);
                }
                else if (slot.Attachment is Spine.MeshAttachment mesh)
                {
                    positions = new float[mesh.WorldVerticesLength];
                    mesh.ComputeWorldVertices(slot, positions);
                }
                else
                {
                    continue;
                }

                for (var index = 0; index < positions.Length; index += 2)
                {
                    var point = view.Animation.transform.TransformPoint(new Vector3(positions[index], positions[index + 1], 0));
                    var expanded = bounds ?? new Bounds(point, Vector3.zero);
                    expanded.Encapsulate(point);
                    bounds = expanded;
                }
            }

            return bounds ?? throw new InvalidOperationException(view.name + " 没有可用于头像取景的面部附件。");
        }

        private static RectTransform Rect(Transform parent, string name, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0, 1);
            rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        private static Image Box(Transform parent, string name, float x, float y, float width, float height, Color color)
        {
            var image = Rect(parent, name, x, y, width, height).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static Text Label(Transform parent, string name, float x, float y, float width, float height,
            int fontSize, string caption)
        {
            var text = Rect(parent, name, x, y, width, height).gameObject.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = fontSize;
            text.color = new Color(0.9f, 0.94f, 1f);
            text.text = caption;
            text.alignment = TextAnchor.MiddleLeft;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false;
            return text;
        }
    }
}
