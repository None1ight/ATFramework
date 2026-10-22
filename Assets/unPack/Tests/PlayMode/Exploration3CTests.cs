using System.Collections;
using ATFramework.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using System.IO;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace ATFramework.Tests
{
    public sealed class Exploration3CTests
    {
        private PlanarExplorationController controller;
        private ExplorationCameraRig rig;
        private Camera camera;

        [UnitySetUp]
        public IEnumerator LoadPreview()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/unPack/Scene/ForestEnvironmentPreview.unity", new LoadSceneParameters(LoadSceneMode.Single));
            controller = Object.FindAnyObjectByType<PlanarExplorationController>();
            Assert.That(controller, Is.Not.Null);
            controller.AcceptKeyboardInput = false;
            rig = Object.FindAnyObjectByType<ExplorationCameraRig>();
            camera = rig.GetComponent<Camera>();
            rig.enabled = false;
            var readyDeadline = Time.realtimeSinceStartup + 10;
            while (controller.GetComponent<SpineCharacterView>().Animation.Skeleton == null && Time.realtimeSinceStartup < readyDeadline)
                yield return null;
            Assert.That(controller.GetComponent<SpineCharacterView>().Animation.Skeleton, Is.Not.Null);
            foreach (var view in Object.FindObjectsByType<SpineCharacterView>()) view.Animation.LateUpdate();
            rig.SnapToTarget();
            Physics.SyncTransforms();
#else
            Assert.Ignore("3C 场景检查使用 Editor 场景加载入口。");
            yield break;
#endif
        }

        [Test]
        public void CameraIsLowPerspectiveAndLogicalRootsStandUpright()
        {
            Assert.That(camera.orthographic, Is.False);
            Assert.That(camera.fieldOfView, Is.EqualTo(25).Within(0.01));
            Assert.That(Vector3.Angle(camera.transform.forward, Vector3.forward), Is.EqualTo(22).Within(0.01));
            foreach (var view in Object.FindObjectsByType<SpineCharacterView>())
            {
                Assert.That(Vector3.Dot(view.transform.up, Vector3.up), Is.GreaterThan(0.9999f));
                var pivot = view.transform.Find("CharacterBillboardPivot");
                Assert.That(pivot, Is.Not.Null);
                Assert.That(pivot.localScale, Is.EqualTo(Vector3.one));
            }
            var foot = camera.WorldToViewportPoint(controller.transform.position);
            Assert.That(foot.x, Is.InRange(0.4f, 0.6f));
            Assert.That(foot.y, Is.InRange(0.28f, 0.48f));
        }

        [Test]
        public void CameraUsesAssignedVisualSettingsWithoutChangingDefaults()
        {
            var settings = ScriptableObject.CreateInstance<ExplorationVisualSettings>();
            var cameraObject = new GameObject("Visual settings camera verification");
            try
            {
                settings.CameraPitchDegrees = 31;
                settings.VerticalFieldOfViewDegrees = 30;
                settings.FollowDistanceMeters = 25;
                var configuredCamera = cameraObject.AddComponent<Camera>();
                var configuredRig = cameraObject.AddComponent<ExplorationCameraRig>();
                configuredRig.Configure(controller.transform, settings);
                Assert.That(configuredCamera.fieldOfView, Is.EqualTo(settings.VerticalFieldOfViewDegrees));
                Assert.That(configuredRig.Pitch, Is.EqualTo(settings.CameraPitchDegrees));
                var expectedFocus = controller.transform.position + settings.FramingOffsetMeters;
                Assert.That(Vector3.Distance(configuredCamera.transform.position, expectedFocus), Is.EqualTo(settings.FollowDistanceMeters).Within(0.001));
                Assert.That(camera.fieldOfView, Is.EqualTo(ExplorationVisualSettings.DefaultVerticalFieldOfViewDegrees));
            }
            finally
            {
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void InvalidVisualSettingsAreRejectedBeforeBindingCamera()
        {
            var settings = ScriptableObject.CreateInstance<ExplorationVisualSettings>();
            try
            {
                settings.FollowDistanceMeters = float.NaN;
                Assert.Throws<System.InvalidOperationException>(() => rig.Configure(controller.transform, settings));
                settings.FollowDistanceMeters = ExplorationVisualSettings.DefaultFollowDistanceMeters;
                settings.MaximumFocusXZ = settings.MinimumFocusXZ - Vector2.one;
                Assert.Throws<System.InvalidOperationException>(() => settings.ValidateOrThrow());
                settings.MaximumFocusXZ = ExplorationVisualSettings.DefaultMaximumFocusXZ;
                settings.FogEndDistanceMeters = settings.FogStartDistanceMeters;
                Assert.Throws<System.InvalidOperationException>(() => settings.ValidateOrThrow());
                Assert.That(camera.fieldOfView, Is.EqualTo(ExplorationVisualSettings.DefaultVerticalFieldOfViewDegrees));
            }
            finally { Object.DestroyImmediate(settings); }
        }

        [UnityTest]
        public IEnumerator DestroyingFocusReleasesItsRuntimeProfileAndKeepsSharedAsset()
        {
            var focus = camera.GetComponent<ExplorationDepthOfFieldFocus>();
            var volume = Object.FindAnyObjectByType<Volume>();
            var shared = volume.sharedProfile;
            focus.RefreshFocus();
            var instance = volume.profile;
            var component = instance.components[0];
            Object.Destroy(focus);
            yield return null;
            yield return null;
            Assert.That(instance == null, Is.True, "本组件创建的 Profile 必须释放。");
            Assert.That(component == null, Is.True, "Profile 中的克隆组件也必须释放。");
            Assert.That(volume.sharedProfile, Is.SameAs(shared));
            Assert.That(volume.HasInstantiatedProfile(), Is.False);
        }

        [Test]
        public void CharacterProjectionPreservesShapeAtCenterAndMapEdges()
        {
            var view = controller.GetComponent<SpineCharacterView>();
            var facing = view.GetComponent<SpineCameraBillboard>();
            var pivot = view.transform.Find("CharacterBillboardPivot");
            var visual = view.Animation.transform;
            var originalVisualScale = visual.localScale;
            foreach (var position in new[] { new Vector3(-3, 0, -1.2f), new Vector3(-10, 0, -6), new Vector3(10, 0, 6) })
            {
                ResetPosition(position);
                rig.SnapToTarget();
                // 重复刷新和左右翻面都不能累计缩放或改变碰撞根。
                foreach (var left in new[] { false, true, false })
                {
                    view.SetFacing(left);
                    facing.AlignToCamera();
                    facing.AlignToCamera();
                    Vector2 bottomLeft = camera.WorldToScreenPoint(pivot.TransformPoint(new Vector3(-0.5f, 0, 0)));
                    Vector2 bottomRight = camera.WorldToScreenPoint(pivot.TransformPoint(new Vector3(0.5f, 0, 0)));
                    Vector2 topLeft = camera.WorldToScreenPoint(pivot.TransformPoint(new Vector3(-0.5f, 1, 0)));
                    Vector2 topRight = camera.WorldToScreenPoint(pivot.TransformPoint(new Vector3(0.5f, 1, 0)));
                    var width = (bottomRight - bottomLeft).magnitude;
                    Assert.That((topRight - topLeft).magnitude / width, Is.EqualTo(1).Within(0.0001));
                    Assert.That((topLeft - bottomLeft).magnitude / width, Is.EqualTo(1).Within(0.0001));
                    Assert.That(Mathf.Abs((topLeft - bottomLeft).x) / width, Is.LessThan(0.0001));
                    Assert.That(Mathf.Abs((bottomRight - bottomLeft).y) / width, Is.LessThan(0.0001));
                    Assert.That(visual.localScale, Is.EqualTo(originalVisualScale));
                    Assert.That(view.transform.rotation, Is.EqualTo(Quaternion.identity));
                    Assert.That(view.transform.position.y, Is.InRange(-0.1f, 0.1f));
                }
            }
        }

        [Test]
        public void FocusUsesCameraDepthAtMapEdgeWithoutEditingSharedProfile()
        {
            var focus = camera.GetComponent<ExplorationDepthOfFieldFocus>();
            var volume = Object.FindAnyObjectByType<Volume>();
            Assert.That(focus, Is.Not.Null);
            Assert.That(volume.sharedProfile.TryGet<DepthOfField>(out var shared), Is.True);
            var original = shared.focusDistance.value;
            ResetPosition(new Vector3(11, 0, 7));
            rig.SnapToTarget();
            focus.RefreshFocus();
            Assert.That(volume.profile.TryGet<DepthOfField>(out var instance), Is.True);
            var expected = camera.WorldToViewportPoint(controller.transform.position).z;
            Assert.That(instance.focusDistance.value, Is.EqualTo(expected).Within(0.0001));
            Assert.That(Mathf.Abs(Vector3.Distance(camera.transform.position, controller.transform.position) - expected), Is.GreaterThan(0.1));
            Assert.That(shared.focusDistance.value, Is.EqualTo(original));
            Assert.That(instance.mode.value, Is.EqualTo(DepthOfFieldMode.Bokeh));
        }

        [UnityTest]
        public IEnumerator BokehChangesDistantSceneryWhileLeaderStaysReadable()
        {
            var volume = Object.FindAnyObjectByType<Volume>();
            volume.profile.TryGet<DepthOfField>(out var dof);
            var previous = dof.mode.value;
            Texture2D sharp = null, blurred = null;
            var animations = Object.FindObjectsByType<SpineCharacterView>();
            var speeds = new float[animations.Length];
            try
            {
                for (var i = 0; i < animations.Length; i++) { speeds[i] = animations[i].Animation.timeScale; animations[i].Animation.timeScale = 0; }
                camera.GetComponent<ExplorationDepthOfFieldFocus>().RefreshFocus();
                dof.mode.Override(DepthOfFieldMode.Off);
                yield return null;
                sharp = RenderCameraPixels();
                dof.mode.Override(DepthOfFieldMode.Bokeh);
                yield return null;
                blurred = RenderCameraPixels();
                var changed = ChangedPixels(sharp, blurred);
                Directory.CreateDirectory("work/3c");
                File.WriteAllBytes("work/3c/dof-off.png", sharp.EncodeToPNG());
                File.WriteAllBytes("work/3c/dof-on.png", blurred.EncodeToPNG());
                Assert.That(changed, Is.GreaterThan(100), "Bokeh 必须实际改变场景像素。");
                var first = sharp.GetPixels32();
                var second = blurred.GetPixels32();
                var foot = camera.WorldToViewportPoint(controller.transform.position);
                var x = Mathf.RoundToInt(foot.x * sharp.width);
                var y = Mathf.RoundToInt(foot.y * sharp.height);
                var error = 0f;
                var samples = 0;
                for (var row = y; row < y + 150; row++)
                    for (var col = x - 65; col < x + 65; col++)
                    {
                        var index = row * sharp.width + col;
                        error += Mathf.Abs(first[index].r - second[index].r) + Mathf.Abs(first[index].g - second[index].g) + Mathf.Abs(first[index].b - second[index].b);
                        samples += 3;
                    }
                Assert.That(error / samples, Is.LessThan(4), "领队附近平均色差应保持较低。");
                File.WriteAllText("work/3c/dof-pixel-check.txt", $"Changed pixels: {changed}\nLeader region mean channel difference: {error / samples}\n");
            }
            finally
            {
                dof.mode.Override(previous);
                for (var i = 0; i < animations.Length; i++) animations[i].Animation.timeScale = speeds[i];
                if (sharp) Object.DestroyImmediate(sharp);
                if (blurred) Object.DestroyImmediate(blurred);
            }
        }

        [Test]
        public void RenderedSpineRespondsToPointLightAndCastsGroundShadow()
        {
            var view = controller.GetComponent<SpineCharacterView>();
            var renderer = view.Animation.GetComponent<MeshRenderer>();
            Assert.That(renderer.sharedMaterial.shader.name, Is.EqualTo("Universal Render Pipeline/Spine/Sprite"));
            var additionalData = camera.GetComponent<UniversalAdditionalCameraData>();
            var originalPost = additionalData.renderPostProcessing;
            var originalMask = camera.cullingMask;
            var originalLayer = renderer.gameObject.layer;
            var originalShadow = renderer.shadowCastingMode;
            var lights = Object.FindObjectsByType<Light>();
            var enabledStates = new bool[lights.Length];
            var probe = new GameObject("Test point light").AddComponent<Light>();
            Texture2D unlit = null, lit = null, shadowOn = null, shadowOff = null;
            try
            {
                additionalData.renderPostProcessing = false;
                renderer.gameObject.layer = 31;
                camera.cullingMask = 1 << 31;
                for (var i = 0; i < lights.Length; i++) { enabledStates[i] = lights[i].enabled; lights[i].enabled = false; }
                probe.type = LightType.Point;
                probe.color = new Color(1, 0.25f, 0.1f);
                probe.intensity = 10;
                probe.range = 6;
                probe.transform.position = controller.transform.position + Vector3.up * 0.8f - camera.transform.forward * 1.5f;
                probe.enabled = false;
                unlit = RenderCameraPixels();
                probe.enabled = true;
                lit = RenderCameraPixels();
                Assert.That(ChangedPixels(unlit, lit), Is.GreaterThan(100), "点光源必须实际改变 Spine 像素。");

                probe.enabled = false;
                camera.cullingMask = originalMask;
                renderer.gameObject.layer = originalLayer;
                for (var i = 0; i < lights.Length; i++) lights[i].enabled = enabledStates[i];
                renderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                shadowOn = RenderCameraPixels();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                shadowOff = RenderCameraPixels();
                Assert.That(ChangedPixels(shadowOn, shadowOff), Is.GreaterThan(10), "只投影与不投影必须改变地面像素。");
                Directory.CreateDirectory("work/3c");
                File.WriteAllBytes("work/3c/point-light-on.png", lit.EncodeToPNG());
                File.WriteAllBytes("work/3c/point-light-off.png", unlit.EncodeToPNG());
                File.WriteAllBytes("work/3c/shadow-on.png", shadowOn.EncodeToPNG());
                File.WriteAllBytes("work/3c/shadow-off.png", shadowOff.EncodeToPNG());
                File.WriteAllText("work/3c/lighting-pixel-check.txt", $"Point light changed pixels: {ChangedPixels(unlit, lit)}\nGround shadow changed pixels: {ChangedPixels(shadowOn, shadowOff)}\n");
            }
            finally
            {
                additionalData.renderPostProcessing = originalPost;
                camera.cullingMask = originalMask;
                renderer.gameObject.layer = originalLayer;
                renderer.shadowCastingMode = originalShadow;
                for (var i = 0; i < lights.Length; i++) lights[i].enabled = enabledStates[i];
                Object.DestroyImmediate(probe.gameObject);
                foreach (var pixels in new[] { unlit, lit, shadowOn, shadowOff }) if (pixels) Object.DestroyImmediate(pixels);
            }
        }

        private static int ChangedPixels(Texture2D a, Texture2D b)
        {
            var first = a.GetPixels32();
            var second = b.GetPixels32();
            var count = 0;
            for (var i = 0; i < first.Length; i++)
                if (Mathf.Abs(first[i].r - second[i].r) + Mathf.Abs(first[i].g - second[i].g) + Mathf.Abs(first[i].b - second[i].b) > 12) count++;
            return count;
        }

        [Test]
        public void InputMappingNormalizesDiagonalAndMovementHonorsWalkRunSpeeds()
        {
            Assert.That(PlanarExplorationController.GroundDirection(camera, Vector2.up), Is.EqualTo(Vector3.forward));
            Assert.That(PlanarExplorationController.GroundDirection(camera, Vector2.right), Is.EqualTo(Vector3.right));
            Assert.That(PlanarExplorationController.GroundDirection(camera, Vector2.one).magnitude, Is.EqualTo(1).Within(0.0001));
            ResetPosition(new Vector3(-6, 0, -1));
            var start = controller.transform.position;
            for (var i = 0; i < 30; i++) controller.Move(Vector2.right, false, 1 / 60f);
            Assert.That(Vector3.ProjectOnPlane(controller.transform.position - start, Vector3.up).magnitude,
                Is.EqualTo(1.25f).Within(0.03));
            Assert.That(controller.GetComponent<SpineCharacterView>().Animation.AnimationName, Is.EqualTo("04_walk"));
            ResetPosition(new Vector3(-6, 0, -1));
            start = controller.transform.position;
            for (var i = 0; i < 30; i++) controller.Move(Vector2.one, true, 1 / 60f);
            Assert.That(Vector3.ProjectOnPlane(controller.transform.position - start, Vector3.up).magnitude,
                Is.EqualTo(2).Within(0.03));
            Assert.That(controller.GetComponent<SpineCharacterView>().Animation.AnimationName, Is.EqualTo("04_run"));
        }

        [Test]
        public void ControllerCannotCrossCentralWallOrMapEdgeAndDepthDoesNotFlipFacing()
        {
            ResetPosition(new Vector3(-1.5f, 0, 0));
            for (var i = 0; i < 60; i++) controller.Move(Vector2.right, true, 1 / 60f);
            Assert.That(controller.transform.position.x, Is.LessThan(-0.30f));
            var view = controller.GetComponent<SpineCharacterView>();
            controller.Move(Vector2.left, false, 1 / 60f);
            Assert.That(view.Animation.Skeleton.FlipX, Is.True);
            controller.Move(Vector2.up, false, 1 / 60f);
            Assert.That(view.Animation.Skeleton.FlipX, Is.True);
            ResetPosition(new Vector3(10.5f, 0, -2.8f));
            for (var i = 0; i < 90; i++) controller.Move(Vector2.right, true, 1 / 60f);
            Assert.That(controller.transform.position.x, Is.LessThanOrEqualTo(11.551f));
            Assert.That(controller.transform.position.y, Is.InRange(-0.1f, 0.1f));
        }

        [Test]
        public void FollowUsesDeadZoneAndLogicalRootWithoutFollowingAnimationOffsets()
        {
            var start = camera.transform.position;
            var rotation = camera.transform.rotation;
            controller.GetComponent<SpineCharacterView>().Animation.transform.localPosition += Vector3.right * 3;
            rig.Tick(1 / 60f);
            Assert.That(Vector3.Distance(camera.transform.position, start), Is.LessThan(0.001f));
            ResetPosition(controller.transform.position + Vector3.right * 0.2f);
            rig.Tick(1 / 60f);
            Assert.That(Vector3.Distance(camera.transform.position, start), Is.LessThan(0.001f));
            ResetPosition(new Vector3(3, 0, -1.2f));
            rig.Tick(1 / 60f);
            Assert.That(camera.transform.position.x, Is.GreaterThan(start.x));
            Assert.That(camera.transform.position.x, Is.LessThan(3));
            for (var i = 0; i < 120; i++) rig.Tick(1 / 60f);
            Assert.That(camera.transform.position.x, Is.InRange(2.25f, 2.5f));
            Assert.That(Quaternion.Angle(rotation, camera.transform.rotation), Is.LessThan(0.001f));
        }

        [UnityTest]
        public IEnumerator KeyboardRoutesWalkRunAndFocusLossThroughRuntimeUpdates()
        {
            var previousSettings = InputSystem.settings;
            // Input System 会销毁被替换的临时默认设置；资产设置保留原引用，临时设置保存副本。
#if UNITY_EDITOR
            var restoreSettings = UnityEditor.EditorUtility.IsPersistent(previousSettings) ? previousSettings : Object.Instantiate(previousSettings);
#else
            var restoreSettings = Object.Instantiate(previousSettings);
#endif
            var testSettings = Object.Instantiate(previousSettings);
            testSettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            testSettings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            InputSystem.settings = testSettings;
            var previousKeyboard = Keyboard.current;
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var previousCaptureDelta = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1 / 60f;
                controller.AcceptKeyboardInput = true;
                controller.SendMessage("OnApplicationFocus", true);
                rig.enabled = true;
                var start = controller.transform.position;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D));
                for (var i = 0; i < 3; i++) yield return null;
                Assert.That(controller.transform.position.x, Is.GreaterThan(start.x));
                Assert.That(controller.GetComponent<SpineCharacterView>().Animation.AnimationName, Is.EqualTo("04_walk"));
                for (var i = 0; i < 117; i++) yield return null;
                Assert.That(controller.transform.position.x, Is.InRange(-0.4f, -0.3f));
                CaptureRuntimeCamera("play-side.png");

                var depthStart = controller.transform.position.z;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.LeftShift));
                for (var i = 0; i < 60; i++) yield return null;
                Assert.That(controller.transform.position.z - depthStart, Is.InRange(3.8f, 4.1f));
                Assert.That(controller.GetComponent<SpineCharacterView>().Animation.AnimationName, Is.EqualTo("04_run"));
                CaptureRuntimeCamera("play-depth.png");

                controller.SendMessage("OnApplicationFocus", false);
                start = controller.transform.position;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D));
                for (var i = 0; i < 3; i++) yield return null;
                Assert.That(controller.transform.position, Is.EqualTo(start));
                Assert.That(controller.GetComponent<SpineCharacterView>().Animation.AnimationName, Is.EqualTo("04_idle"));
            }
            finally
            {
                controller.AcceptKeyboardInput = false;
                Time.captureDeltaTime = previousCaptureDelta;
                InputSystem.RemoveDevice(keyboard);
                if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
                InputSystem.settings = restoreSettings;
                if (testSettings) Object.DestroyImmediate(testSettings);
            }
        }

        private void CaptureRuntimeCamera(string filename)
        {
            var pixels = RenderCameraPixels();
            try
            {
                Directory.CreateDirectory("work/3c");
                File.WriteAllBytes("work/3c/" + filename, pixels.EncodeToPNG());
            }
            finally { Object.DestroyImmediate(pixels); }
        }

        private Texture2D RenderCameraPixels()
        {
            var target = RenderTexture.GetTemporary(1440, 900, 24);
            var previous = RenderTexture.active;
            Texture2D pixels = null;
            try
            {
                var request = new RenderPipeline.StandardRequest { destination = target };
                Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                pixels.Apply();
                return pixels;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        private void ResetPosition(Vector3 position)
        {
            var body = controller.GetComponent<CharacterController>();
            body.enabled = false;
            controller.transform.position = position;
            body.enabled = true;
            Physics.SyncTransforms();
        }
    }
}
