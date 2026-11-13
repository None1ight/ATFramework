using System;
using ATFramework.Tests.BattleExtensions;

internal static class Program
{
    private static void Main()
    {
        BattleExtensionScenarios.RunAll();
        BattlePostProcessorScenarios.RunAll();
        Console.WriteLine("PASS 外部程序集扩展回归；类型化 Processor、旧 handler 和核心/内容/测试分离程序集均已验证。");
    }
}
