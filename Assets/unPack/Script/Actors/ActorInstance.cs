namespace ATFramework.Actors
{
    /// <summary>
    /// 世界实例身份与当前控制来源。只能由所属 Registry 修改；Unity 对象和 BattleWorld 均是外部绑定。
    /// PersistentId 用于 Party 等持久身份；InstanceId 只在本 Registry 生命周期内唯一。
    /// </summary>
    public sealed class ActorInstance
    {
        /// <summary>当前世界内的正唯一编号，允许稀疏，不作为资源下标。</summary>
        public int InstanceId { get; }
        /// <summary>应用传入的 Party 等跨场持久身份；无持久身份时为空。</summary>
        public string PersistentId { get; }
        /// <summary>创建时捕获的共享只读模板。</summary>
        public ActorTemplate Template { get; }
        /// <summary>当前唯一控制模式，由注册表更新。</summary>
        public ActorControlMode ControlMode { get; private set; }
        /// <summary>当前输入来源 ID；None 模式下为空。</summary>
        public string ControllerId { get; private set; }
        /// <summary>当前控制修订号，重新绑定或释放后旧租约失效。</summary>
        public long ControlRevision { get; private set; }
        /// <summary>注册存活标记；释放后的外部引用不能再用于战斗装配。</summary>
        public bool IsSpawned { get; private set; }

        /// <summary>仅允许已校验身份的注册表创建实例。</summary>
        internal ActorInstance(int instanceId, string persistentId, ActorTemplate template)
        {
            InstanceId = instanceId;
            PersistentId = persistentId;
            Template = template;
            IsSpawned = true;
        }

        /// <summary>同步控制投影；版本必须由所属注册表分配。</summary>
        internal void ApplyControl(ActorControlMode mode, string controllerId, long revision)
        {
            ControlMode = mode;
            ControllerId = controllerId;
            ControlRevision = revision;
        }

        /// <summary>撤销所有输入并标记释放，不触碰外部战斗或表现状态。</summary>
        internal void Release(long revision)
        {
            ApplyControl(ActorControlMode.None, "", revision);
            IsSpawned = false;
        }
    }

    /// <summary>
    /// Registry 发出的控制租约。每次切换、释放和重新创建都会失效，持有旧输入的控制器不能继续驱动角色。
    /// 租约是本地命令门禁，不代替服务器鉴权，也不代替战斗决策令牌。
    /// </summary>
    public readonly struct ActorControlLease
    {
        /// <summary>签发注册表的私有身份，防止不同世界的相同编号相互授权。</summary>
        internal object RegistryIdentity { get; }
        /// <summary>签发时的运行实例编号。</summary>
        public int InstanceId { get; }
        /// <summary>签发时的控制修订号。</summary>
        public long Revision { get; }
        /// <summary>签发时的控制模式。</summary>
        public ActorControlMode Mode { get; }
        /// <summary>签发时的输入来源身份。</summary>
        public string ControllerId { get; }

        /// <summary>由注册表捕获控制快照，不允许外部自行构造有效租约。</summary>
        internal ActorControlLease(object registryIdentity, ActorInstance actor)
        {
            RegistryIdentity = registryIdentity;
            InstanceId = actor.InstanceId;
            Revision = actor.ControlRevision;
            Mode = actor.ControlMode;
            ControllerId = actor.ControllerId;
        }
    }
}
