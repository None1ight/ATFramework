using System;
using QFramework;

namespace ATFramework.Unity.Actors
{
    /// <summary>
    /// 默认目录的资源租借句柄；Inspector 直接引用由场景持有，运行包动态加载由本句柄持有。
    /// 必须在所有宿主销毁视图后 Dispose，防止表现仍在使用时卸载 Prefab 依赖。
    /// </summary>
    public sealed class ActorPresentationResources : IDisposable
    {
        // 仅保存本句柄主动加载的资源引用；直接传入的资产不归这里卸载。
        private ResLoader loader;
        /// <summary>宿主借用的有效表现目录；句柄释放后调用方不得继续创建视图。</summary>
        public ActorPresentationCatalog Catalog { get; }

        /// <summary>加载并验证目录；任何加载或校验异常都归还已经分配的资源句柄。</summary>
        public ActorPresentationResources(ActorPresentationCatalog provided = null)
        {
            try
            {
                if (provided)
                {
                    Catalog = provided;
                }
                else
                {
#if UNITY_EDITOR
                    Catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<ActorPresentationCatalog>(
                        ActorPresentationCatalog.DefaultAssetPath);
#else
                    loader = ResLoader.Allocate();
                    Catalog = loader.LoadSync<ActorPresentationCatalog>("ActorPresentations");
#endif
                }

                if (!Catalog)
                {
                    throw new InvalidOperationException("缺少 Actor 表现目录：" + ActorPresentationCatalog.DefaultAssetPath);
                }

                Catalog.ValidateOrThrow();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>归还动态加载的资源引用；直接传入的目录资产始终由调用方拥有。</summary>
        public void Dispose()
        {
            var ownedLoader = loader;
            loader = null;
            ownedLoader?.Recycle2Cache();
        }
    }
}
