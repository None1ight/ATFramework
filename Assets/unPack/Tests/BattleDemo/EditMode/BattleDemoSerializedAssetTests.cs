using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using ATFramework.Unity.Battle.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoSerializedAssetTests
    {
        [Test]
        public void GeneratedHealthBarsHaveSpritesForHorizontalFilling()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Load/Prefabs/Battle/BattleDemoPanel.prefab");
            var panel = prefab.GetComponent<BattleDemoPanel>();
            Assert.That(panel.ActorHealthFills.Length, Is.EqualTo(4));
            foreach (var fill in panel.ActorHealthFills)
            {
                Assert.That(fill.sprite, Is.Not.Null, "Filled Image 没有 Sprite 时不会按 HP 裁剪网格");
                Assert.That(fill.type, Is.EqualTo(Image.Type.Filled));
                Assert.That(fill.fillMethod, Is.EqualTo(Image.FillMethod.Horizontal));
                Assert.That(fill.fillOrigin, Is.Zero);
            }
        }

        [Test]
        public void GeneratedSceneContainsDedicatedCameraAndNoMissingScripts()
        {
            const string path = "Assets/BasePack/Scene/ATBattleDemo.unity";
            var scene = SceneManager.GetSceneByPath(path);
            var openedHere = !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var rigs = 0;
                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var child in root.GetComponentsInChildren<Transform>(true))
                        Assert.That(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject), Is.Zero, child.name);
                    rigs += root.GetComponentsInChildren<BattleDemoCameraRig>(true).Length;
                }
                Assert.That(rigs, Is.EqualTo(1), "序列化场景必须直接绑定独立 Demo 镜头，不能依赖运行时补组件");
            }
            finally { if (openedHere) EditorSceneManager.CloseScene(scene, true); }
        }

        [Test]
        public void GeneratedConfigurationContainsMigratedExplicitStrategy()
        {
            var configuration = AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>("Assets/Load/Configs/Battle/ATBattleDemo.asset");
            Assert.That(configuration, Is.Not.Null);
            Assert.That(configuration.SchemaVersion, Is.EqualTo(BattleDemoConfiguration.CurrentSchemaVersion));
            Assert.That(configuration.Actors[3].AiStrategy, Is.EqualTo(BattleAiStrategy.StationaryFirst));
        }
    }
}
