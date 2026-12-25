using System;
using System.Collections.Generic;
using ATFramework.Presentation;
using UnityEngine;

namespace ATFramework.Unity.Actors
{
    /// <summary>
    /// 角色表现的唯一资源映射；只绑定稳定表现 ID 和 Prefab，不保存数值、阵营或控制方式。
    /// 宿主在创建时捕获映射，运行中的实例不受 Inspector 后续编辑影响。
    /// </summary>
    [CreateAssetMenu(menuName = "ATFramework/Actors/Presentation Catalog")]
    public sealed class ActorPresentationCatalog : ScriptableObject
    {
        public const string DefaultAssetPath = "Assets/BasePack/Configs/Actors/ActorPresentations.asset";

        // 资产中的唯一资源绑定列表；创建宿主时复制为冻结索引。
        [Header("角色表现资源映射")]
        [InspectorLabel("表现绑定列表")]
        public ActorPresentationBinding[] Bindings = Array.Empty<ActorPresentationBinding>();

        /// <summary>
        /// 先验证整份目录再按大小写敏感的 ID 解析；不对缺失项使用其他角色的表现。
        /// 编辑器预览与运行时装配共同使用此入口。
        /// </summary>
        public GameObject Resolve(string id)
        {
            var bindings = CaptureBindings();
            if (string.IsNullOrWhiteSpace(id) || !bindings.TryGetValue(id, out var prefab))
            {
                throw new InvalidOperationException("找不到 Actor 表现绑定：" + id);
            }

            return prefab;
        }

        /// <summary>检查空条目、空 ID、重复 ID 和缺失对象；保存前可直接调用而不创建游戏对象。</summary>
        public void ValidateOrThrow()
        {
            CaptureBindings();
        }

        /// <summary>复制资源索引；Prefab 资产由调用方的资源加载器持有，目录与宿主均不销毁源资产。</summary>
        public Dictionary<string, GameObject> CaptureBindings()
        {
            if (Bindings == null || Bindings.Length == 0)
            {
                throw new InvalidOperationException("Actor 表现目录不能为空。");
            }

            var result = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            for (var index = 0; index < Bindings.Length; index++)
            {
                var binding = Bindings[index];
                if (binding == null || string.IsNullOrWhiteSpace(binding.PresentationId))
                {
                    throw new InvalidOperationException("Actor 表现目录存在空条目或空 ID：" + index);
                }

                if (!binding.Prefab)
                {
                    throw new InvalidOperationException("Actor 表现缺少 Prefab：" + binding.PresentationId);
                }

                if (result.ContainsKey(binding.PresentationId))
                {
                    throw new InvalidOperationException("Actor 表现 ID 重复：" + binding.PresentationId);
                }

                result.Add(binding.PresentationId, binding.Prefab);
            }

            return result;
        }
    }
}
