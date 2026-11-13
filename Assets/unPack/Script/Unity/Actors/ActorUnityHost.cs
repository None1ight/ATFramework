using System;
using System.Collections.Generic;
using ATFramework.Actors;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ATFramework.Unity.Actors
{
    /// <summary>
    /// Unity 主线程的统一装配入口；借用冻结模板、Registry、Prefab 资产和父节点，拥有自己创建的实例及克隆。
    /// 普通角色、NPC、敌人与 Boss 均走同一路径；业务初始化失败时撤销注册并回收克隆。
    /// Dispose 仅释放本宿主拥有的对象，绝不清空共享 Registry 的其他实例。
    /// </summary>
    public sealed class ActorUnityHost : IDisposable
    {
        // 借用的冻结模板目录；必须与注册表使用同一目录。
        private readonly ActorCatalog catalog;
        // 借用的身份所有者，只撤销本宿主创建的注册。
        private readonly ActorRegistry registry;
        // 创建时冻结的表现索引，源资产由外部资源句柄持有。
        private readonly Dictionary<string, GameObject> prefabs;
        // 借用的场景父节点，宿主不销毁此节点。
        private readonly Transform parent;
        // 区分创建时未指定父节点和父节点后来被销毁。
        private readonly bool requiresParent;
        // 自有注册与克隆的对应关系，回收时按实例引用核对归属。
        private readonly Dictionary<int, ActorUnityBinding> bindings = new Dictionary<int, ActorUnityBinding>();
        // 首次释放时置位，阻止重入创建和迟到输入。
        private bool disposed;

        /// <summary>提供借用的注册表，用于捕获租约和原子交接控制权。</summary>
        public ActorRegistry Registry => registry;

        /// <summary>校验并捕获资源映射；构造失败不会创建对象或改变注册表。</summary>
        public ActorUnityHost(
            ActorCatalog catalog,
            ActorRegistry registry,
            ActorPresentationCatalog presentations,
            Transform parent = null)
        {
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
            if (!presentations)
            {
                throw new ArgumentNullException(nameof(presentations));
            }

            prefabs = presentations.CaptureBindings();
            this.parent = parent;
            requiresParent = parent;
        }

        /// <summary>
        /// 完成模板、资源与重复编号校验后创建克隆，再登记实例并执行可选的视图装配。
        /// initialize 不得接管 Root 所有权；其抛错或重入释放宿主时，本次创建整体撤销。
        /// </summary>
        public ActorUnityBinding Spawn(
            string templateId,
            int instanceId,
            string persistentId = "",
            string controllerId = "local",
            Action<ActorUnityBinding> initialize = null)
        {
            ThrowIfDisposed();
            var template = catalog.Get(templateId);
            var prefab = ResolvePrefab(template);
            if (instanceId <= 0 || bindings.ContainsKey(instanceId))
            {
                throw new ArgumentException("Actor 实例编号必须为正数且不可重复。", nameof(instanceId));
            }

            if (template.DefaultControl != ActorControlMode.None && string.IsNullOrWhiteSpace(controllerId))
            {
                throw new ArgumentException("受控 Actor 必须指定输入来源。", nameof(controllerId));
            }

            foreach (var existing in registry.Instances)
            {
                if (existing.InstanceId == instanceId
                    || !string.IsNullOrEmpty(persistentId) && existing.PersistentId == persistentId)
                {
                    throw new InvalidOperationException("Actor 实例或持久身份已经注册：" + instanceId);
                }

                if (template.DefaultControl == ActorControlMode.Player
                    && existing.ControlMode == ActorControlMode.Player && existing.ControllerId == controllerId)
                {
                    throw new InvalidOperationException("该玩家已有受控角色，请显式交接控制权。");
                }
            }

            GameObject root = null;
            ActorInstance instance = null;
            ActorUnityBinding binding = null;
            try
            {
                root = Object.Instantiate(prefab, parent);
                ThrowIfDisposed();
                instance = registry.Spawn(templateId, instanceId, persistentId, controllerId);
                if (!ReferenceEquals(instance.Template, template))
                {
                    throw new InvalidOperationException("宿主与 Registry 必须使用同一个冻结 ActorCatalog。");
                }

                root.name = template.DisplayName + "_" + instanceId;
                binding = new ActorUnityBinding(instance, root);
                bindings.Add(instanceId, binding);
                initialize?.Invoke(binding);
                if (disposed || !root || !Owns(binding))
                {
                    throw new InvalidOperationException("Actor 初始化期间已被释放。");
                }

                return binding;
            }
            catch
            {
                if (binding != null && bindings.TryGetValue(instanceId, out var current) && current == binding)
                {
                    bindings.Remove(instanceId);
                }

                ReleaseRegistration(instance);
                DestroyView(root);
                throw;
            }
        }

        /// <summary>返回仍属于本宿主的借用绑定；根节点被外部销毁时仍可通过 RecreateView 修复。</summary>
        public ActorUnityBinding Get(int instanceId)
        {
            ThrowIfDisposed();
            if (!bindings.TryGetValue(instanceId, out var binding) || !Owns(binding))
            {
                throw new KeyNotFoundException("宿主中不存在有效 Actor：" + instanceId);
            }

            return binding;
        }

        /// <summary>
        /// 仅重建表现，不释放核心实例、控制租约或战斗资源；新视图装配成功后才销毁旧视图。
        /// 入场恢复使用此入口，避免通过编号重新推断模板或重置控制状态。
        /// </summary>
        public ActorUnityBinding RecreateView(int instanceId, Action<ActorUnityBinding> initialize = null)
        {
            var previous = Get(instanceId);
            var prefab = ResolvePrefab(previous.Instance.Template);
            var root = Object.Instantiate(prefab, parent);
            try
            {
                var replacement = new ActorUnityBinding(previous.Instance, root);
                root.name = previous.Instance.Template.DisplayName + "_" + instanceId;
                initialize?.Invoke(replacement);
                if (disposed || !root || !Owns(previous)
                    || !bindings.TryGetValue(instanceId, out var current) || current != previous)
                {
                    throw new InvalidOperationException("Actor 重建期间所有权已失效。");
                }

                bindings[instanceId] = replacement;
                DestroyView(previous.Root);
                return replacement;
            }
            catch
            {
                DestroyView(root);
                throw;
            }
        }

        /// <summary>同时检查当前租约、能力、实例和对象存活；战斗规则还须由 BattleWorld 独立验证。</summary>
        public bool TryAuthorize(ActorControlLease lease, ActorCapability capability)
        {
            return !disposed && bindings.TryGetValue(lease.InstanceId, out var binding)
                && binding.Root && Owns(binding) && registry.TryAuthorize(lease, capability);
        }

        /// <summary>
        /// 移动能力的真实输入门禁；位置写入委托交给当前场景的导航或规则端口，不在宿主保存第二份位置。
        /// 调用方应复用接收输入时的租约，不能在排队命令执行时重新获取租约。
        /// </summary>
        public bool TryMove(ActorControlLease lease, Vector3 delta, Action<GameObject, Vector3> applyMovement)
        {
            if (applyMovement == null || !Finite(delta.x) || !Finite(delta.y) || !Finite(delta.z)
                || !TryAuthorize(lease, ActorCapability.Movement))
            {
                return false;
            }

            applyMovement(bindings[lease.InstanceId].Root, delta);
            return true;
        }

        /// <summary>
        /// 由有效控制者请求与目标交互；目标可以是默认 None 的普通 NPC。
        /// 返回目标模板中的真实交互键，由应用解释对话或任务；不虚构 NPC 战斗资源。
        /// </summary>
        public bool TryInteract(ActorControlLease requester, int targetInstanceId, out string interactionKey)
        {
            interactionKey = null;
            if (!bindings.TryGetValue(requester.InstanceId, out var source)
                || !TryAuthorize(requester, source.Instance.Template.Capabilities)
                || !bindings.TryGetValue(targetInstanceId, out var target)
                || !target.Root || !Owns(target)
                || !target.Instance.Template.HasCapability(ActorCapability.Interaction))
            {
                return false;
            }

            interactionKey = target.Instance.Template.InteractionKey;
            return true;
        }

        /// <summary>幂等撤销本宿主的单个注册；旧租约先失效，再停用并销毁根节点。</summary>
        public bool Despawn(int instanceId)
        {
            if (!bindings.TryGetValue(instanceId, out var binding))
            {
                return false;
            }

            bindings.Remove(instanceId);
            ReleaseRegistration(binding.Instance);
            DestroyView(binding.Root);
            return true;
        }

        /// <summary>阻止新输入后释放全部自有对象；重复调用无副作用，借用的资产和父节点继续由调用方拥有。</summary>
        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            foreach (var instanceId in new List<int>(bindings.Keys))
            {
                Despawn(instanceId);
            }
        }

        /// <summary>在实例化前检查父节点与源资产仍然有效。</summary>
        private GameObject ResolvePrefab(ActorTemplate template)
        {
            if (requiresParent && !parent)
            {
                throw new InvalidOperationException("Actor 父节点已被销毁。");
            }

            if (!prefabs.TryGetValue(template.PresentationId, out var prefab) || !prefab)
            {
                throw new InvalidOperationException("Actor 缺少表现资源：" + template.PresentationId);
            }

            return prefab;
        }

        /// <summary>按精确实例引用判断归属，避免同编号外部重生后误操作新身份。</summary>
        private bool Owns(ActorUnityBinding binding)
        {
            foreach (var instance in registry.Instances)
            {
                if (ReferenceEquals(instance, binding.Instance))
                {
                    return instance.IsSpawned;
                }
            }

            return false;
        }

        /// <summary>只撤销仍指向本次身份的注册，不删除外部替换实例。</summary>
        private void ReleaseRegistration(ActorInstance instance)
        {
            if (instance == null)
            {
                return;
            }

            foreach (var registered in registry.Instances)
            {
                if (ReferenceEquals(registered, instance))
                {
                    registry.Despawn(instance.InstanceId);
                    return;
                }
            }
        }

        /// <summary>释放后的创建与查询明确报错，输入端口则返回拒绝。</summary>
        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(ActorUnityHost));
            }
        }

        /// <summary>拒绝非有限位移，防止无效输入污染场景变换。</summary>
        private static bool Finite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        /// <summary>先停用再按当前运行环境销毁克隆；重复回收已销毁对象无副作用。</summary>
        private static void DestroyView(GameObject root)
        {
            if (!root)
            {
                return;
            }

            root.SetActive(false);
            if (UnityEngine.Application.isPlaying)
            {
                Object.Destroy(root);
            }
            else
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
