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
        /// <summary>按稳定名称发现共享核心场景，使每项失败在 Unity 中独立可见。</summary>
        public static IEnumerable<TestCaseData> BuffCases()
        {
            return typeof(BattleBuffScenarios).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(method => method.ReturnType == typeof(void) && method.GetParameters().Length == 0)
                .OrderBy(method => method.Name, StringComparer.Ordinal)
                .Select(method => new TestCaseData(method.Name).SetName("Buff_" + method.Name));
        }

        /// <summary>调用共享场景并展开反射异常，保留实际失败堆栈。</summary>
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

        /// <summary>以 Resources 中真实内容验证跨战斗与重试契约。</summary>
        [TestCaseSource(typeof(BattleContentRunScenarios), nameof(BattleContentRunScenarios.Names))]
        public void ActualLubanContentAndRun(string name)
        {
            BattleContentRunScenarios.Run(name, BattleContentResources.Load());
        }

        /// <summary>复用正式配表技能场景，验证 Unity Mono 与独立运行库结果一致。</summary>
        [TestCaseSource(typeof(BattleDemoBuffScenarios), nameof(BattleDemoBuffScenarios.Names))]
        public void ActualDemoBuffSkills(string name)
        {
            BattleDemoBuffScenarios.Run(name, BattleContentResources.Load());
        }
    }
}
