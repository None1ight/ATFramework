#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Actors;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace ATFramework.Tests.BattleDemo
{
    /// <summary>真实场景中切换导表与旧夹具来源，核验视图所有权、控制失效和准备失败回滚。</summary>
    public sealed class BattleDemoSourceSwitchTests
    {
        private const float SceneReadyTimeoutSeconds = 20f;
        // 当前用例借用的真实场景入口，下一例加载场景时由 Unity 释放。
        private BattleDemoController demo;
        // 用例拥有的源配置副本，运行时仍由控制器捕获独立冻结副本。
        private BattleDemoConfiguration configuration;

        /// <summary>先等待正式导表场景就绪，再关闭自动探索，避免等待销毁时角色自行移动。</summary>
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/BasePack/Scene/ATBattleDemo.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return Until(() => (demo = Object.FindAnyObjectByType<BattleDemoController>()) && demo.GameplayReady);
            demo.DebugSetPaused(false);
            demo.AutomaticExploration = false;
            configuration = Object.Instantiate(AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>(
                "Assets/Load/Configs/Battle/ATBattleDemo.asset"));
            Assert.That(demo.Run, Is.Not.Null);
            Assert.That(demo.ActorRegistry, Is.Not.Null);
        }

        /// <summary>只释放用例创建的源配置，不销毁共享 Prefab 或重置其他用例资源。</summary>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (configuration)
            {
                Object.Destroy(configuration);
            }

            yield return null;
        }

        /// <summary>复现旧套件在 GameplayReady 后关闭 Luban；新夹具取代旧 Host，排队租约不能继续授权。</summary>
        [UnityTest]
        public IEnumerator ReadyConfigurationSwitchesToFixturesAndReleasesOldHost()
        {
            var previousRegistry = demo.ActorRegistry;
            var lease = previousRegistry.AcquireControl(1);
            var previousRoots = Enumerable.Range(1, 4).Select(actorId => demo.GetActor(actorId).Root).ToArray();
            configuration.UseLubanContent = false;
            configuration.Actors[0].MaxHp += 17;

            demo.Configure(configuration, demo.ViewCamera);
            demo.AutomaticExploration = false;

            Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Exploration));
            Assert.That(demo.Run, Is.Null);
            Assert.That(demo.ActorRegistry, Is.Null);
            Assert.That(previousRegistry.Instances, Is.Empty);
            Assert.That(previousRegistry.TryAuthorize(lease, ActorCapability.Movement), Is.False);
            Assert.That(demo.GetActor(1).Hp, Is.EqualTo(configuration.Actors[0].MaxHp));
            for (var index = 0; index < previousRoots.Length; index++)
            {
                Assert.That(demo.GetActor(index + 1).Root, Is.Not.SameAs(previousRoots[index]));
                Assert.That(previousRoots[index].activeSelf, Is.False);
            }

            Assert.That(demo.DebugMoveExploration(Vector2.right, false, 0.05f), Is.True);
            yield return null;
            Assert.That(previousRoots.All(root => !root), Is.True);
        }

        /// <summary>夹具重置和重新启用导表均替换整组视图；跨组旧 Registry 与旧租约不能复用。</summary>
        [UnityTest]
        public IEnumerator FixtureResetAndSwitchBackToLubanReplaceOwnedViews()
        {
            configuration.UseLubanContent = false;
            demo.Configure(configuration, demo.ViewCamera);
            var fixtureRoot = demo.GetActor(1).Root;
            demo.DebugResetDemo();
            Assert.That(demo.GetActor(1).Root, Is.Not.SameAs(fixtureRoot));
            Assert.That(fixtureRoot.activeSelf, Is.False);

            var replacementFixtureRoot = demo.GetActor(1).Root;
            configuration.UseLubanContent = true;
            demo.Configure(configuration, demo.ViewCamera);
            demo.AutomaticExploration = false;
            var previousRegistry = demo.ActorRegistry;
            var lease = previousRegistry.AcquireControl(1);
            Assert.That(demo.Run, Is.Not.Null);
            Assert.That(previousRegistry.Instances.Count, Is.EqualTo(4));
            Assert.That(replacementFixtureRoot.activeSelf, Is.False);

            demo.DebugResetDemo();
            demo.AutomaticExploration = false;
            Assert.That(demo.ActorRegistry, Is.Not.SameAs(previousRegistry));
            Assert.That(demo.ActorRegistry.Instances.Count, Is.EqualTo(4));
            Assert.That(previousRegistry.TryAuthorize(lease, ActorCapability.Movement), Is.False);
            Assert.That(demo.ActorRegistry.TryAuthorize(lease, ActorCapability.Movement), Is.False);
            Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Exploration));
            yield return null;
            Assert.That(fixtureRoot == null, Is.True);
            Assert.That(replacementFixtureRoot == null, Is.True);
        }

        /// <summary>第三槽创建失败时回收前两名临时角色；原 Run、视图、租约和后续重置来源保持有效。</summary>
        [UnityTest]
        public IEnumerator FailedLubanAssemblyPreservesCurrentRunAndControl()
        {
            var previousRegistry = demo.ActorRegistry;
            var previousRun = demo.Run;
            var previousRoot = demo.GetActor(1).Root;
            var runtimeRoot = previousRoot.transform.parent;
            var childCount = runtimeRoot.childCount;
            var lease = previousRegistry.AcquireControl(1);
            configuration.ActorProfiles[2].ProfileId = "missing.profile";

            Assert.Throws<KeyNotFoundException>(() => demo.Configure(configuration, demo.ViewCamera));

            Assert.That(demo.Run, Is.SameAs(previousRun));
            Assert.That(demo.ActorRegistry, Is.SameAs(previousRegistry));
            Assert.That(demo.GetActor(1).Root, Is.SameAs(previousRoot));
            Assert.That(previousRoot.activeSelf, Is.True);
            Assert.That(previousRegistry.TryAuthorize(lease, ActorCapability.Movement), Is.True);
            Assert.That(previousRegistry.Instances.Count, Is.EqualTo(4));
            yield return null;
            Assert.That(runtimeRoot.childCount, Is.EqualTo(childCount));

            demo.DebugResetDemo();
            demo.AutomaticExploration = false;
            Assert.That(demo.Run, Is.Not.Null);
            Assert.That(demo.ActorRegistry.Instances.Count, Is.EqualTo(4));
        }

        /// <summary>等待真实场景入口，超时明确失败，不触发额外 Unity 编辑器操作。</summary>
        private static IEnumerator Until(Func<bool> predicate)
        {
            var deadline = Time.realtimeSinceStartup + SceneReadyTimeoutSeconds;
            while (!predicate() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(predicate(), Is.True, "Actor 来源切换测试等待场景就绪超时");
        }
    }
}
#endif
