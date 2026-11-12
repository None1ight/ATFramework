using System;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace ATFramework.Editor.Battle
{
    /// <summary>Builds the isolated sample without changing the user's global Build Settings.</summary>
    public static class BattleDemoBuild
    {
        public static void BuildMacOS()
        {
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { BattleDemoAssets.ScenePath, BattleDemoRegionAssets.TownScenePath,
                    BattleDemoRegionAssets.RuinsScenePath, "Assets/BasePack/Scene/SampleScene.unity" },
                locationPathName = "Builds/ATBattleDemo/ATBattleDemo.app",
                target = BuildTarget.StandaloneOSX,
                options = BuildOptions.Development
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("AT battle sample build failed: " + report.summary.result);
        }
    }
}
