using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using ATFramework.Unity.Battle.Content;
using ATFramework.Unity.Battle.Verification;
using NUnit.Framework;

namespace ATFramework.Battle.Tests
{
    /// <summary>以同一组核心场景核验 Unity Mono 的 Buff、死亡与预算语义。</summary>
    public sealed class BattleBuffUnityTests
    {
        public static IEnumerable<TestCaseData> BuffCases()
        {
            return typeof(BattleBuffScenarios).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(method => method.ReturnType == typeof(void) && method.GetParameters().Length == 0)
                .OrderBy(method => method.Name, StringComparer.Ordinal)
                .Select(method => new TestCaseData(method.Name).SetName("Buff_" + method.Name));
        }

        [TestCaseSource(nameof(BuffCases))]
        public void BuffScenario(string name)
        {
            try
            {
                typeof(BattleBuffScenarios).GetMethod(name).Invoke(null, null);
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            }
        }

        [TestCaseSource(typeof(BattleContentRunScenarios), nameof(BattleContentRunScenarios.Names))]
        public void ActualLubanContentAndRun(string name)
        {
            BattleContentRunScenarios.Run(name, BattleContentResources.Load());
        }
    }
}
