#if UNITY_EDITOR
using System;
using System.Collections;
using ATFramework.Actors;
using ATFramework.Unity.Actors;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ATFramework.Tests.BattleDemo
{
    /// <summary>用真实导表与 Prefab 验证通用装配、控制交接和场景生命周期。</summary>
    public sealed class BattleDemoActorSystemTests
    {
        private BattleDemoController demo;
        private GameObject sandboxRoot;

        /// <summary>等待场景入口的业务就绪真值，失败时保留实际阶段用于定位。</summary>
        [UnitySetUp]
        public IEnumerator Load()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/BasePack/Scene/ATBattleDemo.unity", new LoadSceneParameters(LoadSceneMode.Single));
            var deadline = Time.realtimeSinceStartup + 20;
            while (!(demo = UnityEngine.Object.FindAnyObjectByType<BattleDemoController>()) || !demo.GameplayReady)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Demo 未达到 GameplayReady。");
                yield return null;
            }

            demo.DebugSetPaused(false);
            demo.AutomaticExploration = false;
            demo.AutomaticPump = false;
        }

        /// <summary>沙盒只回收本测试创建的节点，不保存或改动场景资产。</summary>
        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (sandboxRoot)
            {
                UnityEngine.Object.Destroy(sandboxRoot);
            }

            yield return null;
        }

        /// <summary>默认 Demo 使用统一宿主；切换控制保留角色、Party 和资源，旧输入立即失效。</summary>
        [UnityTest]
        public IEnumerator DefaultDemoControlTransferPreservesPartyAndViews()
        {
            var registry = demo.ActorRegistry;
            Assert.That(registry, Is.Not.Null);
            Assert.That(registry.Instances.Count, Is.EqualTo(4));
            var actor = registry.Get(1);
            var view = demo.GetActor(1);
            var party = demo.Run.Party;
            var resources = party.ReadSnapshot().GetActor(1);
            var lease = registry.AcquireControl(1);
            Assert.That(view.Body, Is.Not.Null, "真实 Prefab 必须完成 CharacterController 装配。");
            Assert.That(demo.TrySetActorControl(1, ActorControlMode.AI), Is.True);
            Assert.That(registry.TryAuthorize(lease, ActorCapability.Movement), Is.False);
            Assert.That(demo.TrySetActorControl(2, ActorControlMode.Player), Is.True);
            Assert.That(demo.LeaderActorId, Is.EqualTo(2));
            Assert.That(registry.Get(1), Is.SameAs(actor));
            Assert.That(demo.GetActor(1), Is.SameAs(view));
            Assert.That(demo.Run.Party, Is.SameAs(party));
            Assert.That(party.ReadSnapshot().GetActor(1).Hp, Is.EqualTo(resources.Hp));
            Assert.That(party.ReadSnapshot().GetActor(1).Ep, Is.EqualTo(resources.Ep));
            yield return null;
        }

        /// <summary>六模板共享同一创建循环；NPC 不需要战斗定义，Boss 可接管玩家控制并完整释放。</summary>
        [UnityTest]
        public IEnumerator SixProfileSandboxSupportsNpcBossAndReenable()
        {
            sandboxRoot = new GameObject("ActorSystemAcceptanceSandbox");
            var sandbox = sandboxRoot.AddComponent<ActorSandbox>();
            var registry = sandbox.Host.Registry;
            Assert.That(registry.Instances.Count, Is.EqualTo(6));
            Assert.That(registry.Get(517).Template.Kind, Is.EqualTo(ActorKind.Npc));
            Assert.That(sandbox.GetCombatDefinition(517), Is.Null);
            Assert.That(registry.Get(621).Template.Kind, Is.EqualTo(ActorKind.Boss));
            Assert.That(sandbox.GetCombatDefinition(621), Is.Not.Null);
            var lease = registry.AcquireControl(101);
            string interactionKey;
            Assert.That(sandbox.TryInteract(lease, 517, out interactionKey), Is.True);
            Assert.That(interactionKey, Is.EqualTo("demo.villager.greeting"));
            Assert.That(sandbox.TryMove(lease, Vector3.right, 0.25f), Is.True);
            Assert.That(sandbox.TrySetControl(621, ActorControlMode.Player), Is.True);
            Assert.That(sandbox.TryMove(lease, Vector3.right, 0.25f), Is.False);
            sandbox.enabled = false;
            yield return null;
            Assert.That(registry.Instances.Count, Is.Zero);
            Assert.That(sandboxRoot.transform.childCount, Is.Zero);
            sandbox.enabled = true;
            Assert.That(sandbox.Host.Registry.Instances.Count, Is.EqualTo(6));
            Assert.That(sandbox.Host.Registry.TryAuthorize(lease, ActorCapability.Movement), Is.False);
            sandbox.enabled = false;
            yield return null;
            Assert.That(sandboxRoot.transform.childCount, Is.Zero);
        }
    }
}
#endif
