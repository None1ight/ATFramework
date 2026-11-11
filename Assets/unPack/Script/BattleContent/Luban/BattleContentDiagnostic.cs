using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ATFramework.Battle.Content
{
    /// <summary>
    /// 保存导出时确定的 Excel 来源坐标；加载后仅用于追溯，不依赖工作簿继续存在。
    /// 列表及多态字段使用完整字段路径，同一格内的子字段共享单元格地址。
    /// </summary>
    public sealed class BattleContentSource
    {
        /// <summary>不含 Tb 前缀的逻辑表名。</summary>
        public string Table { get; }
        /// <summary>表内稳定记录 ID，不使用可能随排序变化的行号充当身份。</summary>
        public string RecordId { get; }
        /// <summary>包含列表下标、多态类型或子字段的完整路径。</summary>
        public string FieldPath { get; }
        /// <summary>相对内容根目录的工作簿路径。</summary>
        public string Workbook { get; }
        /// <summary>工作簿内的工作表名称。</summary>
        public string Worksheet { get; }
        /// <summary>A1 格式的单元格坐标；没有来源时为空。</summary>
        public string Cell { get; }

        /// <summary>复制坐标字符串，将未提供的来源统一表示为空字符串。</summary>
        public BattleContentSource(string table, string recordId, string fieldPath, string workbook, string worksheet, string cell)
        {
            Table = table ?? "";
            RecordId = recordId ?? "";
            FieldPath = fieldPath ?? "";
            Workbook = workbook ?? "";
            Worksheet = worksheet ?? "";
            Cell = cell ?? "";
        }
    }

    /// <summary>一次结构或冻结校验失败的只读事实，供 CLI 报告和 Unity 加载错误展示。</summary>
    public sealed class BattleContentDiagnostic
    {
        /// <summary>稳定错误码，调用方可据此分类，无须解析中文消息。</summary>
        public string Code { get; }
        /// <summary>错误所属的逻辑表名。</summary>
        public string Table { get; }
        /// <summary>错误所属的稳定记录 ID。</summary>
        public string RecordId { get; }
        /// <summary>错误发生处的完整字段路径。</summary>
        public string FieldPath { get; }
        /// <summary>从使用方到错误引用或环路的有序链；构造时复制，之后不可修改。</summary>
        public IReadOnlyList<string> ReferenceChain { get; }
        /// <summary>说明拒绝原因及当前适配边界的中文消息。</summary>
        public string Message { get; }
        /// <summary>相对内容根目录的工作簿路径。</summary>
        public string Workbook { get; }
        /// <summary>错误所属的工作表名称。</summary>
        public string Worksheet { get; }
        /// <summary>错误所属的 A1 单元格坐标。</summary>
        public string Cell { get; }

        /// <summary>捕获来源和引用链快照，避免调用方后来修改输入列表影响诊断。</summary>
        public BattleContentDiagnostic(string code, BattleContentSource source, string message, IEnumerable<string> referenceChain)
        {
            Code = code;
            Table = source.Table;
            RecordId = source.RecordId;
            FieldPath = source.FieldPath;
            Workbook = source.Workbook;
            Worksheet = source.Worksheet;
            Cell = source.Cell;
            Message = message;
            ReferenceChain = new ReadOnlyCollection<string>(new List<string>(referenceChain));
        }

        /// <summary>生成同时包含稳定字段路径和 Excel 单元格的单行诊断。</summary>
        public override string ToString()
        {
            return Code + " " + Table + "/" + RecordId + "/" + FieldPath
                + " " + Workbook + ":" + Worksheet + "!" + Cell + ": " + Message;
        }
    }

    /// <summary>加载或冻结失败时携带全部已发现诊断；失败内容不能用于创建战斗。</summary>
    public sealed class BattleContentLoadException : Exception
    {
        /// <summary>按校验发现顺序保存的只读错误快照。</summary>
        public IReadOnlyList<BattleContentDiagnostic> Diagnostics { get; }

        /// <summary>复制外部诊断集合，再以首条诊断作为异常消息。</summary>
        public BattleContentLoadException(IEnumerable<BattleContentDiagnostic> diagnostics)
            : this(new List<BattleContentDiagnostic>(diagnostics))
        {
        }

        /// <summary>接管本异常独占的列表；空集合仍返回明确的准备失败消息。</summary>
        private BattleContentLoadException(List<BattleContentDiagnostic> diagnostics)
            : base(diagnostics.Count == 0 ? "内容准备失败" : diagnostics[0].ToString())
        {
            Diagnostics = new ReadOnlyCollection<BattleContentDiagnostic>(diagnostics);
        }
    }
}
