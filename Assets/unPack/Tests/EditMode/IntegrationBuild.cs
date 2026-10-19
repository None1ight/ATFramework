using System;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace ATFramework.Tests
{
    /// <summary>命令行构建入口，验证 QF 的 Editor 依赖不会进入 Player。</summary>
    public static class IntegrationBuild
    {
        public static void BuildMacOS()
        {
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/BasePack/Scene/SampleScene.unity" },
                locationPathName = "Builds/QFrameworkSmoke/ATFramework.app",
                target = BuildTarget.StandaloneOSX,
                options = BuildOptions.Development
            });

            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException($"QFramework smoke build failed: {report.summary.result}");
        }
    }
}
