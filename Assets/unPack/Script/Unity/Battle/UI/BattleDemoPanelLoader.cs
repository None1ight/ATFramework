using System;
using QFramework;
using UnityEngine;

namespace ATFramework.Unity.Battle.UI
{
    /// <summary>Scoped UIKit loader; all unrelated panels continue through the original pool.</summary>
    public sealed class BattleDemoPanelLoader : IPanelLoaderPool, IDisposable
    {
        private readonly IPanelLoaderPool previous;
        private readonly GameObject prefab;
        private bool disposed;
        public BattleDemoPanelLoader(GameObject panelPrefab)
        { prefab = panelPrefab; previous = UIKit.Config.PanelLoaderPool; UIKit.Config.PanelLoaderPool = this; }
        public IPanelLoader AllocateLoader() => new Loader(this);
        public void RecycleLoader(IPanelLoader panelLoader)
        {
            if (panelLoader is Loader loader) loader.Recycle();
            else previous.RecycleLoader(panelLoader);
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (ReferenceEquals(UIKit.Config.PanelLoaderPool, this)) UIKit.Config.PanelLoaderPool = previous;
        }
        private sealed class Loader : IPanelLoader
        {
            private readonly BattleDemoPanelLoader owner;
            private IPanelLoader fallback;
            public Loader(BattleDemoPanelLoader value) { owner = value; }
            public GameObject LoadPanelPrefab(PanelSearchKeys keys)
            {
                if (keys.PanelType == typeof(BattleDemoPanel)) return owner.prefab;
                fallback = owner.previous.AllocateLoader();
                return fallback.LoadPanelPrefab(keys);
            }
            public void LoadPanelPrefabAsync(PanelSearchKeys keys, Action<GameObject> loaded)
            {
                if (keys.PanelType == typeof(BattleDemoPanel)) { loaded(owner.prefab); return; }
                fallback = owner.previous.AllocateLoader();
                fallback.LoadPanelPrefabAsync(keys, loaded);
            }
            public void Unload() { fallback?.Unload(); }
            public void Recycle()
            { if (fallback != null) owner.previous.RecycleLoader(fallback); fallback = null; }
        }
    }
}
