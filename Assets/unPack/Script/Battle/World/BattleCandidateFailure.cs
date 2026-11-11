using System;

namespace ATFramework.Battle
{
    /// <summary>候选边界已识别的失败类别；普通拒绝仍使用既有 BattleRejectCode。</summary>
    public enum BattleCandidateFailureCode
    {
        /// <summary>内容工作预算不足，预览及提交不得使权威战斗故障。</summary>
        ExecutionBudgetExceeded,
        /// <summary>checked 数值计算超界，遵守当前入口的故障契约。</summary>
        ArithmeticOverflow,
        /// <summary>处理器、端口或不变量发生尚未进一步分类的内部异常。</summary>
        InternalFailure
    }

    /// <summary>不可变候选诊断；预算执行器提供预算种类、已用量与上限，边界保留原始消息。</summary>
    public sealed class BattleCandidateFailure
    {
        /// <summary>候选边界可识别的失败类别。</summary>
        public BattleCandidateFailureCode Code { get; }
        /// <summary>执行器给出的诊断；内部异常同时保留异常类型。</summary>
        public string Message { get; }
        /// <summary>超限预算的稳定名称；非预算失败为空。</summary>
        public string BudgetKind { get; }
        /// <summary>执行器报告的预算消耗；非预算失败为空。</summary>
        public long? Used { get; }
        /// <summary>执行器报告的预算上限；非预算失败为空。</summary>
        public long? Limit { get; }
        /// <summary>预算失败的根事件、完整因果链和拒绝位置；非预算异常为空。</summary>
        public BattleBudgetDiagnostic Diagnostic { get; }

        /// <summary>捕获一个失败事实，不保留异常或其他可变对象。</summary>
        internal BattleCandidateFailure(
            BattleCandidateFailureCode code,
            string message,
            string budgetKind = null,
            long? used = null,
            long? limit = null,
            BattleBudgetDiagnostic diagnostic = null
        )
        {
            Code = code;
            Message = message;
            BudgetKind = budgetKind;
            Used = used;
            Limit = limit;
            Diagnostic = diagnostic;
        }

        /// <summary>保留类型化预算诊断，其余异常按溢出或内部失败捕获；不猜测旧异常字符串。</summary>
        internal static BattleCandidateFailure FromException(Exception exception)
        {
            if (exception is BattleBudgetExceededException budget)
            {
                return new BattleCandidateFailure(
                    BattleCandidateFailureCode.ExecutionBudgetExceeded,
                    budget.Message,
                    budget.Diagnostic.Budget,
                    budget.Diagnostic.Attempted,
                    budget.Diagnostic.Limit,
                    budget.Diagnostic
                );
            }

            var code = exception is OverflowException
                ? BattleCandidateFailureCode.ArithmeticOverflow
                : BattleCandidateFailureCode.InternalFailure;
            return new BattleCandidateFailure(code, exception.GetType().Name + ": " + exception.Message);
        }
    }

}
