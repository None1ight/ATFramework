using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace ATFramework.Editor
{
    /// <summary>开发时避免方法内联；无界面测试和构建时避免工具打开窗口。</summary>
    [InitializeOnLoad]
    internal static class HotReloadEditorEnvironment
    {
        // Hot Reload 1.13.25 的正常停用开关；不涉及授权状态。
        private const string DeactivateKey = "HotReloadWindow.DeactivateHotReload";
        private const string SnapshotKey = "ATFramework.HotReload.BatchPreferencesCaptured";
        private const string DebugKey = "ATFramework.HotReload.DebugConfigured";

        static HotReloadEditorEnvironment()
        {
            if (Application.isBatchMode)
            {
                SuppressBatchStartup();
                EditorApplication.quitting += RestorePreferences;
                return;
            }

            // 只在编辑器会话启动时配置，不在用户运行中切换优化模式。
            if (SessionState.GetBool(DebugKey, false)) return;
            SessionState.SetBool(DebugKey, true);
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (CompilationPipeline.codeOptimization != CodeOptimization.Debug)
                    CompilationPipeline.codeOptimization = CodeOptimization.Debug;
                Debug.Log("[ATFramework] Hot Reload development mode: " + CompilationPipeline.codeOptimization);
            };
        }

        private static void SuppressBatchStartup()
        {
            if (!SessionState.GetBool(SnapshotKey, false))
            {
                SessionState.SetBool(SnapshotKey, true);
                SessionState.SetBool(SnapshotKey + ".HasValue", EditorPrefs.HasKey(DeactivateKey));
                SessionState.SetBool(SnapshotKey + ".Value", EditorPrefs.GetBool(DeactivateKey));
            }
            EditorPrefs.SetBool(DeactivateKey, true);
        }

        private static void RestorePreferences()
        {
            if (!SessionState.GetBool(SnapshotKey, false)) return;
            // 仅在开关仍为本次临时值时恢复。
            if (EditorPrefs.GetBool(DeactivateKey))
            {
                if (SessionState.GetBool(SnapshotKey + ".HasValue", false))
                    EditorPrefs.SetBool(DeactivateKey, SessionState.GetBool(SnapshotKey + ".Value", false));
                else EditorPrefs.DeleteKey(DeactivateKey);
            }
            SessionState.SetBool(SnapshotKey, false);
        }
    }
}
