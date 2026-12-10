using System.Collections.Generic;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>图编辑器宿主契约</b>——通用节点图模块（M1）与具体域（如动画状态机，M2）之间的<b>唯一接口</b>。
    /// <para>
    /// 通用层<b>完全不知道</b>"动画 / 参数 / 过渡"等概念：它只负责节点、端口、连线、布局、框选、缩放与
    /// 序列化骨架；节点的语义（Kind、参数 schema、连线合法性、载荷解释）一律由宿主提供。
    /// 这样同一模块可复用于未来的其它图编辑器（行为树 / 剧情图 …）。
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

    }
}
