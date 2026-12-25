using System;

namespace ATFramework.Presentation
{
    /// <summary>
    /// 为 ScriptableObject 或其嵌套可序列化结构的字段声明 Inspector 中文显示名。
    /// 不继承 PropertyAttribute，避免与 Unity 内置的 Range / Min / TextArea / Header 及数组绘制器冲突，
    /// 且不改变序列化字段名与 YAML 资产结构。
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, Inherited = true, AllowMultiple = false)]
    public sealed class InspectorLabelAttribute : Attribute
    {
        /// <summary>Inspector 中显示的中文名称。</summary>
        public string Label
        {
            get;
        }

        /// <summary>可选悬停说明；为空时自动沿用字段上的 Unity TooltipAttribute。</summary>
        public string Tooltip
        {
            get;
        }

        /// <summary>声明字段在 Inspector 中的中文显示标签与可选提示。</summary>
        public InspectorLabelAttribute(string label, string tooltip = null)
        {
            Label = label ?? string.Empty;
            Tooltip = tooltip;
        }
    }
}
