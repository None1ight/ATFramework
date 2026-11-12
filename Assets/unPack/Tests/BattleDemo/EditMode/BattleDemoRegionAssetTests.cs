using System.Linq;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoRegionAssetTests
    {
        [TestCase("Forest")]
        [TestCase("Town")]
        [TestCase("Ruins")]
        public void RegionsHaveValidGeometryAndSerializedSceneBindings(string assetName)
        {
            var region = AssetDatabase.LoadAssetAtPath<BattleDemoRegion>(
                "Assets/Load/Environments/Regions/" + assetName + "Region.asset");
            Assert.That(region, Is.Not.Null);
            Assert.DoesNotThrow(region.ValidateOrThrow);
            var config = Object.Instantiate(AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>(
                "Assets/Load/Configs/Battle/ATBattleDemo.asset"));
            try
            {
                region.ApplyTo(config);
                Assert.DoesNotThrow(() => config.ValidateTuning(region.CreateSpace()));
                foreach (var exit in region.Exits)
                {
                    exit.Destination.ApplyTo(config);
                    config.LeaderSpawn = exit.ArrivalLeader;
                    config.FollowerSpawn = exit.ArrivalFollower;
                    Assert.DoesNotThrow(() => config.ValidateTuning(exit.Destination.CreateSpace()));
                    Assert.That(exit.Destination.Exits.Any(back => back.Destination == region), Is.True);
                }
            }
            finally
            {
                Object.DestroyImmediate(config);
            }

            Assert.That(EditorBuildSettings.scenes.Any(scene => scene.enabled && scene.path == region.ScenePath), Is.True);
            var scene = SceneManager.GetSceneByPath(region.ScenePath);
            var openedHere = !scene.isLoaded;
            if (openedHere)
            {
                scene = EditorSceneManager.OpenScene(region.ScenePath, OpenSceneMode.Additive);
            }

            try
            {
                var controllers = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<BattleDemoController>()).ToArray();
                Assert.That(controllers.Length, Is.EqualTo(1));
                Assert.That(controllers[0].Region, Is.SameAs(region));
                foreach (var child in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true)))
                {
                    Assert.That(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject), Is.Zero, child.name);
                }
            }
            finally
            {
                if (openedHere)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }
    }
}
