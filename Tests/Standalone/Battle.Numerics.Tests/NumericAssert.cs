using System;
using System.Collections.Generic;

namespace ATFramework.Tests.BattleNumerics
{
    /// <summary>独立 runner 的最小断言，任何不一致都会终止并返回非零。</summary>
    internal static class NumericAssert
    {
        /// <summary>当前进程实际执行的断言数量。</summary>
        internal static int Assertions { get; private set; }

        /// <summary>比较值或异常分类，失败时保留场景说明。</summary>
        internal static void Equal<TValue>(TValue expected, TValue actual, string message)
        {
            Assertions++;
            if (!EqualityComparer<TValue>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException(message + ": expected=" + expected + ", actual=" + actual);
            }
        }

        /// <summary>要求条件成立，并纳入断言计数。</summary>
        internal static void True(bool condition, string message)
        {
            Equal(true, condition, message);
        }

        /// <summary>仅供米制 double 的浮点误差检查，整数数学禁止使用此容差。</summary>
        internal static void Near(double expected, double actual, string message)
        {
            Assertions++;
            if (Math.Abs(expected - actual) > 1e-12 * Math.Max(1, Math.Abs(expected)))
            {
                throw new InvalidOperationException(message + ": expected=" + expected + ", actual=" + actual);
            }
        }

        /// <summary>要求在调用边界拒绝输入；错误异常类型会原样传播。</summary>
        internal static TException Throws<TException>(Action action, string message) where TException : Exception
        {
            Assertions++;
            try
            {
                action();
            }
            catch (TException exception)
            {
                return exception;
            }

            throw new InvalidOperationException(message + ": expected " + typeof(TException).Name);
        }
    }
}
