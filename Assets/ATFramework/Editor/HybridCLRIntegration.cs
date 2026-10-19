using System;
using System.IO;
using HybridCLR.Commands;
using HybridCLR.Settings;
using UnityEditor;
using UnityEngine;

namespace ATFramework.Editor
{
    public static class HybridCLRIntegration
    {
        public const string HotUpdateAssemblyName = "ATFramework.HotUpdate";

        [MenuItem("ATFramework/HybridCLR/配置预接入")]
        public static void ConfigurePreview()
        {
            var settings = HybridCLRSettings.instance;
            // 原生运行时尚未兼容本项目 Unity 6.6；不接管当前 Mono 构建。
            settings.enable = false;
            settings.useGlobalIl2cpp = false;
            settings.hotUpdateAssemblyDefinitions = Array.Empty<UnityEditorInternal.AssemblyDefinitionAsset>();
            settings.hotUpdateAssemblies = new[] { HotUpdateAssemblyName };
            HybridCLRSettings.Save();
            Debug.Log("[ATFramework] HybridCLR preview configured; native runtime is not enabled.");
        }

        [MenuItem("ATFramework/HybridCLR/编译热更新 DLL")]
        public static void CompileHotUpdateDlls()
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            CompileDllCommand.CompileDll(target);
            var path = Path.Combine(HybridCLR.SettingsUtil.GetHotUpdateDllsOutputDirByTarget(target),
                HotUpdateAssemblyName + ".dll");
            if (!File.Exists(path))
                throw new FileNotFoundException("未生成热更新程序集，请检查程序集配置。", path);

            Debug.Log($"[ATFramework] Hot-update DLL compiled: {path}");
        }
    }
}
