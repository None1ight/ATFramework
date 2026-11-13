using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ATFramework.Actors
{
    /// <summary>
    /// 应用主线程拥有的角色注册与控制服务。先校验再注册；不拥有表现资源和战斗状态。
    /// 每个 Player controllerId 同时最多控制一个实例；AI/Follow 可以服务同阵营角色。
    /// </summary>
    public sealed class ActorRegistry
    {
        /// <summary>本世界创建角色时使用的冻结内容目录。</summary>
        private readonly ActorCatalog _catalog;
        /// <summary>当前存活实例，释放后立即移出索引。</summary>
        private readonly Dictionary<int, ActorInstance> _instances = new Dictionary<int, ActorInstance>();
        /// <summary>本注册表独有的租约签发身份，不暴露给外部控制器。</summary>
        private readonly object _identity = new object();
        /// <summary>整个注册表单调递增，复用实例 ID 也不会复用旧租约。</summary>
        private long _revision;

        /// <summary>复制有序容器，避免遍历期间创建/释放导致枚举失效；实例的控制投影仍由 Registry 更新。</summary>
        public IReadOnlyList<ActorInstance> Instances
        {
            get
            {
                var instances = new List<ActorInstance>(_instances.Values);
                instances.Sort((left, right) => left.InstanceId.CompareTo(right.InstanceId));
                return new ReadOnlyCollection<ActorInstance>(instances);
            }
        }

        /// <summary>绑定一个冻结目录，资源和战斗生命周期由上层拥有。</summary>
        public ActorRegistry(ActorCatalog catalog)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        }

        /// <summary>全部身份与控制检查通过后一次注册；失败不会留下半实例。</summary>
        public ActorInstance Spawn(string templateId, int instanceId, string persistentId = "", string controllerId = "local")
        {
            var template = _catalog.Get(templateId);
            if (instanceId <= 0 || _instances.ContainsKey(instanceId))
            {
                throw new ArgumentException("Actor 实例 ID 必须为正数且不能重复", nameof(instanceId));
            }

            persistentId = persistentId ?? "";
            foreach (var existing in _instances.Values)
            {
                if (persistentId.Length > 0 && existing.PersistentId == persistentId)
                {
                    throw new ArgumentException("持久角色已经存在，不能重复装配", nameof(persistentId));
                }
            }

            var owner = ValidateController(template.DefaultControl, controllerId);
            ValidatePlayerOwner(instanceId, template.DefaultControl, owner);
            var actor = new ActorInstance(instanceId, persistentId, template);
            actor.ApplyControl(template.DefaultControl, owner, NextRevision());
            _instances.Add(instanceId, actor);
            return actor;
        }

        /// <summary>取得存活实例；已释放和不存在的编号均明确拒绝。</summary>
        public ActorInstance Get(int instanceId)
        {
            if (!_instances.TryGetValue(instanceId, out var actor))
            {
                throw new KeyNotFoundException("Actor 实例不存在：" + instanceId);
            }

            return actor;
        }

        /// <summary>同模式的显式重新绑定也撤销旧租约，防止旧控制器排队的命令继续执行。</summary>
        public void SetControl(int instanceId, ActorControlMode mode, string controllerId = "local")
        {
            var actor = Get(instanceId);
            actor.Template.ValidateControl(mode);
            var owner = ValidateController(mode, controllerId);
            ValidatePlayerOwner(instanceId, mode, owner);
            actor.ApplyControl(mode, owner, NextRevision());
        }

        /// <summary>校验全部角色后原子切换玩家控制；已控角色转为显式指定的模式，失败时双方保持原状。</summary>
        public void TransferPlayerControl(int targetInstanceId, string controllerId, ActorControlMode releasedMode)
        {
            if (releasedMode == ActorControlMode.Player)
            {
                throw new ArgumentException("释放后的控制模式不能仍为 Player", nameof(releasedMode));
            }

            var target = Get(targetInstanceId);
            target.Template.ValidateControl(ActorControlMode.Player);
            var owner = ValidateController(ActorControlMode.Player, controllerId);
            ActorInstance previous = null;
            foreach (var actor in _instances.Values)
            {
                if (actor.ControlMode == ActorControlMode.Player && actor.ControllerId == owner && actor != target)
                {
                    actor.Template.ValidateControl(releasedMode);
                    previous = actor;
                }
            }

            // 预留两次修订，保证即使计数耗尽也不会只完成一半切换。
            if (_revision > long.MaxValue - (previous == null ? 1 : 2))
            {
                throw new OverflowException("Actor 控制修订号已耗尽");
            }

            if (previous != null)
            {
                previous.ApplyControl(releasedMode, releasedMode == ActorControlMode.None ? "" : owner, NextRevision());
            }

            target.ApplyControl(ActorControlMode.Player, owner, NextRevision());
        }

        /// <summary>在接收输入时捕获租约，执行排队输入时必须复验原租约。</summary>
        public ActorControlLease AcquireControl(int instanceId)
        {
            return new ActorControlLease(_identity, Get(instanceId));
        }

        /// <summary>输入处理入口必须先检查租约和所需能力；BattleRuntime 仍要独立验证决策令牌与合法行动。</summary>
        public bool TryAuthorize(ActorControlLease lease, ActorCapability capability)
        {
            return ReferenceEquals(_identity, lease.RegistryIdentity)
                && _instances.TryGetValue(lease.InstanceId, out var actor)
                && actor.IsSpawned
                && actor.ControlMode != ActorControlMode.None
                && actor.ControlRevision == lease.Revision
                && actor.ControlMode == lease.Mode
                && actor.ControllerId == lease.ControllerId
                && actor.Template.HasCapability(capability);
        }

        /// <summary>幂等释放注册并撤销控制；Unity 宿主负责销毁自己创建的对象。</summary>
        public bool Despawn(int instanceId)
        {
            if (!_instances.TryGetValue(instanceId, out var actor))
            {
                return false;
            }

            actor.Release(NextRevision());
            _instances.Remove(instanceId);
            return true;
        }

        /// <summary>按稳定实例顺序撤销并释放全部注册，不负责销毁 Unity 对象。</summary>
        public void Clear()
        {
            foreach (var actor in Instances)
            {
                Despawn(actor.InstanceId);
            }
        }

        /// <summary>禁止同一玩家来源同时直接控制两个角色，交接必须通过原子入口。</summary>
        private void ValidatePlayerOwner(int instanceId, ActorControlMode mode, string controllerId)
        {
            foreach (var actor in _instances.Values)
            {
                if (mode == ActorControlMode.Player && actor.InstanceId != instanceId
                    && actor.ControlMode == mode && actor.ControllerId == controllerId)
                {
                    throw new InvalidOperationException("同一玩家只能控制一个 Actor，请使用 TransferPlayerControl 显式交接");
                }
            }
        }

        /// <summary>None 清空来源，其余模式要求显式且非空的来源 ID。</summary>
        private static string ValidateController(ActorControlMode mode, string controllerId)
        {
            if (mode == ActorControlMode.None)
            {
                return "";
            }

            if (string.IsNullOrWhiteSpace(controllerId))
            {
                throw new ArgumentException("受控 Actor 必须指定输入来源 ID", nameof(controllerId));
            }

            return controllerId;
        }

        /// <summary>分配永不回退的控制修订，耗尽时明确抛错。</summary>
        private long NextRevision()
        {
            return checked(++_revision);
        }
    }
}
