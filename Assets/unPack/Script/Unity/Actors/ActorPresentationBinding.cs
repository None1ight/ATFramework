using System;
using ATFramework.Presentation;
using UnityEngine;

namespace ATFramework.Unity.Actors
{
    /// <summary>Inspector 可编辑的单条资源映射；多个不同角色模板可以显式复用同一表现 ID。</summary>
    [Serializable]
    public sealed class ActorPresentationBinding
    {
        // 大小写敏感的稳定资源键，不承担角色种类或控制路由。
        [InspectorLabel("表现标识 ID")]
        public string PresentationId;
        // 借用的源 Prefab；宿主只销毁克隆，不销毁此资产。
        [InspectorLabel("角色预制体")]
        public GameObject Prefab;
    }
}
