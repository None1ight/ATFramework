#if UNITY_EDITOR
using System;
using ATFramework.Actors;
using ATFramework.Unity.Actors;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ATFramework.Tests.Actors
{
    /// <summary>统一宿主的 EditMode 契约测试；仅创建临时对象，不依赖场景或真实 Spine 初始化。</summary>
    public sealed class ActorUnityHostTests
    {
        // 测试拥有的源对象，用于确认宿主绝不销毁资源来源。
        private GameObject prefab;
        // 测试拥有的父节点，子节点计数用于检查失败回收。
        private GameObject parent;
        // 测试拥有的临时资源目录。
        private ActorPresentationCatalog presentations;
        // 当前测试的冻结模板目录。
        private ActorCatalog catalog;
        // 当前测试借用的注册服务，允许额外注册外部实例验证所有权。
        private ActorRegistry registry;
        // 当前测试拥有的宿主，清理时先于源对象释放。
        private ActorUnityHost host;

        /// <summary>每例建立独立目录和无动画源对象，避免真实资源加载影响生命周期断言。</summary>
        [SetUp]
        public void SetUp()
        {
            prefab = new GameObject("ActorSource");
            parent = new GameObject("ActorTestParent");
            presentations = ScriptableObject.CreateInstance<ActorPresentationCatalog>();
            presentations.Bindings = new[]
            {
                new ActorPresentationBinding
                {
                    PresentationId = "shared",
                    Prefab = prefab
                }
            };
            catalog = new ActorCatalog(new[]
            {
                CreateTemplate("hero", ActorControlMode.Player),
                CreateTemplate("enemy", ActorControlMode.AI),
                new ActorTemplate("npc", "普通村民", ActorKind.Npc, ActorFaction.Neutral,
                    ActorControlMode.None, ActorCapability.Interaction, "shared", "",
                    ActorAiStrategy.FullCandidates, 0, "demo.villager.greeting")
            });
            registry = new ActorRegistry(catalog);
        }

        /// <summary>按所有权逆序清理；测试中已释放的对象允许重复销毁。</summary>
        [TearDown]
        public void TearDown()
        {
            host?.Dispose();
            Object.DestroyImmediate(parent);
            Object.DestroyImmediate(prefab);
            Object.DestroyImmediate(presentations);
        }

        /// <summary>重复表现键必须在宿主创建前明确拒绝。</summary>
        [Test]
        public void DuplicateBindingsAreRejected()
        {
            presentations.Bindings = new[]
            {
                new ActorPresentationBinding
                {
                    PresentationId = "shared",
                    Prefab = prefab
                },
                new ActorPresentationBinding
                {
                    PresentationId = "shared",
                    Prefab = prefab
                }
            };
            Assert.Throws<InvalidOperationException>(() => presentations.ValidateOrThrow());
            Assert.That(parent.transform.childCount, Is.Zero);
        }

        /// <summary>资源目录没有 Prefab 时不得用其他对象填补缺失资源。</summary>
        [Test]
        public void MissingPrefabIsRejected()
        {
            presentations.Bindings[0].Prefab = null;
            Assert.Throws<InvalidOperationException>(() => presentations.Resolve("shared"));
        }

        /// <summary>空 ID、空行与空目录均属于非法配置。</summary>
        [Test]
        public void EmptyBindingsAreRejected()
        {
            presentations.Bindings[0].PresentationId = " ";
            Assert.Throws<InvalidOperationException>(() => presentations.ValidateOrThrow());
            presentations.Bindings[0] = null;
            Assert.Throws<InvalidOperationException>(() => presentations.ValidateOrThrow());
            presentations.Bindings = Array.Empty<ActorPresentationBinding>();
            Assert.Throws<InvalidOperationException>(() => presentations.ValidateOrThrow());
            presentations.Bindings = null;
            Assert.Throws<InvalidOperationException>(() => presentations.ValidateOrThrow());
        }

        /// <summary>未绑定的表现 ID 在实例化和注册前失败。</summary>
        [Test]
        public void MissingBindingDoesNotCreateOrRegister()
        {
            presentations.Bindings[0].PresentationId = "different";
            CreateHost();
            Assert.Throws<InvalidOperationException>(() => host.Spawn("hero", 101));
            Assert.That(registry.Instances.Count, Is.Zero);
            Assert.That(parent.transform.childCount, Is.Zero);
        }

        /// <summary>查询资源按大小写敏感匹配，不依赖首条记录兜底。</summary>
        [Test]
        public void ResolveUsesExactPresentationIdentity()
        {
            Assert.That(presentations.Resolve("shared"), Is.SameAs(prefab));
            Assert.Throws<InvalidOperationException>(() => presentations.Resolve("SHARED"));
        }

        /// <summary>初始化抛错后身份、租约和克隆一起回收，源对象继续存活。</summary>
        [Test]
        public void FailedInitializationReclaimsCloneAndRegistration()
        {
            CreateHost();
            ActorControlLease captured = default;
            Assert.Throws<InvalidOperationException>(() => host.Spawn("hero", 101, initialize: binding =>
            {
                captured = registry.AcquireControl(binding.Instance.InstanceId);
                throw new InvalidOperationException("模拟视图装配失败");
            }));
            Assert.That(registry.Instances.Count, Is.Zero);
            Assert.That(parent.transform.childCount, Is.Zero);
            Assert.That(registry.TryAuthorize(captured, ActorCapability.Movement), Is.False);
            Assert.That(prefab, Is.Not.Null);
        }

        /// <summary>同模板多个 Player 使用显式不同来源，彼此控制和释放不互相覆盖。</summary>
        [Test]
        public void SameTemplateInstancesAreIndependent()
        {
            CreateHost();
            var first = host.Spawn("hero", 101, "party.first", "first");
            var second = host.Spawn("hero", 909, "party.second", "second");
            var secondLease = registry.AcquireControl(909);
            Assert.That(first.Instance.Template, Is.SameAs(second.Instance.Template));
            Assert.That(first.Root, Is.Not.SameAs(second.Root));
            Assert.That(host.Despawn(101), Is.True);
            Assert.That(host.TryAuthorize(secondLease, ActorCapability.Movement), Is.True);
            Assert.That(registry.Instances.Count, Is.EqualTo(1));
        }

        /// <summary>重复实例的失败不能撤销原有外部注册或创建临时克隆。</summary>
        [Test]
        public void DuplicateSpawnPreservesExternalRegistration()
        {
            var external = registry.Spawn("enemy", 309);
            CreateHost();
            Assert.Throws<InvalidOperationException>(() => host.Spawn("hero", 309));
            host.Dispose();
            Assert.That(registry.Get(309), Is.SameAs(external));
            Assert.That(parent.transform.childCount, Is.Zero);
        }

        /// <summary>不同冻结目录即使模板 ID 相同也拒绝装配，并回收失败创建的身份与对象。</summary>
        [Test]
        public void DifferentCatalogReclaimsFailedAssembly()
        {
            var otherCatalog = new ActorCatalog(new[] { CreateTemplate("hero", ActorControlMode.Player) });
            host = new ActorUnityHost(otherCatalog, registry, presentations, parent.transform);
            Assert.Throws<InvalidOperationException>(() => host.Spawn("hero", 101));
            Assert.That(registry.Instances.Count, Is.Zero);
            Assert.That(parent.transform.childCount, Is.Zero);
        }

        /// <summary>初始化重入释放宿主时不得返回半有效绑定或泄漏克隆。</summary>
        [Test]
        public void ReentrantDisposeRollsBackSpawn()
        {
            CreateHost();
            Assert.Throws<InvalidOperationException>(() => host.Spawn("hero", 101, initialize: binding => host.Dispose()));
            Assert.That(registry.Instances.Count, Is.Zero);
            Assert.That(parent.transform.childCount, Is.Zero);
        }

        /// <summary>视图重建保留核心身份和原始租约，只替换宿主拥有的根节点。</summary>
        [Test]
        public void RecreatePreservesInstanceAndLease()
        {
            CreateHost();
            var original = host.Spawn("hero", 101);
            var lease = registry.AcquireControl(101);
            var replacement = host.RecreateView(101);
            Assert.That(replacement.Instance, Is.SameAs(original.Instance));
            Assert.That(original.Root == null, Is.True);
            Assert.That(host.TryAuthorize(lease, ActorCapability.Movement), Is.True);
            Assert.That(parent.transform.childCount, Is.EqualTo(1));
        }

        /// <summary>重建失败保留原视图、实例和租约，销毁尚未发布的新视图。</summary>
        [Test]
        public void FailedRecreatePreservesPreviousView()
        {
            CreateHost();
            var original = host.Spawn("hero", 101);
            var lease = registry.AcquireControl(101);
            Assert.Throws<InvalidOperationException>(() => host.RecreateView(101, binding =>
            {
                throw new InvalidOperationException("模拟重建失败");
            }));
            Assert.That(host.Get(101), Is.SameAs(original));
            Assert.That(host.TryAuthorize(lease, ActorCapability.Movement), Is.True);
            Assert.That(parent.transform.childCount, Is.EqualTo(1));
        }

        /// <summary>移动必须复验接收输入时的租约，切为 AI 后排队玩家输入不再调用移动端口。</summary>
        [Test]
        public void ControlSwitchRejectsQueuedMovement()
        {
            CreateHost();
            host.Spawn("hero", 101);
            var lease = registry.AcquireControl(101);
            var calls = 0;
            Assert.That(host.TryMove(lease, Vector3.right, (root, delta) => calls++), Is.True);
            registry.SetControl(101, ActorControlMode.AI);
            Assert.That(host.TryMove(lease, Vector3.right, (root, delta) => calls++), Is.False);
            Assert.That(calls, Is.EqualTo(1));
        }

        /// <summary>普通 NPC 无战斗能力且默认 None，玩家仍可从有效租约取得配置中的交互键。</summary>
        [Test]
        public void InteractionReturnsNpcKeyWithoutCombatState()
        {
            CreateHost();
            host.Spawn("hero", 101);
            var npc = host.Spawn("npc", 517);
            var lease = registry.AcquireControl(101);
            Assert.That(npc.Instance.ControlMode, Is.EqualTo(ActorControlMode.None));
            Assert.That(npc.Instance.Template.HasCapability(ActorCapability.Combat), Is.False);
            Assert.That(host.TryInteract(lease, 517, out var key), Is.True);
            Assert.That(key, Is.EqualTo("demo.villager.greeting"));
            registry.SetControl(101, ActorControlMode.AI);
            Assert.That(host.TryInteract(lease, 517, out _), Is.False);
        }

        /// <summary>释放与重生、跨注册表租约均失效，编号复用不会恢复历史授权。</summary>
        [Test]
        public void RespawnAndForeignLeaseDoNotAuthorize()
        {
            CreateHost();
            host.Spawn("hero", 101);
            var oldLease = registry.AcquireControl(101);
            host.Despawn(101);
            host.Spawn("hero", 101);
            var foreign = new ActorRegistry(catalog);
            foreign.Spawn("hero", 101);
            Assert.That(host.TryAuthorize(oldLease, ActorCapability.Movement), Is.False);
            Assert.That(host.TryAuthorize(foreign.AcquireControl(101), ActorCapability.Movement), Is.False);
        }

        /// <summary>重复 Dispose 和 Despawn 保持幂等，只释放本宿主实例与克隆，不销毁源资产。</summary>
        [Test]
        public void DisposeIsIdempotentAndPreservesBorrowedResources()
        {
            var external = registry.Spawn("enemy", 309);
            CreateHost();
            host.Spawn("hero", 101);
            var lease = registry.AcquireControl(101);
            host.Dispose();
            host.Dispose();
            Assert.That(host.Despawn(101), Is.False);
            Assert.That(host.TryAuthorize(lease, ActorCapability.Movement), Is.False);
            Assert.That(registry.Get(309), Is.SameAs(external));
            Assert.That(parent.transform.childCount, Is.Zero);
            Assert.That(prefab == null, Is.False);
            Assert.That(presentations == null, Is.False);
            Assert.Throws<ObjectDisposedException>(() => host.Spawn("hero", 101));
        }

        /// <summary>建立当前测试宿主；源对象与父节点仍由测试清理。</summary>
        private void CreateHost()
        {
            host = new ActorUnityHost(catalog, registry, presentations, parent.transform);
        }

        /// <summary>创建可移动测试模板，刻意不赋予交互能力以核验请求者和目标能力的区别。</summary>
        private static ActorTemplate CreateTemplate(string id, ActorControlMode control)
        {
            return new ActorTemplate(id, "测试角色", ActorKind.Character, ActorFaction.Player,
                control, ActorCapability.Movement, "shared", "", ActorAiStrategy.FullCandidates, 2.5, "");
        }
    }
}
#endif
