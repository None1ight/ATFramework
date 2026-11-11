using System;

namespace ATFramework.Battle
{
    /// <summary>属性定义的原始内容坐标；无法取得的工作簿或单元格保持空值，不猜测位置。</summary>
    public sealed class BattleAttributeCoordinate
    {
        /// <summary>领域表名。</summary>
        public string Table { get; }
        /// <summary>稳定记录 ID。</summary>
        public string RecordId { get; }
        /// <summary>包含数组下标的完整字段路径。</summary>
        public string FieldPath { get; }
        /// <summary>原始工作簿；未提供时为空。</summary>
        public string Workbook { get; }
        /// <summary>原始工作表；未提供时为空。</summary>
        public string Worksheet { get; }
        /// <summary>可取得的单元格坐标；未提供时为空。</summary>
        public string Cell { get; }

        /// <summary>冻结一条来源坐标；坐标本身不参与贡献所有权。</summary>
        public BattleAttributeCoordinate(
            string table,
            string recordId,
            string fieldPath,
            string workbook = "",
            string worksheet = "",
            string cell = "")
        {
            Table = table ?? "";
            RecordId = recordId ?? "";
            FieldPath = fieldPath ?? "";
            Workbook = workbook ?? "";
            Worksheet = worksheet ?? "";
            Cell = cell ?? "";
        }

        /// <summary>返回适合环路链的坐标，保留完整字段路径。</summary>
        public override string ToString()
        {
            var record = string.IsNullOrEmpty(Table) ? RecordId : Table + "/" + RecordId;
            var field = string.IsNullOrEmpty(FieldPath) ? record : record + "/" + FieldPath;
            if (string.IsNullOrEmpty(Workbook) && string.IsNullOrEmpty(Worksheet) && string.IsNullOrEmpty(Cell))
            {
                return field;
            }

            return field + " [" + Workbook + "/" + Worksheet + "/" + Cell + "]";
        }
    }

    /// <summary>统一整数与米制属性的单位和默认合法范围。</summary>
    internal static class BattleAttributeSchema
    {
        internal const int IntegerCount = 9;
        internal const int AttributeCount = 11;

        /// <summary>拒绝未定义的枚举值，包括伪造的当前资源属性。</summary>
        internal static void Validate(BattleAttributeId attribute)
        {
            if ((int)attribute < 0 || (int)attribute >= AttributeCount)
            {
                throw new ArgumentOutOfRangeException(nameof(attribute), "未知属性或当前资源不允许成为属性依赖");
            }
        }

        /// <summary>判断属性是否使用米制浮点值。</summary>
        internal static bool IsMetres(BattleAttributeId attribute)
        {
            Validate(attribute);
            return (int)attribute >= IntegerCount;
        }

        /// <summary>取得 C09 的默认整数下限。</summary>
        internal static int Minimum(BattleAttributeId attribute)
        {
            if (IsMetres(attribute))
            {
                throw new ArgumentException("米制属性没有整数下限", nameof(attribute));
            }

            if (attribute == BattleAttributeId.MaxHp || attribute == BattleAttributeId.Speed)
            {
                return 1;
            }

            return attribute == BattleAttributeId.CritMultiplier ? BattleAttributeMath.BasisPoints : 0;
        }

        /// <summary>取得 C09 的默认整数上限。</summary>
        internal static int Maximum(BattleAttributeId attribute)
        {
            Validate(attribute);
            return attribute == BattleAttributeId.CritRate ? BattleAttributeMath.BasisPoints : int.MaxValue;
        }

        /// <summary>在准备阶段拒绝 NaN、Infinity 和负米制基础值。</summary>
        internal static void ValidateMetres(double value, string parameterName, bool allowNegative)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || (!allowNegative && value < 0))
            {
                throw new ArgumentOutOfRangeException(parameterName, "米制值必须有限，基础值不得为负");
            }
        }
    }
}
