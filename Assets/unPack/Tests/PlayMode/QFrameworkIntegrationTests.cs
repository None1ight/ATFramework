using System.Collections;
using ATFramework.Application;
using ATFramework.Unity;
using NUnit.Framework;
using QFramework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.TestTools;

namespace ATFramework.Tests
{
    public sealed class QFrameworkIntegrationTests
    {
        [UnityTest]
        public IEnumerator HotUpdateEntryInvokesQFrameworkThroughReflection()
        {
            yield return null;
            GameArchitecture.ShutdownIfInitialized();
            var architecture = GameArchitecture.Interface;
            var readyEvents = 0;
            var subscription = architecture.RegisterEvent<ApplicationReadyEvent>(_ => readyEvents++);
            try
            {
                HotUpdateEntryPoint.Run();
                Assert.That(architecture.SendQuery(new IsApplicationReadyQuery()), Is.True);
                Assert.That(readyEvents, Is.EqualTo(1));
                HotUpdateEntryPoint.Run();
                Assert.That(readyEvents, Is.EqualTo(1));
            }
            finally
            {
                subscription.UnRegister();
            }
        }

        [UnityTest]
        public IEnumerator BootstrapIsReadyAndSurvivesSceneChange()
        {
            yield return null;
            Assert.That(GameArchitecture.IsInitialized, Is.True);
            Assert.That(GameArchitecture.Interface.SendQuery(new IsApplicationReadyQuery()), Is.True);
            var bootstrap = Object.FindFirstObjectByType<ApplicationBootstrap>();
            Assert.That(bootstrap, Is.Not.Null);
            Assert.That(bootstrap.gameObject.scene.name, Is.EqualTo("DontDestroyOnLoad"));

            yield return UnityEngine.SceneManagement.SceneManager.LoadSceneAsync("SampleScene");
            Assert.That(Object.FindFirstObjectByType<ApplicationBootstrap>(), Is.SameAs(bootstrap));
            Assert.That(Object.FindObjectsByType<ApplicationBootstrap>(FindObjectsSortMode.None), Has.Length.EqualTo(1));
            Assert.That(GameArchitecture.Interface.SendQuery(new IsApplicationReadyQuery()), Is.True);
        }

        [UnityTest]
        public IEnumerator ResKitLoadsAndReleasesResourcesAndUIKitUsesNewInputSystem()
        {
            yield return null;
            var loader = ResLoader.Allocate();
            try
            {
                var prefab = loader.LoadSync<GameObject>("resources://UIRoot");
                Assert.That(prefab, Is.Not.Null);
                Assert.That(prefab.GetComponent<UIRoot>(), Is.Not.Null);
            }
            finally
            {
                loader.Recycle2Cache();
            }

            var root = UIKit.Root;
            root.ScreenSpaceOverlayRenderMode();
            try
            {
                yield return null;
                var input = root.GetComponentInChildren<InputSystemUIInputModule>(true);
                Assert.That(input, Is.Not.Null);
                Assert.That(input.actionsAsset, Is.Not.Null);
                Assert.That(root.GetComponentInChildren<StandaloneInputModule>(true), Is.Null);
                Assert.That(root.GetComponentInChildren<EventSystem>(true), Is.Not.Null);

                var finished = false;
                ActionKit.Delay(0.01f, () => finished = true).Start(root);
                var deadline = Time.realtimeSinceStartup + 2;
                while (!finished && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.That(finished, Is.True);
            }
            finally
            {
                Object.Destroy(root.gameObject);
            }

            yield return null;
            yield return null;
            Assert.That(ResMgr.Instance.Count, Is.EqualTo(0), "加载器回收后不应保留资源引用");
            LogAssert.NoUnexpectedReceived();
        }
    }
}
