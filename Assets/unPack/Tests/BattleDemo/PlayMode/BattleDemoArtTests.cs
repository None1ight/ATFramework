#if UNITY_EDITOR
using System.Collections;
using System.IO;
using ATFramework.Unity.Battle.Demo;
using ATFramework.Presentation;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoArtTests
    {
        private const int CaptureWidthPixels = 1600;
        private const int CaptureHeightPixels = 1000;

        [UnityTest]
        public IEnumerator CaptureExplorationAndInPlaceBattle()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/BasePack/Scene/ATBattleDemo.unity", new LoadSceneParameters(LoadSceneMode.Single));
            BattleDemoController demo = null;
            var deadline = Time.realtimeSinceStartup + 20;
            while (Time.realtimeSinceStartup < deadline && (!(demo = Object.FindAnyObjectByType<BattleDemoController>()) || !demo.GameplayReady)) yield return null;
            Assert.That(demo && demo.GameplayReady, Is.True);
            var art = demo.GetComponent<ForestScenePresentation>();
            Assert.That(art, Is.Not.Null);
            var scenery = GameObject.Find("ForestClearingScenery");
            Assert.That(scenery, Is.Not.Null);
            Assert.That(scenery.GetComponentsInChildren<Collider>(), Is.Empty, "装饰不能影响导航或接触。");
            Assert.That(GameObject.Find("WalkableGround").GetComponent<Collider>(), Is.Not.Null);
            Assert.That(GameObject.Find("WalkableGround").GetComponent<Renderer>().enabled, Is.False);
            var wallRock = GameObject.Find("CentralRockBarrierSegment");
            Assert.That(wallRock, Is.Not.Null);
            var rockHeight = wallRock.GetComponentInChildren<MeshRenderer>().bounds.size.y;
            Assert.That(rockHeight, Is.EqualTo(2).Within(0.01), "岩石外观须与两米规则墙等高。");
            for (var id = 1; id <= 4; id++)
                Assert.That(demo.GetActor(id).View.GetComponent<SpineLitMaterialBinding>(), Is.Not.Null);
            var leader = demo.GetActor(1).View;
            art.BindCharacter(leader);
            art.BindCharacter(leader);
            Assert.That(leader.GetComponents<SpineLitMaterialBinding>().Length, Is.EqualTo(1), "重复绑定须复用组件和原始材质来源。");
            Assert.That(leader.GetComponentInChildren<MeshRenderer>().sharedMaterial.shader.name,
                Is.EqualTo("Universal Render Pipeline/Spine/Sprite"));
            demo.DebugSetPaused(false);
            demo.AutomaticExploration = false;
            demo.AutomaticEnemyTurns = false;
            yield return null;
            Capture(demo.ViewCamera, "exploration.png");
            Assert.That(demo.DebugStartBattle(true), Is.True);
            deadline = Time.realtimeSinceStartup + 8;
            while (!demo.CanAcceptBattleInput && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(demo.CanAcceptBattleInput, Is.True);
            yield return null;
            Capture(demo.ViewCamera, "battle.png");
            foreach (var rock in GameObject.FindObjectsByType<MeshRenderer>())
                Assert.That(rock.sharedMaterials, Has.None.Null);
        }

        private static void Capture(Camera camera, string filename)
        {
            var target = RenderTexture.GetTemporary(CaptureWidthPixels, CaptureHeightPixels, 24);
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
                Directory.CreateDirectory("work/scene-polish");
                File.WriteAllBytes("work/scene-polish/" + filename, pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                if (pixels) Object.DestroyImmediate(pixels);
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
#endif
