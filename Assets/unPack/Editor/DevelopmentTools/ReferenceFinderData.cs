using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace ATFramework.Editor.DevelopmentTools
{
    // Adapted from hwgamemain ReferenceFinder. Rebuild the graph to avoid stale reverse links
    // and the original BinaryFormatter cache. No asset is modified by this scanner.
    public sealed class ReferenceFinderData
    {
        public Dictionary<string, AssetDescription> assetDict = new Dictionary<string, AssetDescription>();

        public bool CollectDependenciesInfo(IEnumerable<string> paths = null, bool showProgress = true)
        {
            var graph = new Dictionary<string, AssetDescription>();
            var sources = (paths ?? AssetDatabase.GetAllAssetPaths())
                .Where(IsProjectAsset).Where(p => !AssetDatabase.IsValidFolder(p)).Distinct().ToArray();
            try
            {
                for (var i = 0; i < sources.Length; i++)
                {
                    if (showProgress && i % 100 == 0 && EditorUtility.DisplayCancelableProgressBar(
                            "资源引用", sources[i], (float)i / sources.Length))
                        return false;

                    var path = sources[i];
                    var guid = AssetDatabase.AssetPathToGUID(path);
                    if (string.IsNullOrEmpty(guid)) continue;
                    var item = Describe(path);
                    item.dependencies = AssetDatabase.GetDependencies(path, false)
                        .Where(p => p != path && IsProjectAsset(p))
                        .Select(AssetDatabase.AssetPathToGUID).Where(g => !string.IsNullOrEmpty(g))
                        .Distinct().ToList();
                    graph[guid] = item;
                }

                // Keep package or other referenced assets visible even for a scoped scan.
                foreach (var guid in graph.Values.SelectMany(a => a.dependencies).Distinct().ToArray())
                    if (!graph.ContainsKey(guid))
                        graph.Add(guid, Describe(AssetDatabase.GUIDToAssetPath(guid)));

                foreach (var pair in graph)
                    foreach (var dependency in pair.Value.dependencies)
                        graph[dependency].references.Add(pair.Key);

                assetDict = graph;
                return true;
            }
            finally
            {
                if (showProgress) EditorUtility.ClearProgressBar();
            }
        }

        private static bool IsProjectAsset(string path) =>
            path.StartsWith("Assets/", StringComparison.Ordinal) ||
            path.StartsWith("Packages/", StringComparison.Ordinal);

        private static AssetDescription Describe(string path) => new AssetDescription
        {
            name = System.IO.Path.GetFileNameWithoutExtension(path),
            path = path,
            assetDependencyHash = AssetDatabase.GetAssetDependencyHash(path).ToString()
        };

        public void UpdateAssetState(string guid)
        {
            if (!assetDict.TryGetValue(guid, out var item)) return;
            var path = AssetDatabase.GUIDToAssetPath(guid);
            item.state = string.IsNullOrEmpty(path) ? AssetState.MISSING :
                path != item.path || item.assetDependencyHash != AssetDatabase.GetAssetDependencyHash(path).ToString()
                    ? AssetState.CHANGED : AssetState.NORMAL;
        }

        public static string GetInfoByState(AssetState state) => state == AssetState.CHANGED ? "已变化" :
            state == AssetState.MISSING ? "已移除" : "";

        public sealed class AssetDescription
        {
            public string name;
            public string path;
            public string assetDependencyHash;
            public List<string> dependencies = new List<string>();
            public List<string> references = new List<string>();
            public AssetState state;
        }

        public enum AssetState { NORMAL, CHANGED, MISSING }
    }
}
