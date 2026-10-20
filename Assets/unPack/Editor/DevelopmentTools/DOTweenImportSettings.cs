using UnityEditor;
using UnityEngine;

namespace ATFramework.Editor.DevelopmentTools
{
    public static class DOTweenImportSettings
    {
        // Persist importer settings through Unity (including Unity 6.6 metadata upgrades).
        [MenuItem("ATFramework/工具/配置 DOTween 导入")]
        public static void Apply()
        {
            const string root = "Assets/unPack/ThirdParty/Demigiant/DOTween/";
            Configure(root + "DOTween.dll", false);
            Configure(root + "Editor/DOTweenEditor.dll", true);
            AssetDatabase.SaveAssets();
            Debug.Log("[ATFramework] DOTween runtime and Editor imports configured.");
        }

        private static void Configure(string path, bool editorOnly)
        {
            var importer = AssetImporter.GetAtPath(path) as PluginImporter;
            if (!importer) throw new System.InvalidOperationException("未找到插件：" + path);
            importer.SetCompatibleWithAnyPlatform(!editorOnly);
            importer.SetCompatibleWithEditor(true);
            EditorUtility.SetDirty(importer);
            importer.SaveAndReimport();
        }
    }
}
