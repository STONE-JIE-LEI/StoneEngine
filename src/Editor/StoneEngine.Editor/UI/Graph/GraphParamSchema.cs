using System.Collections.Generic;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>参数定义</b>（schema）：描述"某个上下文里可配置的一项"。
    /// 通用层的参数编辑 UI 完全由它驱动——宿主（如状态机）只需给出 schema。
    /// </summary>
    public sealed class GraphParamDef
    {
        /// <summary>参数名（唯一；作为 Payload 中的键）。</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>显示名（中文；为空则显示 <see cref="Name"/>）。</summary>
        public string Label { get; init; } = string.Empty;

        /// <summary>值种类。</summary>
        public GraphParamKind Kind { get; init; } = GraphParamKind.String;

        /// <summary>默认值（按 <see cref="Kind"/> 解释；Bool/Int/Float 用数值，String/Enum/Asset 用文本）。</summary>
        public string Default { get; init; } = string.Empty;

        /// <summary>数值下界（仅 Int / Float 有效）。</summary>
        public float Min { get; init; } = float.NegativeInfinity;

        /// <summary>数值上界（仅 Int / Float 有效）。</summary>
        public float Max { get; init; } = float.PositiveInfinity;

        /// <summary>枚举候选（仅 <see cref="GraphParamKind.Enum"/> 有效）。</summary>
        public IReadOnlyList<GraphEnumOption> EnumOptions { get; init; } = System.Array.Empty<GraphEnumOption>();

        /// <summary>条件行的「变量类型」候选（仅 <see cref="GraphParamKind.ConditionList"/> 有效）。</summary>
        public IReadOnlyList<GraphEnumOption> ValueTypes { get; init; } = System.Array.Empty<GraphEnumOption>();

        /// <summary>条件行的「逻辑运算符」候选（仅 <see cref="GraphParamKind.ConditionList"/> 有效）。</summary>
        public IReadOnlyList<GraphEnumOption> Operators { get; init; } = System.Array.Empty<GraphEnumOption>();

        /// <summary>事件条件的「作用对象」候选（前置动画 / 当前动画）。</summary>
        public IReadOnlyList<GraphEnumOption> EventScopes { get; init; } = System.Array.Empty<GraphEnumOption>();

        /// <summary>事件条件的「事件」候选（剪辑开始 / 剪辑结束 / 循环一轮结束 / 命名剪辑事件）。</summary>
        public IReadOnlyList<GraphEnumOption> BuiltinEvents { get; init; } = System.Array.Empty<GraphEnumOption>();

        /// <summary>
        /// 条件行「无需值」的运算符取值（仅 <see cref="GraphParamKind.ConditionList"/> 有效）：
        /// 行 <c>Mode</c> 命中本清单时，值编辑器隐藏、摘要只显示「变量 + 运算符」（如 AI 的 IsTrue/IsFalse/IsSet/IsNotSet）。
        /// 空 = 所有运算符都带比较值（动画状态机既有行为）。
        /// </summary>
        public IReadOnlyList<string> ValueOptionalModes { get; init; } = System.Array.Empty<string>();

        /// <summary>
        /// 资产参数的<b>资源种类</b>（仅 <see cref="GraphParamKind.Asset"/> 有效）：
        /// 面板据此查 <see cref="Data.AssetEditorRegistry"/> 决定是否在��拉右侧显示「编辑」按钮。
        /// 默认 <c>Other</c>（无编辑视图 ⇒ 不显示按钮）。
        /// </summary>
        public Data.AssetCatalog.AssetKind AssetKind { get; init; } = Data.AssetCatalog.AssetKind.Other;

        /// <summary>提示文本（悬停显示；可为空）。</summary>
        public string Tooltip { get; init; } = string.Empty;

        /// <summary>显示名（Label 为空时退回 Name）。</summary>
        public string Display => string.IsNullOrEmpty(Label) ? Name : Label;
    }

    /// <summary>枚举候选（值 + 显示名）。</summary>
    public sealed class GraphEnumOption
    {
        /// <summary>值（落盘文本）。</summary>
        public string Value { get; init; } = string.Empty;

        /// <summary>显示名（中文）。</summary>
        public string Label { get; init; } = string.Empty;

        /// <summary>显示名（Label 为空时退回 Value）。</summary>
        public string Display => string.IsNullOrEmpty(Label) ? Value : Label;
    }
}
