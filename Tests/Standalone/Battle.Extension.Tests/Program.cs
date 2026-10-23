using System;
using ATFramework.Tests.BattleExtensions;

internal static class Program
{
    private static void Main()
    {
        BattleExtensionScenarios.RunAll();
        Console.WriteLine("PASS 外部程序集扩展回归；核心、内容和测试分别编译。");
    }
}
