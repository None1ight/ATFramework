using ATFramework.Actors;
using UnityEngine;

namespace ATFramework.Unity.Actors
{
    /// <summary>
    /// 借用的角色实例与 Unity 根节点；生命周期由宿主拥有，调用者不能凭此缓存继续发送旧控制输入。
    /// 不复制战斗 HP、Buff 或位置，控制状态始终读取同一个核心实例。
    /// </summary>
    public sealed class ActorUnityBinding
    {
        /// <summary>Registry 持有的核心身份；控制状态始终读取同一个实例。</summary>
        public ActorInstance Instance { get; }
        /// <summary>宿主拥有的根节点；调用方只借用，不能转移或重复释放所有权。</summary>
        public GameObject Root { get; }

        /// <summary>把已注册身份与本次克隆关联，不创建任何战斗资源副本。</summary>
        internal ActorUnityBinding(ActorInstance instance, GameObject root)
        {
            Instance = instance;
            Root = root;
        }
    }
}
