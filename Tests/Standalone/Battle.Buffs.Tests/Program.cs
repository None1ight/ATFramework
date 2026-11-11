using System;
using System.Linq;
using System.Reflection;
using ATFramework.Battle.Tests;

internal static class Program
{
    private static int Main(string[] arguments)
    {
        var scenarios = typeof(BattleBuffScenarios).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.ReturnType == typeof(void) && method.GetParameters().Length == 0)
            .Where(method => arguments.Length == 0 || arguments.Any(filter =>
                method.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0))
            .OrderBy(method => method.Name, StringComparer.Ordinal)
            .ToArray();
        if (scenarios.Length == 0)
        {
            Console.Error.WriteLine("FAIL 未发现符合条件的 Buff/Reaction 场景。");
            return 2;
        }

        var failures = 0;
        foreach (var scenario in scenarios)
        {
            try
            {
                scenario.Invoke(null, null);
                Console.WriteLine("PASS " + scenario.Name);
            }
            catch (Exception exception)
            {
                failures++;
                var failure = exception is TargetInvocationException invocation
                    ? invocation.InnerException ?? invocation : exception;
                Console.Error.WriteLine("FAIL " + scenario.Name + ": " + failure);
            }
        }

        Console.WriteLine((scenarios.Length - failures) + "/" + scenarios.Length
            + " Buff/Reaction scenarios passed against the current shared Battle sources.");
        return failures == 0 ? 0 : 1;
    }
}
