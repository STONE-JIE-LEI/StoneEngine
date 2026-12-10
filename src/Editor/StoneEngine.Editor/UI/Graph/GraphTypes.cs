using System.Collections.Generic;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>端口方向：连线只能 <see cref="Output"/> → <see cref="Input"/>。</summary>
    public enum GraphPortIO
    {
        /// <summary>输入端口（节点左侧）。</summary>
        Input,

        /// <summary>输出端口（节点右侧）。</summary>
        Output,
    }

    /// <summary>参数值种类（用于 schema 驱动的参数编辑 UI）。</summary>
    public enum GraphParamKind
    {
        Bool,
        Int,
        Float,
        String,
        /// <summary>枚举（取值来自 <see cref="GraphParamDef.EnumOptions"/>）。</summary>
        Enum,
        /// <summary>资产引用（取值是资产名；由宿主决定候选清单）。</summary>
        Asset,
        /// <summary>
        /// <b>条件列表</b>：可新建/删除的「模板行」列表，每行 = 变量类型 + 变量名称 + 逻辑运算符 + 值。
        /// 取值候选来自 <see cref="GraphParamDef.ValueTypes"/> / <see cref="GraphParamDef.Operators"/>；
        /// 载荷格式见 <see cref="GraphConditionList"/>。
        /// </summary>
        ConditionList,
    }

    /// <summary>
    /// <b>节点种类</b>（由 <see cref="IGraphHost"/> 提供）：用于建立节点时选择、以及节点头着色。
    /// 例：动画状态机只有一种 Kind（"state"），未来混合树可作为新 Kind 注入而不改通用层。
    /// </summary>
    public sealed class GraphNodeKind
    {
        /// <summary>稳定标识（落盘用；小写英文）。</summary>
        public string Id { get; init; } = "node";

        /// <summary>显示名（中文）。</summary>
        public string Label { get; init; } = "节点";

        /// <summary>节点头部颜色（ImGui 的 ABGR 打包）。</summary>
        public uint HeaderColor { get; init; } = 0xFF6B8E23u;

        /// <summary>是否带输入端口。</summary>
        public bool HasInput { get; init; } = true;

        /// <summary>是否带输出端口。</summary>
        public bool HasOutput { get; init; } = true;
    }

    /// <summary>
    /// <b>节点</b>：坐标与尺寸均为<b>画布坐标</b>（经 <see cref="GraphCanvas"/> 换算到屏幕）。
    /// <see cref="Payload"/> 存放域数据（JSON 文本）——通用层不解释它，语义由 <see cref="IGraphHost"/> 提供。
    /// </summary>
    public sealed class GraphNode
    {
        /// <summary>唯一标识（GUID 字符串）。</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>节点种类标识（对应 <see cref="GraphNodeKind.Id"/>）。</summary>
        public string Kind { get; set; } = "node";

        /// <summary>标题（显示名；主机可要求唯一）。</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>画布 X。</summary>
        public float X { get; set; }

        /// <summary>画布 Y。</summary>
        public float Y { get; set; }

        /// <summary>宽度（画布单位）。</summary>
        public float Width { get; set; } = 168f;

        /// <summary>高度（画布单位）。</summary>
        public float Height { get; set; } = 74f;

        /// <summary>是否被选中（多选时为 true）。</summary>
        public bool IsSelected { get; set; }

        /// <summary>域载荷（JSON 文本；由宿主解释，通用层原样存取）。</summary>
        public string Payload { get; set; } = string.Empty;

        /// <summary>画布矩形（左、上、右、下）。</summary>
        public (float Left, float Top, float Right, float Bottom) Bounds
            => (X, Y, X + Width, Y + Height);

        /// <summary>画布中心点。</summary>
        public (float X, float Y) Center => (X + Width * 0.5f, Y + Height * 0.5f);
    }

    /// <summary>端口引用（节点 + 方向 + 序号；本轮每个方向各 1 个端口）。</summary>
    public readonly record struct GraphPort(string NodeId, GraphPortIO IO, int Index);

    /// <summary><b>连线</b>：输出端口 → 输入端口。</summary>
    public sealed class GraphEdge
    {
        /// <summary>源节点 Id。</summary>
        public string FromNode { get; set; } = string.Empty;

        /// <summary>源节点的输出端口序号。</summary>
        public int FromPort { get; set; }

        /// <summary>目标节点 Id。</summary>
        public string ToNode { get; set; } = string.Empty;

        /// <summary>目标节点的输入端口序号。</summary>
        public int ToPort { get; set; }

        /// <summary>是否被选中。</summary>
        public bool IsSelected { get; set; }

        /// <summary>域载荷（JSON 文本；与节点同款，供连线的参数使用，如过渡时长/条件）。</summary>
        public string Payload { get; set; } = string.Empty;

        /// <summary>结构相等判定（用于去重与删除）。</summary>
        public bool SameAs(GraphEdge other)
            => other != null
               && FromNode == other.FromNode && FromPort == other.FromPort
               && ToNode == other.ToNode && ToPort == other.ToPort;
    }
}
