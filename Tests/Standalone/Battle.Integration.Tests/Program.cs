using System;
using System.IO;
using ATFramework.Battle.Content;
using ATFramework.Unity.Battle.Verification;

internal static class Program
{
    private static int Main(string[] arguments)
    {
        var directory = arguments.Length == 0
            ? Path.GetFullPath("Assets/unPack/Script/BattleContent/Generated/Resources/BattleContent")
            : Path.GetFullPath(arguments[0]);
        var failed = 0;
        foreach (var name in BattleContentRunScenarios.Names)
        {
            try
            {
                var content = BattleContentLoader.Load(table => File.ReadAllBytes(Path.Combine(directory, table + ".bytes")));
                BattleContentRunScenarios.Run(name, content);
                Console.WriteLine("PASS " + name + " content=" + content.ContentHash);
            }
            catch (Exception exception)
            {
                failed++;
                Console.Error.WriteLine("FAIL " + name + ": " + exception);
            }
        }

        Console.WriteLine((BattleContentRunScenarios.Names.Length - failed) + "/"
            + BattleContentRunScenarios.Names.Length + " real-content Run integration scenarios passed.");
        return failed == 0 ? 0 : 1;
    }
}
