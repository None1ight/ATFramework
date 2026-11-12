using System;
using System.IO;
using System.Linq;
using ATFramework.Unity.Battle.Demo;
using ATFramework.Battle;
using ATFramework.Presentation;
using ATFramework.Unity.Battle.UI;
using ATFramework.Editor.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ATFramework.Editor.Battle
{
    /// <summary>可玩样例的场景与界面 writer；森林美术复用共享生成器，玩法配置保留调校值。</summary>
    public static class BattleDemoAssets
    {
        public const string ScenePath = "Assets/BasePack/Scene/ATBattleDemo.unity";
        public const string ConfigurationPath = "Assets/Load/Configs/Battle/ATBattleDemo.asset";
        public const string PanelPath = "Assets/Load/Prefabs/Battle/BattleDemoPanel.prefab";
        public const string MaterialDirectory = "Assets/Load/Configs/Battle/Materials";
        private const string MoveCaption = "M 站位", AttackCaption = "普攻 J / Enter", DefendCaption = "防御 Q · 结束",
            WaitCaption = "待机 R · 结束", ConfirmCaption = "施放 J / Enter";

        [MenuItem("ATFramework/Battle/Create Or Update Demo")]
        public static void CreateOrUpdate()
        {
            if (!CanWriteDemoAssets()) return;
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigurationPath));
            Directory.CreateDirectory(Path.GetDirectoryName(PanelPath));
            Directory.CreateDirectory(MaterialDirectory);
            AssetDatabase.Refresh();
            var configuration = AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>(ConfigurationPath);
            if (!configuration)
            {
                configuration = ScriptableObject.CreateInstance<BattleDemoConfiguration>();
                AssetDatabase.CreateAsset(configuration, ConfigurationPath);
            }
            configuration.ActorPrefabs = new[] { Character("109731"), Character("100261"), Character("100361"), Character("109831") };
            var panelPrefab = WritePanel();
            // 旧资源没有显式 AI 策略字段；只在首次迁移时补回样例 E02 的既定策略。
            // 版本升级后重跑 writer 不覆盖设计者的策略调参。
            if (configuration.SchemaVersion < BattleDemoConfiguration.CurrentSchemaVersion)
            {
                var rangedEnemy = configuration.Actors?.FirstOrDefault(actor => actor != null && actor.ActorId == 4);
                if (rangedEnemy != null) rangedEnemy.AiStrategy = BattleAiStrategy.StationaryFirst;
                configuration.SchemaVersion = BattleDemoConfiguration.CurrentSchemaVersion;
            }
            // 重跑 writer 保留玩法调参，只更新稳定资源绑定。
            configuration.PanelPrefab = panelPrefab;
            // Explicit material references make their shaders and used variants dependencies of the Player scene.
            configuration.MarkerMaterial = WriteMaterial("BattleMarkers", "Universal Render Pipeline/Particles/Unlit");
            ConfigureMarkerMaterial(configuration.MarkerMaterial);
            configuration.SurfaceMaterial = WriteMaterial("BattleSurface", "Universal Render Pipeline/Lit");
            EditorUtility.SetDirty(configuration);
            ForestClearingArtAssets.Build();
            WriteScene(configuration);
            AssetDatabase.SaveAssets();
            Debug.Log("[ATBattle] Demo writer complete: " + ScenePath);
        }

        private static Material WriteMaterial(string name, string shaderName)
        {
            var shader = Shader.Find(shaderName);
            if (!shader) throw new InvalidOperationException("Demo writer 找不到着色器 " + shaderName);
            var path = MaterialDirectory + "/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material)
            { material = new Material(shader) { name = name, color = Color.white }; AssetDatabase.CreateAsset(material, path); }
            else if (material.shader != shader) material.shader = shader;
            EditorUtility.SetDirty(material);
            return material;
        }

        [MenuItem("ATFramework/Battle/Update Forest Scene Art Only")]
        public static void UpdateForestSceneArtOnly()
        {
            if (!CanWriteDemoAssets()) return;
            var configuration = AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>(ConfigurationPath);
            if (!configuration) throw new InvalidOperationException("请先生成可玩 Demo 的配置和界面。");
            ForestClearingArtAssets.Build();
            WriteScene(configuration);
            AssetDatabase.SaveAssets();
            Debug.Log("[ATBattle] Forest scene art updated; gameplay configuration and UI prefab preserved.");
        }

        private static bool CanWriteDemoAssets()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请退出 Play 后更新 Demo 资源。");
            // 在任何资产写入之前处理未保存场景；取消时保留当前编辑器状态和资源。
            return UnityEngine.Application.isBatchMode || EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
        }

        private static void ConfigureMarkerMaterial(Material material)
        {
            // Multiply mesh/LineRenderer vertex colour with the white material tint, using an opaque two-sided pass.
            material.SetFloat("_ColorMode", 0); material.SetFloat("_Surface", 0); material.SetFloat("_Blend", 0);
            material.SetFloat("_AlphaClip", 0); material.SetFloat("_ZWrite", 1); material.SetFloat("_Cull", 0);
            material.SetFloat("_SrcBlend", 1); material.SetFloat("_DstBlend", 0);
            material.SetFloat("_SrcBlendAlpha", 1); material.SetFloat("_DstBlendAlpha", 0);
            material.SetOverrideTag("RenderType", "Opaque"); material.renderQueue = 2000;
            foreach (var keyword in new[] { "_SURFACE_TYPE_TRANSPARENT", "_ALPHATEST_ON", "_ALPHAPREMULTIPLY_ON", "_ALPHAMODULATE_ON",
                "_COLOROVERLAY_ON", "_COLORCOLOR_ON", "_COLORADDSUBDIFF_ON", "_SOFTPARTICLES_ON", "_FADING_ON", "_DISTORTION_ON", "_FLIPBOOKBLENDING_ON" })
                material.DisableKeyword(keyword);
            EditorUtility.SetDirty(material);
        }

        [MenuItem("ATFramework/Battle/Open Demo")]
        public static void OpenDemo()
        { if (!File.Exists(ScenePath)) CreateOrUpdate(); EditorSceneManager.OpenScene(ScenePath); }

        private static GameObject Character(string id)
        {
            var found = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Load/Characters/PrincessConnect" })
                .Select(guid => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(prefab => prefab && prefab.GetComponent<SpineCharacterView>() && prefab.GetComponent<SpineCharacterView>().Profile &&
                    prefab.GetComponent<SpineCharacterView>().Profile.CharacterId == id).ToArray();
            if (found.Length != 1) throw new InvalidOperationException("Demo 需要唯一 Spine 角色 " + id + "，实际 " + found.Length);
            return found[0];
        }

        private static void WriteScene(BattleDemoConfiguration configuration)
        {
            var previous = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var batchInitialScene = UnityEngine.Application.isBatchMode && string.IsNullOrEmpty(previous.path);
            if (!batchInitialScene)
            {
                for (var index = 0; index < UnityEngine.SceneManagement.SceneManager.sceneCount; index++)
                    if (string.IsNullOrEmpty(UnityEngine.SceneManagement.SceneManager.GetSceneAt(index).path))
                        throw new InvalidOperationException("请先保存未命名场景，再生成独立 Demo；writer 不会关闭或丢弃未保存场景。");
            }
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, batchInitialScene ? NewSceneMode.Single : NewSceneMode.Additive);
            try
            {
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
                var visualSettings = AssetDatabase.LoadAssetAtPath<ExplorationVisualSettings>(
                    ForestEnvironmentAssets.Root + "/Rendering/ForestExplorationVisualSettings.asset");
                visualSettings.ValidateOrThrow();
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = visualSettings.AmbientLightColor;
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogColor = visualSettings.FogColor;
                RenderSettings.fogStartDistance = visualSettings.FogStartDistanceMeters;
                RenderSettings.fogEndDistance = visualSettings.FogEndDistanceMeters;
                var camera = new GameObject("ATBattleDemo.Camera").AddComponent<Camera>();
                camera.tag = "MainCamera";
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = visualSettings.FogColor;
                camera.nearClipPlane = 0.1f; camera.farClipPlane = 150;
                camera.gameObject.AddComponent<AudioListener>();
                var rig = camera.gameObject.AddComponent<BattleDemoCameraRig>();
                rig.SetVisualSettings(visualSettings);
                var cameraData = camera.gameObject.AddComponent<UniversalAdditionalCameraData>();
                cameraData.SetRenderer(ForestEnvironmentAssets.ConfigureRenderer());
                cameraData.renderPostProcessing = true;
                cameraData.requiresDepthTexture = true;
                var volume = ForestEnvironmentAssets.CreateForestDepthOfFieldVolume(visualSettings);
                camera.fieldOfView = rig.VerticalFieldOfView;
                camera.transform.rotation = Quaternion.Euler(rig.Pitch, 0, 0);
                camera.transform.position = new Vector3(-8, 0.65f, 1.1f) - camera.transform.forward * rig.Distance;
                var light = new GameObject("ATBattleDemo.Light").AddComponent<Light>();
                light.type = LightType.Directional; light.intensity = visualSettings.SunlightIntensity;
                light.color = visualSettings.SunlightColor;
                light.shadows = LightShadows.Soft;
                light.transform.rotation = Quaternion.Euler(visualSettings.SunlightEulerDegrees);
                var controller = new GameObject("ATBattleDemo.Controller").AddComponent<BattleDemoController>();
                controller.Configure(configuration, camera);
                var art = controller.gameObject.AddComponent<ForestScenePresentation>();
                art.SceneryPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ForestClearingArtAssets.SceneryPath);
                art.RockPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ForestClearingArtAssets.RockPath);
                art.InvestigationSignPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ForestClearingArtAssets.SignPath);
                art.VisualSettings = visualSettings;
                art.DepthOfFieldVolume = volume;
                foreach (var prefab in configuration.ActorPrefabs)
                {
                    var reference = UnityEngine.Object.Instantiate(prefab);
                    try { ForestEnvironmentAssets.ConfigureCharacterLighting(reference.GetComponent<SpineCharacterView>(), visualSettings); }
                    finally { UnityEngine.Object.DestroyImmediate(reference); }
                }
                art.CharacterLitMaterials = configuration.ActorPrefabs.Select(prefab => prefab.GetComponent<SpineCharacterView>().Profile)
                    .Select(profile => AssetDatabase.LoadAssetAtPath<Material>(ForestEnvironmentAssets.Root + "/Rendering/" +
                        profile.DisplayName + "_" + profile.CharacterId + "_SceneLit.mat")).ToArray();
                BattleDemoRegionAssets.BindExistingForest(scene);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            finally
            {
                if (previous.IsValid() && previous.isLoaded) UnityEngine.SceneManagement.SceneManager.SetActiveScene(previous);
                if (!batchInitialScene) EditorSceneManager.CloseScene(scene, true);
            }
        }

        [MenuItem("ATFramework/Battle/Update Demo Panel Only")]
        public static void UpdatePanelOnly()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("请退出 Play 后更新交互面板。");
            // 文案更新保留既有节点及组件 fileID，避免重建 Prefab 产生无关绑定差异。
            var root = PrefabUtility.LoadPrefabContents(PanelPath);
            try
            {
                var panel = root.GetComponent<BattleDemoPanel>();
                panel.MoveButton.GetComponentInChildren<Text>(true).text = MoveCaption;
                panel.AttackButton.GetComponentInChildren<Text>(true).text = AttackCaption;
                panel.DefendButton.GetComponentInChildren<Text>(true).text = DefendCaption;
                panel.WaitButton.GetComponentInChildren<Text>(true).text = WaitCaption;
                panel.ConfirmButton.GetComponentInChildren<Text>(true).text = ConfirmCaption;
                ConfigureInteractionPanel(panel);
                BattleDemoTimelineAssets.Configure(panel);
                ConfigureActorHealthFills(panel);
                PrefabUtility.SaveAsPrefabAsset(root, PanelPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            var config = AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>(ConfigurationPath);
            if (config) { EditorUtility.SetDirty(config); AssetDatabase.SaveAssetIfDirty(config); }
        }

        [MenuItem("ATFramework/Battle/Update Actor Health Bars Only")]
        public static void UpdateActorHealthBarsOnly()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("请退出 Play 后更新角色血条。");
            }

            var root = PrefabUtility.LoadPrefabContents(PanelPath);
            try
            {
                ConfigureActorHealthFills(root.GetComponent<BattleDemoPanel>());
                PrefabUtility.SaveAsPrefabAsset(root, PanelPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void ConfigureInteractionPanel(BattleDemoPanel panel)
        {
            var controls = (RectTransform)panel.BattleControls.transform;
            controls.anchorMin = new Vector2(0, 1); controls.anchorMax = Vector2.one;
            controls.sizeDelta = new Vector2(0, 210);
            panel.MoveButton.gameObject.SetActive(false);
            void Place(Button button, float x, float width)
            {
                var rect = (RectTransform)button.transform;
                rect.anchoredPosition = new Vector2(x, 0); rect.sizeDelta = new Vector2(width, 54);
                var caption = button.GetComponentInChildren<Text>(true);
                ((RectTransform)caption.transform).sizeDelta = new Vector2(width - 16, 46);
            }
            Place(panel.AttackButton, 20, 260); Place(panel.MagicButton, 300, 220);
            Place(panel.DefendButton, 540, 260); Place(panel.WaitButton, 820, 260);
            panel.MagicButton.GetComponentInChildren<Text>(true).text = "魔法 G";
            panel.ConfirmButton.gameObject.SetActive(false); panel.CancelButton.gameObject.SetActive(false);
            var detail = (RectTransform)panel.Detail.transform; detail.sizeDelta = new Vector2(1810, 135);
            panel.Detail.fontSize = 22;
            if (!panel.MagicListArea)
            {
                panel.MagicListArea = Box(panel.BattleControls.transform, "MagicList", 20, 0, 1160, 66, new Color(0.06f, 0.085f, 0.12f, 1));
                panel.FireballButton = Button(panel.MagicListArea.transform, "Fireball", "▶ 火球 · 选择", 0, 0, 270);
                panel.MagicListText = Text(panel.MagicListArea.transform, "MagicResources", 290, 6, 840, 54, 24);
            }
            void Right(Button button, float inset)
            {
                var rect = (RectTransform)button.transform;
                rect.anchorMin = rect.anchorMax = Vector2.one; rect.anchoredPosition = new Vector2(-inset, 0);
            }
            Right(panel.ConfirmButton, 360); Right(panel.CancelButton, 610);
            var listRect = (RectTransform)panel.MagicListArea.transform;
            listRect.anchorMin = new Vector2(0, 1); listRect.anchorMax = Vector2.one;
            listRect.sizeDelta = new Vector2(-650, 66);
            var resources = (RectTransform)panel.MagicListText.transform;
            resources.anchorMin = new Vector2(0, 1); resources.anchorMax = Vector2.one;
            resources.sizeDelta = new Vector2(-300, 54);
            detail.anchorMin = new Vector2(0, 1); detail.anchorMax = Vector2.one;
            detail.sizeDelta = new Vector2(-40, 135);
            panel.MagicListArea.SetActive(false);
        }

        private static GameObject WritePanel()
        {
            var root = new GameObject("BattleDemoPanel", typeof(RectTransform));
            try
            {
                var panel = root.AddComponent<BattleDemoPanel>();
                var rootRect = (RectTransform)root.transform;
                rootRect.sizeDelta = new Vector2(1920, 1080);
                panel.Header = Text(root.transform, "ModeHeader", 24, 20, 1750, 46, 32);
                panel.Hint = Text(root.transform, "InputHint", 24, 76, 1770, 60, 24);
                panel.TimelineArea = Box(root.transform, "ATTimelineArea", 24, 150, 250, 600, new Color(0.06f, 0.085f, 0.12f, 0.94f));
                panel.Timeline = Text(panel.TimelineArea.transform, "ATTimelineText", 18, 18, 220, 570, 25);
                panel.EventLog = Text(root.transform, "DebugEventLog", 1110, 150, 770, 240, 20);

                var bottom = Box(root.transform, "BottomHud", 0, 0, 0, 240, new Color(0.06f, 0.085f, 0.12f, 0.96f));
                var bottomRect = (RectTransform)bottom.transform;
                panel.BottomHud = bottomRect;
                bottomRect.anchorMin = Vector2.zero; bottomRect.anchorMax = Vector2.right;
                bottomRect.pivot = new Vector2(0.5f, 0); bottomRect.anchoredPosition = new Vector2(0, 16); bottomRect.sizeDelta = new Vector2(-40, 240);
                panel.Party = Text(bottom.transform, "PartyResources", 20, 14, 1810, 42, 26);
                panel.BattleControls = Rect(bottom.transform, "BattleControls", 0, 62, 1860, 170).gameObject;
                panel.MoveButton = Button(panel.BattleControls.transform, "Move", MoveCaption, 20, 0, 180);
                panel.AttackButton = Button(panel.BattleControls.transform, "Attack", AttackCaption, 214, 0, 180);
                panel.MagicButton = Button(panel.BattleControls.transform, "Magic", "G 火球", 408, 0, 180);
                panel.DefendButton = Button(panel.BattleControls.transform, "Defend", DefendCaption, 602, 0, 180);
                panel.WaitButton = Button(panel.BattleControls.transform, "Wait", WaitCaption, 796, 0, 180);
                panel.CancelButton = Button(panel.BattleControls.transform, "Cancel", "取消 / 返回", 1240, 0, 230);
                panel.ConfirmButton = Button(panel.BattleControls.transform, "Confirm", ConfirmCaption, 1490, 0, 340);
                panel.Detail = Text(panel.BattleControls.transform, "ActionPreview", 20, 70, 1810, 95, 24);

                panel.ActorLabels = new Text[4];
                panel.ActorHealthFills = new Image[4];
                for (var index = 0; index < 4; index++)
                {
                    var anchor = Rect(root.transform, "ActorLabel_" + (index + 1), 0, 0,
                        BattleDemoPanel.ActorLabelWidth, BattleDemoPanel.ActorLabelHeight);
                    var label = Text(anchor, "NameAndHp", 0, 0, 0, 0, 14);
                    panel.ActorLabels[index] = label;
                    var back = Box(anchor, "HpBackground", 0, 0, 0, 0, Color.clear, false);
                    var fill = Box(back.transform, "HpFill", 0, 0, 0, 0, Color.white, false).GetComponent<Image>();
                    panel.ActorHealthFills[index] = fill;
                }
                ConfigureActorHealthFills(panel);

                panel.Modal = Box(root.transform, "ModalBlocker", 0, 0, 1920, 1080, new Color(0, 0, 0, 0.74f));
                var modalRect = (RectTransform)panel.Modal.transform;
                modalRect.anchorMin = Vector2.zero; modalRect.anchorMax = Vector2.one; modalRect.offsetMin = modalRect.offsetMax = Vector2.zero;
                var dialog = Box(panel.Modal.transform, "Dialog", 0, 0, 1120, 420, new Color(0.1f, 0.13f, 0.18f));
                var dialogRect = (RectTransform)dialog.transform;
                dialogRect.anchorMin = dialogRect.anchorMax = new Vector2(0.5f, 0.5f); dialogRect.pivot = new Vector2(0.5f, 0.5f); dialogRect.anchoredPosition = Vector2.zero;
                panel.ModalTitle = Text(dialog.transform, "Title", 30, 24, 1060, 60, 36);
                panel.ModalBody = Text(dialog.transform, "Body", 30, 108, 1060, 155, 26);
                panel.ContinueButton = Button(dialog.transform, "Continue", "继续探索", 30, 316, 240);
                panel.RetryButton = Button(dialog.transform, "Retry", "重试本场", 30, 316, 240);
                panel.RestartButton = Button(dialog.transform, "Restart", "重新开始 Demo", 300, 316, 340);
                panel.ModalCloseButton = Button(dialog.transform, "Close", "返回 / 关闭", 800, 316, 280);
                panel.Modal.SetActive(false);
                ConfigureInteractionPanel(panel);
                BattleDemoTimelineAssets.Configure(panel);
                return PrefabUtility.SaveAsPrefabAsset(root, PanelPath);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static RectTransform Rect(Transform parent, string name, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false); rect.anchorMin = rect.anchorMax = new Vector2(0, 1); rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(width, height); return rect;
        }

        /// <summary>UGUI 的 Filled 网格依赖 Sprite；无图源时会退回整块矩形，忽略 fillAmount。</summary>
        private static void ConfigureActorHealthFills(BattleDemoPanel panel)
        {
            var configuration = AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>(ConfigurationPath);
            if (!panel || !configuration || panel.ActorLabels.Length != panel.ActorHealthFills.Length)
            {
                throw new InvalidOperationException("角色血条缺少 Demo 配置或配对的序列化绑定。");
            }

            var sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            if (!sprite)
            {
                throw new InvalidOperationException("角色血条缺少 Unity 内置 UI Sprite。");
            }

            panel.ActorHealthTexts = new Text[panel.ActorLabels.Length];
            panel.ActorStateLabels = new Text[panel.ActorLabels.Length];
            for (var index = 0; index < panel.ActorLabels.Length; index++)
            {
                var label = panel.ActorLabels[index];
                var fill = panel.ActorHealthFills[index];
                if (!label || !fill)
                {
                    throw new InvalidOperationException("角色血条绑定为空，位置 " + index);
                }

                var tuning = configuration.Actors.Single(actor => actor.ActorId == index + 1);
                var tint = BattleDemoPanel.GetActorHealthTint(tuning.Team);
                var root = (RectTransform)label.transform.parent;
                root.sizeDelta = new Vector2(BattleDemoPanel.ActorLabelWidth, BattleDemoPanel.ActorLabelHeight);
                root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
                root.pivot = new Vector2(0.5f, 0);
                var frame = root.GetComponent<Image>();
                if (!frame)
                {
                    frame = root.gameObject.AddComponent<Image>();
                }

                var frameTint = Color.Lerp(new Color(0.16f, 0.24f, 0.32f), tint, 0.22f);
                frameTint.a = 0.52f;
                frame.color = frameTint;
                frame.sprite = sprite;
                frame.type = Image.Type.Sliced;
                frame.raycastTarget = false;
                var surface = ActorHealthImage(root, "HealthSurface", 1, 1, 162, 36,
                    new Color(0.018f, 0.035f, 0.065f, 0.64f));
                surface.sprite = sprite;
                surface.type = Image.Type.Sliced;
                surface.transform.SetAsFirstSibling();
                var accent = ActorHealthImage(root, "TeamAccent", 0, 8, 2, 12, tint);
                accent.transform.SetSiblingIndex(1);

                SetActorHealthRect(label.rectTransform, 8, 3, 94, 17);
                ConfigureActorHealthText(label, label.font, 14, TextAnchor.MiddleLeft,
                    new Color(0.9f, 0.94f, 1));
                var profile = configuration.ActorPrefabs[index].GetComponent<SpineCharacterView>().Profile;
                label.text = BattleDemoPanel.FormatActorDisplayName(tuning.DisplayName, profile.DisplayName);
                label.transform.SetSiblingIndex(2);

                var stateLabel = ActorHealthText(root, "ActorState", label.font, 104, 4, 52, 15, 10,
                    new Color(0.92f, 0.76f, 0.43f));
                stateLabel.text = "";
                stateLabel.transform.SetSiblingIndex(3);
                panel.ActorStateLabels[index] = stateLabel;

                var background = fill.transform.parent.GetComponent<Image>();
                SetActorHealthRect(background.rectTransform, 8, 26, 92, 6);
                background.color = new Color(0.22f, 0.32f, 0.42f);
                background.raycastTarget = false;
                background.transform.SetSiblingIndex(4);
                var track = ActorHealthImage(background.rectTransform, "HpTrack", 1, 1, 90, 4,
                    new Color(0.025f, 0.045f, 0.065f));
                track.transform.SetAsFirstSibling();
                SetActorHealthRect(fill.rectTransform, 1, 1, 90, 4);
                fill.sprite = sprite;
                fill.type = Image.Type.Filled;
                fill.fillMethod = Image.FillMethod.Horizontal;
                fill.fillOrigin = 0;
                fill.fillAmount = 1;
                fill.color = tint;
                fill.raycastTarget = false;
                fill.transform.SetAsLastSibling();

                var healthText = ActorHealthText(root, "HpValue", label.font, 104, 20, 52, 15, 11,
                    new Color(0.75f, 0.83f, 0.9f));
                healthText.text = tuning.MaxHp + "/" + tuning.MaxHp;
                healthText.transform.SetSiblingIndex(5);
                panel.ActorHealthTexts[index] = healthText;
            }
        }

        private static Image ActorHealthImage(RectTransform parent, string name, float x, float y,
            float width, float height, Color color)
        {
            var child = parent.Find(name);
            var rect = child ? (RectTransform)child : Rect(parent, name, x, y, width, height);
            var image = rect.GetComponent<Image>();
            if (!image)
            {
                image = rect.gameObject.AddComponent<Image>();
            }

            SetActorHealthRect(rect, x, y, width, height);
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static Text ActorHealthText(RectTransform parent, string name, Font font, float x, float y,
            float width, float height, int fontSize, Color color)
        {
            var child = parent.Find(name);
            var text = child ? child.GetComponent<Text>() : Text(parent, name, x, y, width, height, fontSize);
            SetActorHealthRect(text.rectTransform, x, y, width, height);
            ConfigureActorHealthText(text, font, fontSize, TextAnchor.MiddleRight, color);
            return text;
        }

        private static void ConfigureActorHealthText(Text text, Font font, int fontSize,
            TextAnchor alignment, Color color)
        {
            text.font = font;
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = color;
            text.resizeTextForBestFit = false;
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false;
        }

        private static void SetActorHealthRect(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static GameObject Box(Transform parent, string name, float x, float y, float width, float height, Color color, bool block = true)
        { var rect = Rect(parent, name, x, y, width, height); var image = rect.gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = block; return rect.gameObject; }
        private static Text Text(Transform parent, string name, float x, float y, float width, float height, int fontSize)
        {
            var text = Rect(parent, name, x, y, width, height).gameObject.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); text.fontSize = fontSize; text.color = new Color(0.9f, 0.94f, 1);
            text.alignment = TextAnchor.UpperLeft; text.horizontalOverflow = HorizontalWrapMode.Wrap; text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false; return text;
        }
        private static Button Button(Transform parent, string name, string caption, float x, float y, float width)
        {
            var box = Box(parent, name, x, y, width, 54, new Color(0.15f, 0.19f, 0.25f));
            var button = box.AddComponent<Button>(); var text = Text(box.transform, "Caption", 8, 4, width - 16, 46, 25);
            text.text = caption; text.alignment = TextAnchor.MiddleCenter; button.targetGraphic = box.GetComponent<Image>();
            button.navigation = new Navigation { mode = Navigation.Mode.None }; return button;
        }
    }
}
