using System;
using System.IO;
using System.Linq;
using ATFramework.Battle.Content;
using ATFramework.Unity.Battle.Verification;

/// <summary>独立进程加载正式字节，并分别报告 Run 与 Demo Buff 的共享场景。</summary>
internal static class Program
{
    /// <summary>每个场景重新加载冻结目录；任何场景失败均返回非零进程码。</summary>
    private static int Main(string[] arguments)
    {
        var directory = arguments.Length == 0
            ? Path.GetFullPath("Assets/unPack/Script/BattleContent/Generated/Resources/BattleContent")
            : Path.GetFullPath(arguments[0]);
        var failed = 0;
        var names = BattleContentRunScenarios.Names
            .Concat(BattleDemoBuffScenarios.Names)
            .Concat(BattleDualTimelineDemoScenarios.Names)
            .ToArray();
        foreach (var name in names)
        {
            try
            {
                var content = BattleContentLoader.Load(table => File.ReadAllBytes(Path.Combine(directory, table + ".bytes")));
                if (BattleDemoBuffScenarios.Names.Contains(name))
                {
                    BattleDemoBuffScenarios.Run(name, content);
                }
                else if (BattleDualTimelineDemoScenarios.Names.Contains(name))
                {
                    BattleDualTimelineDemoScenarios.Run(name, content);
                }
                else
                {
                    BattleContentRunScenarios.Run(name, content);
                }
                Console.WriteLine("PASS " + name + " content=" + content.ContentHash);
            }
            catch (Exception exception)
            {
                failed++;
                Console.Error.WriteLine("FAIL " + name + ": " + exception);
            }
        }

        Console.WriteLine((names.Length - failed) + "/"
            + names.Length + " real-content Run, Demo Buff and Dual-Timeline integration scenarios passed.");
        return failed == 0 ? 0 : 1;
    }
}
