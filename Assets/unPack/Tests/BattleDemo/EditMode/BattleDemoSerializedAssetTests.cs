using System;
using System.Linq;
using System.Reflection;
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
        public void GeneratedHealthBarsHaveCompactSeparatedReadoutsAndDoNotBlockInput()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Load/Prefabs/Battle/BattleDemoPanel.prefab");
            var panel = prefab.GetComponent<BattleDemoPanel>();
            Assert.That(panel.ActorHealthTexts.Length, Is.EqualTo(panel.ActorLabels.Length));
            Assert.That(panel.ActorStateLabels.Length, Is.EqualTo(panel.ActorLabels.Length));
            for (var index = 0; index < panel.ActorLabels.Length; index++)
            {
                var name = panel.ActorLabels[index];
                var health = panel.ActorHealthTexts[index];
                var state = panel.ActorStateLabels[index];
                var fill = panel.ActorHealthFills[index];
                var root = (RectTransform)name.transform.parent;
                Assert.That(root.rect.width, Is.InRange(150f, 170f));
                Assert.That(root.rect.height, Is.InRange(30f, 40f));
                Assert.That(name.fontSize, Is.LessThanOrEqualTo(14));
                Assert.That(name.text, Does.Not.Match(@"^[HE]\d{2}(\s|$)"));
                Assert.That(health, Is.Not.Null);
                Assert.That(health, Is.Not.SameAs(name));
                Assert.That(health.fontSize, Is.LessThan(name.fontSize));
                Assert.That(health.transform.parent, Is.SameAs(root));
                Assert.That(state, Is.Not.Null);
                Assert.That(state.transform.parent, Is.SameAs(root));
                Assert.That(name.rectTransform.anchoredPosition.y,
                    Is.GreaterThan(health.rectTransform.anchoredPosition.y));
                Assert.That(fill.rectTransform.rect.height, Is.LessThanOrEqualTo(4));
                Assert.That(fill.transform.parent.parent, Is.SameAs(root));
                foreach (var graphic in root.GetComponentsInChildren<Graphic>(true))
                {
                    Assert.That(graphic.raycastTarget, Is.False, graphic.name);
                }
            }
        }

        [TestCase("H01 蕾姆", "蕾姆")]
        [TestCase("E02 拉姆", "拉姆")]
        [TestCase("H01  蕾姆", "蕾姆")]
        [TestCase("HERO 优衣", "HERO 优衣")]
        [TestCase("E01拉姆", "E01拉姆")]
        [TestCase("优衣", "优衣")]
        [TestCase(null, "")]
        public void ActorDisplayNameOnlyRemovesTheDebugPrefix(string source, string expected)
        {
            Assert.That(BattleDemoPanel.FormatActorDisplayName(source), Is.EqualTo(expected));
        }

        [TestCase("H01", "蕾姆", "蕾姆")]
        [TestCase("E02", "拉姆", "拉姆")]
        [TestCase("H01 蕾姆", "优衣", "蕾姆")]
        [TestCase("HERO 优衣", "蕾姆", "HERO 优衣")]
        public void DebugActorIdUsesTheCharacterProfileName(string source, string characterName, string expected)
        {
            Assert.That(BattleDemoPanel.FormatActorDisplayName(source, characterName), Is.EqualTo(expected));
        }

        [Test]
        public void HealthBarLayoutWriterPreservesExistingObjectsAndIsIdempotentInMemory()
        {
            var writerType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("ATFramework.Editor.Battle.BattleDemoAssets"))
                .FirstOrDefault(type => type != null);
            Assert.That(writerType, Is.Not.Null);
            var configure = writerType.GetMethod("ConfigureActorHealthFills", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(configure, Is.Not.Null);
            var root = PrefabUtility.LoadPrefabContents("Assets/Load/Prefabs/Battle/BattleDemoPanel.prefab");
            try
            {
                var panel = root.GetComponent<BattleDemoPanel>();
                var names = panel.ActorLabels.ToArray();
                var fills = panel.ActorHealthFills.ToArray();
                var originalObjects = root.GetComponentsInChildren<Component>(true);
                var unrelated = originalObjects.Where(component => component != panel &&
                    !names.Any(name => component.transform.IsChildOf(name.transform.parent))).ToArray();
                var unrelatedBefore = unrelated.Select(component => EditorJsonUtility.ToJson(component)).ToArray();

                configure.Invoke(null, new object[] { panel });

                CollectionAssert.AreEqual(names, panel.ActorLabels);
                CollectionAssert.AreEqual(fills, panel.ActorHealthFills);
                foreach (var original in originalObjects)
                {
                    Assert.That(original != null, Is.True, "writer 必须复用已有节点及组件");
                }

                for (var index = 0; index < unrelated.Length; index++)
                {
                    Assert.That(EditorJsonUtility.ToJson(unrelated[index]), Is.EqualTo(unrelatedBefore[index]),
                        "定向血条 writer 不得修改 " + unrelated[index].name);
                }

                var first = root.GetComponentsInChildren<Component>(true);
                var firstSerialized = first.Select(component => EditorJsonUtility.ToJson(component)).ToArray();
                configure.Invoke(null, new object[] { panel });
                var second = root.GetComponentsInChildren<Component>(true);
                Assert.That(second.Length, Is.EqualTo(first.Length), "重复执行不能累积节点或组件");
                for (var index = 0; index < first.Length; index++)
                {
                    Assert.That(second[index], Is.SameAs(first[index]), "重复执行不能重建或重新排列组件");
                    Assert.That(EditorJsonUtility.ToJson(second[index]), Is.EqualTo(firstSerialized[index]),
                        "重复执行必须保持序列化内容稳定");
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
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
