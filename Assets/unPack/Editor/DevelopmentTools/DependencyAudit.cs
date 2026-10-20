using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ATFramework.Editor.DevelopmentTools
{
    // Adapted from hwgamemain DependenceChecker.cs. Selected folders form one boundary.
    public static class DependencyAudit
    {
        [MenuItem("Assets/ATFramework/检查目录外部依赖", false, 26)]
        public static void CheckSelection()
        {
            var dependencies = FindExternalDependencies(Selection.assetGUIDs.Select(AssetDatabase.GUIDToAssetPath));
            Debug.Log(dependencies.Length == 0 ? "[ATFramework] 未发现目录外部依赖。动态加载路径需另查。" :
                "[ATFramework] 目录外部依赖（不等同于违规引用）：\n" + string.Join("\n", dependencies));
        }

        [MenuItem("Assets/ATFramework/检查目录外部依赖", true)]
        private static bool ValidateSelection() => Selection.assetGUIDs
            .Select(AssetDatabase.GUIDToAssetPath).Any(AssetDatabase.IsValidFolder);

        public static bool IsWithinFolder(string assetPath, string folder)
        {
            folder = folder.Replace('\\', '/').TrimEnd('/');
            assetPath = assetPath.Replace('\\', '/');
            return assetPath.Equals(folder, StringComparison.Ordinal) ||
                   assetPath.StartsWith(folder + "/", StringComparison.Ordinal);
        }

        public static string[] FindExternalDependencies(IEnumerable<string> selectedFolders)
        {
            var folders = selectedFolders.Select(p => p.Replace('\\', '/').TrimEnd('/'))
                .Where(AssetDatabase.IsValidFolder).Distinct().ToArray();
            if (folders.Length == 0) throw new ArgumentException("请至少选择一个资源目录。", nameof(selectedFolders));
            return AssetDatabase.FindAssets("", folders).Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !AssetDatabase.IsValidFolder(p))
                .SelectMany(p => AssetDatabase.GetDependencies(p, true))
                .Where(p => !folders.Any(folder => IsWithinFolder(p, folder)))
                .Distinct().OrderBy(p => p, StringComparer.Ordinal).ToArray();
        }
    }
}
