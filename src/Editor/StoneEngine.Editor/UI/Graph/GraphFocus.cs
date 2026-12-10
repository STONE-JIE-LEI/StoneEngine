namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>连线在<b>聚焦模式</b>下的视觉档位（悬停驱动：相关高亮、无关幽灵化）。</summary>
    public enum GraphEdgeFocus
    {
        /// <summary>常态：完整显示（细线 + 标签）。</summary>
        Normal,

        /// <summary>聚焦：悬停对象本身（悬停边，或与悬停节点相连的边）——加粗提亮。</summary>
        Emphasized,

        /// <summary>幽灵化：与悬停对象无关——大幅降透明度、<b>不绘制标签</b>（标签是主要视觉噪声）。</summary>
        Ghosted,
    }

    /// <summary>
    /// <b>聚焦模式判定（纯函数，无 ImGui 依赖）</b>：按"悬停对象"计算每条连线的视觉档位。
    /// <para>
    /// 设计意图：密集图中"找一条线"的成本主要在<b>排除干扰</b>——把与当前悬停对象无关的元素
    /// 一次性降为背景，视线无需在图上搜索。规则：<br/>
    /// 悬停<b>连线</b> &gt; 悬停<b>节点</b>；被选中的元素不幽灵化（降档为 <see cref="GraphEdgeFocus.Normal"/>，
    /// 保持选中态可见）；无悬停 = 全部常态（选中不触发全局聚焦，避免"只是选中"变成全图变暗）。
    /// </para>
    /// </summary>
    public static class GraphFocus
    {
        /// <summary>
        /// 计算一条连线的聚焦档位。真值表见 ConsoleVerify 的 <c>GRAPHP1</c> 段。
        /// </summary>
        /// <param name="edgeHoverActive">是否正悬停某条连线。</param>
        /// <param name="isHoverEdge">本条是否就是被悬停的连线。</param>
        /// <param name="nodeHoverActive">是否正悬停某个节点。</param>
        /// <param name="touchesHoverNode">本条是否与悬停节点相连（From/To 命中）。</param>
        /// <param name="isSelected">本条是否被选中。</param>
        public static GraphEdgeFocus ResolveEdgeFocus(
            bool edgeHoverActive, bool isHoverEdge,
            bool nodeHoverActive, bool touchesHoverNode,
            bool isSelected)
        {
            if (edgeHoverActive && isHoverEdge) return GraphEdgeFocus.Emphasized;
            if (edgeHoverActive) return isSelected ? GraphEdgeFocus.Normal : GraphEdgeFocus.Ghosted;
            if (nodeHoverActive && touchesHoverNode) return GraphEdgeFocus.Emphasized;
            if (nodeHoverActive) return isSelected ? GraphEdgeFocus.Normal : GraphEdgeFocus.Ghosted;
            return GraphEdgeFocus.Normal;
        }

        /// <summary>该档位下是否绘制摘要标签（幽灵化不画——标签是最主要的视觉噪声源）。</summary>
        public static bool ShowsLabel(GraphEdgeFocus focus) => focus != GraphEdgeFocus.Ghosted;
    }
}
