using System;
using System.Collections.Generic;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>通用变量定义</b>（参数表行）：名字 + 类型（宿主自定义文本）+ 默认值（文本）。
    /// <para>
    /// 供实现了 <see cref="IGraphHost.UseGenericVariables"/> 的宿主（如 AI 状态机）复用通用变量面板：
    /// 解析/格式化由宿主通过 <see cref="IGraphHost.ParseVariables"/> / <see cref="IGraphHost.FormatVariables"/> 提供，
    /// 通用层只负责按 <see cref="GraphVariableTypeOption"/> 渲染编辑控件。动画状态机（默认）仍走其既有专用面板，
    /// 不经过本类型。
    /// </para>
    /// </summary>
    public sealed class GraphVariableDef
    {
        /// <summary>变量名（黑板键）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>变量类型（取值 = <see cref="GraphVariableTypeOption.Value"/> 之一）。</summary>
        public string Type { get; set; } = string.Empty;

        /// <summary>默认值文本（布尔 false/true、数值文本、字符串原样）。</summary>
        public string DefaultValue { get; set; } = string.Empty;
    }

    /// <summary>变量默认值的编辑器种类（由宿主的 <see cref="GraphVariableTypeOption.EditorKind"/> 给出）。</summary>
    public enum GraphVariableEditorKind
    {
        /// <summary>无默认值（如一次性事件）。</summary>
        None,
        /// <summary>布尔（true/false 下拉）。</summary>
        Bool,
        /// <summary>整数输入框。</summary>
        Int,
        /// <summary>浮点输入框。</summary>
        Float,
        /// <summary>文本输入框。</summary>
        String,
    }

    /// <summary>变量类型候选（下拉项）：值 / 显示名 / 新建该类型时的默认值 / 默认值编辑器种类。</summary>
    public sealed class GraphVariableTypeOption
    {
        /// <summary>类型值（落盘/载荷里存这个文本）。</summary>
        public string Value { get; init; } = string.Empty;

        /// <summary>显示名（为空退回 <see cref="Value"/>）。</summary>
        public string Label { get; init; } = string.Empty;

        /// <summary>新建该类型变量时的默认值文本。</summary>
        public string DefaultValue { get; init; } = string.Empty;

        /// <summary>默认值编辑器种类。</summary>
        public GraphVariableEditorKind EditorKind { get; init; } = GraphVariableEditorKind.String;

        /// <summary>显示名（Label 为空时退回 Value）。</summary>
        public string Display => string.IsNullOrEmpty(Label) ? Value : Label;
    }

    /// <summary>
    /// <b>图编辑器宿主契约</b>——通用节点图模块（M1）与具体域（如动画状态机，M2）之间的<b>唯一接口</b>。
    /// <para>
    /// 通用层<b>完全不知道</b>"动画 / 参数 / 过渡"等概念：它只负责节点、端口、连线、布局、框选、缩放与
    /// 序列化骨架；节点的语义（Kind、参数 schema、连线合法性、载荷解释）一律由宿主提供。
    /// 这样同一模块可复用于未来的其它图编辑器（行为树 / 剧情图 / AI 状态机 …）。
    /// </para>
    /// <para>
    /// 本接口新增成员全部带<b>默认实现</b>，保持既有宿主（动画 <c>StateMachineGraphHost</c>）零改动、行为不变。
    /// </para>
    /// </summary>
    public interface IGraphHost
    {
        /// <summary>窗口标题（中文）。</summary>
        string Title { get; }

        /// <summary>可创建的节点种类（用于右键"新建"菜单与节点头着色）。</summary>
        IReadOnlyList<GraphNodeKind> NodeKinds { get; }

        /// <summary>默认节点尺寸（画布单位）。</summary>
        (float Width, float Height) DefaultNodeSize { get; }

        /// <summary>新节点的默认标题前缀（实际标题由 <see cref="SuggestNodeTitle"/> 决定）。</summary>
        string DefaultNodeTitle { get; }

        /// <summary>为新节点建议一个不冲突的标题（如 "State1"、"State2"）。</summary>
        string SuggestNodeTitle(GraphDocument document, GraphNodeKind kind);

        /// <summary>
        /// 连线合法性判定（通用层已先做基础校验：方向 Output→Input、不重复、不悬空）。
        /// 宿主在此追加域规则（如"防环"、"目标状态已有入边"），并给出中文原因用于提示。
        /// </summary>
        bool CanConnect(GraphDocument document, GraphPort from, GraphPort to, out string reason);

        /// <summary>节点被创建后的回调（宿主可写入默认载荷）。</summary>
        void OnNodeCreated(GraphDocument document, GraphNode node);

        /// <summary>节点被重命名后的回调（宿主可同步域数据，如更新过渡的 from/to 引用）。</summary>
        void OnNodeRenamed(GraphDocument document, GraphNode node, string oldTitle);

        /// <summary>节点即将被删除时的回调（宿主可清理引用它的连线/域数据）。</summary>
        void OnNodeDeleted(GraphDocument document, GraphNode node);

        /// <summary>连线创建后的回调。</summary>
        void OnEdgeCreated(GraphDocument document, GraphEdge edge);

        /// <summary>连线删除前的回调。</summary>
        void OnEdgeDeleted(GraphDocument document, GraphEdge edge);

        /// <summary>节点载荷（Payload）变更后的回调（宿主可校验并及时落盘）。</summary>
        void OnPayloadChanged(GraphDocument document, GraphNode node);

        /// <summary>
        /// 域级序列化载荷：通用层在保存时原样写入 <c>payload</c> 段（可为空字符串）。
        /// 例：状态机的"参数表 / 过渡表"等非图结构数据。
        /// </summary>
        string SerializeDomainPayload(GraphDocument document);

        /// <summary>域级反序列化：加载时把 <c>payload</c> 段交回宿主解释（可为空）。</summary>
        void LoadDomainPayload(GraphDocument document, string payload);

        /// <summary>
        /// 节点检查器（侧栏）要显示的参数 schema。返回空数组表示该节点无可配置参数。
        /// </summary>
        IReadOnlyList<GraphParamDef> GetNodeParamSchema(GraphDocument document, GraphNode node);

        /// <summary>连线检查器要显示的参数 schema。</summary>
        IReadOnlyList<GraphParamDef> GetEdgeParamSchema(GraphDocument document, GraphEdge edge);

        /// <summary>
        /// 节点标题栏右侧的短徽标（默认 null = 无）；如 AI 状态机的初始状态显示「● 初始」。
        /// 仅在画布缩放 ≥ 0.55（正文可读阈值）时绘制，不影响节点尺寸/命中。
        /// </summary>
        string? GetNodeBadge(GraphDocument document, GraphNode node) => null;

        /// <summary>
        /// 连线在画布上显示的<b>摘要标签</b>（便于在交叉/重叠的连线中区分目标）。
        /// 返回 null 或空串表示不显示标签。宿主决定摘要内容（如状态机的"触发条件 + 过渡时长"）。
        /// </summary>
        string? GetEdgeSummary(GraphEdge edge);

        /// <summary>
        /// 连线<b>悬停提示</b>（多行文本；默认 null = 不显示）。
        /// <para>
        /// 与 <see cref="GetEdgeSummary"/> 的分工：摘要 = 画布上一行短标签（空间受限）；
        /// 本提示 = 悬停时展示<b>完整</b>信息（全部条件逐条列出），不再受标签宽度限制。
        /// 提供默认实现 ⇒ 既有宿主无需改动。
        /// </para>
        /// </summary>
        string? GetEdgeTooltip(GraphDocument document, GraphEdge edge) => null;

        // ==================== 可选通用化钩子（默认 = 动画状态机既有行为，新宿主按需覆盖） ====================

        /// <summary>
        /// 是否允许「同源 → 同目标」的多条连线（并行过渡）。
        /// <para>默认 false（既有行为：同端点只允许一条，重复连线被拒）；AI 状态机允许同两状态间多条不同条件/优先级的过渡。</para>
        /// </summary>
        bool AllowParallelEdges => false;

        /// <summary>
        /// 自检期本面板的强制窗口矩形（屏幕像素；(X,Y) 为左上角）。
        /// <para>默认 null ⇒ 沿用既有的自检定位（(930,40) 670×840，动画状态机自检依赖）；新宿主可指定互不遮挡的矩形。</para>
        /// </summary>
        (float X, float Y, float Width, float Height)? SelfCheckWindowRect => null;

        /// <summary>
        /// 是否使用<b>通用变量面板</b>（<see cref="GraphVariableDef"/> 驱动的 名字/类型/默认值 列表）。
        /// 默认 false ⇒ 沿用动画状态机专用变量面板（行为与既有自检完全不变）；AI 状态机为 true。
        /// </summary>
        bool UseGenericVariables => false;

        /// <summary>通用变量面板的标题（仅 <see cref="UseGenericVariables"/> 为 true 时显示；为空用 "变量（参数表）"）。</summary>
        string VariablesPanelTitle => "变量（参数表）";

        /// <summary>通用变量类型候选（仅 <see cref="UseGenericVariables"/> 为 true 时有效；顺序即下拉顺序）。</summary>
        IReadOnlyList<GraphVariableTypeOption> VariableTypes => Array.Empty<GraphVariableTypeOption>();

        /// <summary>解析 <see cref="GraphDocument.DomainPayload"/> → 变量表（仅通用变量面板使用；非法项写 warnings 不抛异常）。</summary>
        IReadOnlyList<GraphVariableDef> ParseVariables(string domainPayload, List<string>? warnings = null)
            => Array.Empty<GraphVariableDef>();

        /// <summary>变量表 → <see cref="GraphDocument.DomainPayload"/> 文本（与 <see cref="ParseVariables"/> 互逆）。</summary>
        string FormatVariables(IReadOnlyList<GraphVariableDef> variables) => string.Empty;

        /// <summary>变量声明类型 → 条件行的比较值类型文本（如 Bool/Float/Int/String；默认原样返回）。</summary>
        string ConditionValueTypeForVariable(string variableType) => variableType;

        /// <summary>条件行的比较值类型 → 允许的运算符 Value 列表（来自 <see cref="GraphParamDef.Operators"/>；空 = 不限制）。</summary>
        IReadOnlyList<string> AllowedConditionOperators(string valueType) => Array.Empty<string>();

        /// <summary>收集「条件引用了但未声明」的变量（通用变量面板用；返回 变量名 + 建议类型文本）。
        /// 默认空（动画状态机专用面板自行检查）。</summary>
        IReadOnlyList<(string Name, string SuggestedType)> CollectUndeclaredVariables(GraphDocument document)
            => Array.Empty<(string, string)>();

        /// <summary>一键补建未声明变量（通用变量面板用；返回补建数量；默认 0 = 不支持）。</summary>
        int AddUndeclaredVariables(GraphDocument document, List<string>? warnings = null) => 0;

        /// <summary>变量类型显示名（通用变量面板的"建议类型"提示用；默认原样返回）。</summary>
        string VariableTypeDisplay(string type) => type;

        /// <summary>条件类型对话框是否提供「触发器」条件（默认 true = 动画状态机既有行为；AI 为 false）。</summary>
        bool SupportsTriggerConditions => true;

        /// <summary>条件类型对话框是否提供「动画事件」条件（默认 true = 动画状态机既有行为；AI 为 false）。</summary>
        bool SupportsEventConditions => true;
    }
}
