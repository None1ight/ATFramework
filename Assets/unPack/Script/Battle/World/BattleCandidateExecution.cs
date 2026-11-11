using System;
using System.Runtime.ExceptionServices;

namespace ATFramework.Battle
{
    /// <summary>统一候选内核的内部完成状态；异常与普通拒绝由入口各自适配。</summary>
    internal enum BattleCandidateExecutionStatus
    {
        /// <summary>完整行动及不可变结果已经构造，可以丢弃或整体接纳。</summary>
        Succeeded,
        /// <summary>命令普通拒绝，没有可接纳的数据。</summary>
        CommandRejected,
        /// <summary>类型化内容工作预算不足，允许保留当前决策。</summary>
        ExecutionBudgetExceeded,
        /// <summary>意外内部异常，按原入口故障契约处理。</summary>
        InternalFailure
    }

    /// <summary>只在同步候选调用期间传递可接纳数据；公开预览仅引用其中不可变的 Preview 与 Step。</summary>
    internal sealed class BattleCandidateExecution
    {
        /// <summary>内核完成状态，决定入口是返回拒绝、报告故障还是接纳。</summary>
        internal BattleCandidateExecutionStatus Status { get; }
        /// <summary>成功时的完整独立数据；只有 Submit 能接纳此引用。</summary>
        internal BattleWorldData Data { get; }
        /// <summary>成功时的完整正式结果；其 Preview 同时供 Evaluate 与 Submit 使用。</summary>
        internal SubmitResult Result { get; }
        /// <summary>成功或普通拒绝时的不可变预览。</summary>
        internal BattlePreview Preview { get; }
        /// <summary>内部失败原始异常及栈；不放入对外预览。</summary>
        private readonly ExceptionDispatchInfo exception;

        /// <summary>捕获完整成功候选，并保持尚未接纳的数据与结果绑定。</summary>
        internal BattleCandidateExecution(BattleWorldData data, SubmitResult result)
        {
            Status = BattleCandidateExecutionStatus.Succeeded;
            Data = data;
            Result = result;
            Preview = result.Preview;
        }

        /// <summary>构造普通拒绝或预算拒绝，不持有部分执行数据。</summary>
        internal BattleCandidateExecution(BattlePreview preview, BattleCandidateExecutionStatus status)
        {
            Status = status;
            Preview = preview;
        }

        /// <summary>捕获内部异常供入口恢复原来的异常边界，不接纳部分执行结果。</summary>
        internal BattleCandidateExecution(Exception failure)
        {
            Status = BattleCandidateExecutionStatus.InternalFailure;
            exception = ExceptionDispatchInfo.Capture(failure);
        }

        /// <summary>只恢复意外内部异常；预算和普通拒绝不进入原故障出口。</summary>
        internal void ThrowIfInternalFailure()
        {
            exception?.Throw();
        }
    }
}
