using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>图渲染</b>：网格、连线（贝塞尔）、节点（圆角框 + 头色 + 标题 + 端口）、选中高亮、连线预览、框选矩形。
    /// 全部为静态绘制函数（输入 <see cref="ImDrawListPtr"/> + 画布状态），不持有状态。
    /// </summary>
    public static class GraphRenderer
    {
        /// <summary>端口圆半径（画布单位 → 屏幕时乘 zoom）。</summary>
        public const float PortRadius = 5f;

        private static readonly uint ColGrid = 0x22FFFFFFu;
        private static readonly uint ColGridMajor = 0x38FFFFFFu;
        private static readonly uint ColEdge = 0xFFB0B0B0u;
        private static readonly uint ColEdgeSelected = 0xFFFFD040u;
        /// <summary>聚焦高亮（悬停相关）：近白加粗。</summary>
        private static readonly uint ColEdgeEmphasis = 0xFFF0F0F0u;
        /// <summary>幽灵化（与悬停对象无关）：≈19% 透明度、细线、不画标签。</summary>
        private static readonly uint ColEdgeGhost = 0x30B0B0B0u;
        private static readonly uint ColNodeBg = 0xF0202020u;
        private static readonly uint ColNodeBorder = 0xFF808080u;
        private static readonly uint ColNodeBorderSelected = 0xFFFFD040u;
        private static readonly uint ColText = 0xFFF0F0F0u;
        private static readonly uint ColTextDim = 0xFFB0B0B0u;
        private static readonly uint ColPort = 0xFF60C0FFu;
        private static readonly uint ColPortHot = 0xFFFFD040u;
        /// <summary>隐式端口（方位尚无槽位时的可起拖 / 可落线提示）——低饱和暗色，与实槽圆点区分。</summary>
        private static readonly uint ColPortIdle = 0xFF826446u;
        private static readonly uint ColValid = 0xFF66DD66u;
        private static readonly uint ColInvalid = 0xFF6666DDu;

        /// <summary>画布矩形 → 屏幕矩形（左上 + 右下）。</summary>
        public static (Vector2 Min, Vector2 Max) NodeScreenRect(GraphRect rect, GraphCanvas canvas, Vector2 origin)
            => (canvas.CanvasToScreen(new Vector2(rect.X, rect.Y), origin),
                canvas.CanvasToScreen(new Vector2(rect.Right, rect.Bottom), origin));

        /// <summary>
        /// <b>画布口径文本度量（P2 统一几何的口径真源）</b>：把 P1 的屏幕公式折算回画布单位（÷ zoom）。
        /// 渲染侧乘 zoom 得屏幕值、路由侧直接用画布值——两侧同源 ⇒「画出来的」与「点得到的」严格一致
        /// （P1 遗留的"端口按数据高、卡片按内容高"偏差由此消除）。
        /// </summary>
        public static GraphNodeMetrics BuildMetrics(float zoom)
        {
            float z = MathF.Max(0.01f, zoom);
            float baseFontSize = ImGuiNET.ImGui.GetFontSize();
            float fontScreen = Math.Clamp(baseFontSize * z, 10f, 24f);
            float textScale = fontScreen / baseFontSize;
            float lineHScreen = (ImGuiNET.ImGui.GetTextLineHeight() + 5f) * textScale;
            return new GraphNodeMetrics(
                lineHeight: lineHScreen / z,
                headerHeight: MathF.Max(4f / z, 22f),
                padX: 8f,
                padY: 4f,
                minWrapWidth: 16f / z,
                measure: s => ImGuiNET.ImGui.CalcTextSize(s).X * textScale / z);
        }

        /// <summary>网格（随缩放分级的点阵/线格）。</summary>
        public static void DrawGrid(ImDrawListPtr dl, GraphCanvas canvas, Vector2 origin, Vector2 size, Vector2 panOffset)
        {
            const float baseStep = 32f;
            float step = baseStep * canvas.Zoom;
            if (step < 8f) step *= 4f;   // 过密时降级

            float startX = MathF.IEEERemainder(canvas.Pan.X + panOffset.X, step);
            float startY = MathF.IEEERemainder(canvas.Pan.Y + panOffset.Y, step);

            for (float x = startX; x < size.X; x += step)
                dl.AddLine(new Vector2(origin.X + x, origin.Y), new Vector2(origin.X + x, origin.Y + size.Y), ColGrid);
            for (float y = startY; y < size.Y; y += step)
                dl.AddLine(new Vector2(origin.X, origin.Y + y), new Vector2(origin.X + size.X, origin.Y + y), ColGrid);

            // 原点十字（画布 0,0）
            var originScreen = canvas.CanvasToScreen(Vector2.Zero, origin);
            if (originScreen.X > origin.X - 400 && originScreen.X < origin.X + size.X + 400)
            {
                dl.AddLine(new Vector2(originScreen.X, origin.Y), new Vector2(originScreen.X, origin.Y + size.Y), ColGridMajor);
                dl.AddLine(new Vector2(origin.X, originScreen.Y), new Vector2(origin.X + size.X, originScreen.Y), ColGridMajor);
            }
        }

        /// <summary>
        /// 连线（<b>正交圆角折线</b>；<b>聚焦模式</b>：悬停相关加粗高亮、无关幽灵化；视口裁剪）。
        /// <para>
        /// P2：① 形态从贝塞尔改为"横平竖直 + 8px 圆角"（路由来自 <paramref name="layout"/>，与命中同源）；
        /// ② 同一对「源 → 目标」的多条过渡<b>聚合为一条线</b> + "N 条"徽标（数据仍是多条边）；
        /// ③ 徽标不受 <c>zoom &lt; 0.55</c> 的标签门限影响（低缩放下保护结构信息）。
        /// </para>
        /// </summary>
        /// <param name="layout">当帧布局快照（折线 / 锚点 / 聚合组）。</param>
        /// <param name="size">画布区域尺寸（裁剪用）。</param>
        /// <param name="hoverNodeId">当前悬停节点 Id（null = 无）——其全部进出边视为"活跃"。</param>
        /// <param name="hoverEdge">当前悬停连线（null = 无）——优先于节点悬停。</param>
        public static void DrawEdges(ImDrawListPtr dl, GraphDocument doc, IGraphHost host, GraphCanvas canvas,
            GraphSceneLayout layout, Vector2 origin, Vector2 size, string? hoverNodeId, GraphEdge? hoverEdge)
        {
            float zoom = canvas.Zoom;
            bool edgeHoverActive = hoverEdge != null;
            bool nodeHoverActive = !string.IsNullOrEmpty(hoverNodeId);
            // 本帧已占用的标签/徽标矩形（屏幕坐标）：后画的标签与之重叠时向下错开（多过渡/反向过渡的标签不再叠字）。
            var occupiedLabels = new List<(float X0, float Y0, float X1, float Y1)>();

            foreach (var route in layout.Routes)
            {
                var edge = route.Edge;
                var pts = route.Path;
                if (pts.Count < 2) continue;

                // —— 视口粗裁剪（折线包围盒；标签/徽标外扩 64px）——
                var bbMin = pts[0];
                var bbMax = pts[0];
                for (int i = 1; i < pts.Count; i++)
                {
                    bbMin = Vector2.Min(bbMin, pts[i]);
                    bbMax = Vector2.Max(bbMax, pts[i]);
                }
                var bbMinS = canvas.CanvasToScreen(bbMin, origin);
                var bbMaxS = canvas.CanvasToScreen(bbMax, origin);
                const float cullPad = 64f;
                if (bbMaxS.X < origin.X - cullPad || bbMinS.X > origin.X + size.X + cullPad ||
                    bbMaxS.Y < origin.Y - cullPad || bbMinS.Y > origin.Y + size.Y + cullPad)
                    continue;

                // —— 聚焦判定（纯函数；真值表见 ConsoleVerify GRAPHP1 段）——
                // 聚合组口径：组内任一条选中 ⇒ 整条线按选中渲染（否则"选中的过渡在视觉上消失"）。
                bool anySelected = route.AnySelected;
                bool touchesHoverNode = nodeHoverActive
                    && (string.Equals(edge.FromNode, hoverNodeId, StringComparison.Ordinal)
                        || string.Equals(edge.ToNode, hoverNodeId, StringComparison.Ordinal));
                var focus = GraphFocus.ResolveEdgeFocus(edgeHoverActive, ReferenceEquals(edge, hoverEdge),
                    nodeHoverActive, touchesHoverNode, anySelected);

                uint col;
                float width;
                switch (focus)
                {
                    case GraphEdgeFocus.Emphasized: col = ColEdgeEmphasis; width = 2.4f; break;
                    case GraphEdgeFocus.Ghosted: col = ColEdgeGhost; width = 1.2f; break;
                    default: col = ColEdge; width = 1.6f; break;
                }
                if (anySelected)
                {
                    col = ColEdgeSelected;
                    width = MathF.Max(width, 2.5f);
                }

                // —— 折线（圆角已在布局层采好点；这里按屏幕坐标一次性描绘）——
                var screenPts = new Vector2[pts.Count];
                for (int i = 0; i < pts.Count; i++) screenPts[i] = canvas.CanvasToScreen(pts[i], origin);
                dl.AddPolyline(ref screenPts[0], screenPts.Length, col, ImDrawFlags.None, width);

                var anchor = canvas.CanvasToScreen(route.LabelAnchor, origin);

                // —— 聚合徽标（"N 条"）：不受 0.55 标签门限影响（结构与数量信息优先）；先占位，标签避让 ——
                if (route.Group.Count > 1)
                {
                    string badge = route.Group.Count + " 条";
                    var badgeSize = ImGuiNET.ImGui.CalcTextSize(badge);
                    // 以连线中点为水平中心，徽标放在中线下方；多标签时由下方的避让逻辑错开。
                    var bMin = new Vector2(anchor.X - badgeSize.X * 0.5f - 4f, anchor.Y + 4f);
                    var bMax = new Vector2(bMin.X + badgeSize.X + 8f, bMin.Y + badgeSize.Y + 4f);
                    dl.AddRectFilled(bMin, bMax, 0xCC202020u, 3f);
                    dl.AddRect(bMin, bMax, anySelected ? ColEdgeSelected : ColTextDim, 3f);
                    dl.AddText(new Vector2(bMin.X + 4f, bMin.Y + 2f),
                        anySelected ? ColEdgeSelected : ColText, badge);
                    occupiedLabels.Add((bMin.X - 2f, bMin.Y - 2f, bMax.X + 2f, bMax.Y + 2f));
                }

                // ★ 摘要标签：以连线中点为**水平中心**绘制（不再向右溢出压住目标节点）；
                //   与已画标签/徽标重叠时向下错开（多过渡/反向过渡的标签不叠字）；幽灵化的连线不画；低缩放隐藏。
                if (GraphFocus.ShowsLabel(focus) && zoom >= 0.55f)
                {
                    string? summary = host.GetEdgeSummary(edge);
                    if (!string.IsNullOrEmpty(summary))
                    {
                        var textSize = ImGuiNET.ImGui.CalcTextSize(summary);
                        float lx = anchor.X - textSize.X * 0.5f;
                        float ly = anchor.Y - textSize.Y - 2f;
                        for (int attempt = 0; attempt < 6; attempt++)
                        {
                            float x0 = lx - 4f, y0 = ly - 2f, x1 = lx + textSize.X + 4f, y1 = ly + textSize.Y + 2f;
                            bool overlaps = false;
                            foreach (var occ in occupiedLabels)
                            {
                                if (x0 < occ.X1 && x1 > occ.X0 && y0 < occ.Y1 && y1 > occ.Y0) { overlaps = true; break; }
                            }
                            if (!overlaps) break;
                            ly += textSize.Y + 6f;
                        }
                        var bgMin = new Vector2(lx - 4f, ly - 2f);
                        var bgMax = new Vector2(lx + textSize.X + 4f, ly + textSize.Y + 2f);
                        dl.AddRectFilled(bgMin, bgMax, 0x99000000u, 3f);
                        dl.AddText(new Vector2(lx, ly),
                            anySelected ? ColEdgeSelected
                                        : focus == GraphEdgeFocus.Emphasized ? ColEdgeEmphasis : ColTextDim,
                            summary);
                        occupiedLabels.Add((bgMin.X, bgMin.Y, bgMax.X, bgMax.Y));
                    }
                }

                // 箭头（指向目标输入口的末段方向）
                var tip = screenPts[screenPts.Length - 1];
                var prev = screenPts[screenPts.Length - 2];
                var dir = tip - prev;
                float segLen = dir.Length();
                if (segLen > 1e-3f)
                {
                    dir /= segLen;
                    prev = tip - dir * MathF.Min(segLen, 14f * zoom);
                }
                DrawArrowHead(dl, prev, tip, col, 7f * zoom);
            }
        }

        /// <summary>正在拖拽中的连线预览（<b>折线口径</b>，与正式连线同路由；含合法性配色）。</summary>
        public static void DrawEdgePreview(ImDrawListPtr dl, IReadOnlyList<Vector2> canvasPath, GraphCanvas canvas,
            Vector2 origin, bool valid, float zoom = 1f)
        {
            if (canvasPath == null || canvasPath.Count < 2) return;
            uint col = valid ? ColValid : ColInvalid;
            var screenPts = new Vector2[canvasPath.Count];
            for (int i = 0; i < canvasPath.Count; i++) screenPts[i] = canvas.CanvasToScreen(canvasPath[i], origin);
            dl.AddPolyline(ref screenPts[0], screenPts.Length, col, ImDrawFlags.None, 2f);

            var tip = screenPts[screenPts.Length - 1];
            var prev = screenPts[screenPts.Length - 2];
            var dir = tip - prev;
            float segLen = dir.Length();
            if (segLen > 1e-3f)
            {
                dir /= segLen;
                prev = tip - dir * MathF.Min(segLen, 12f * zoom);
            }
            DrawArrowHead(dl, prev, tip, col, 7f * zoom);
        }

        /// <summary>
        /// 节点（圆角框 + 头色条 + 标题 + 端口槽位 + 主属性两级排布）。
        /// <para>
        /// ★ 文本口径（P1）：布局按<b>画布单位</b>语义计算、按当前缩放折算为屏幕值——
        /// 字号 = clamp(全局字号 × zoom, 10, 24)（1.0 缩放与旧版一致）；换行宽度 = (node.Width − 2×8) × zoom。
        /// 因此<b>折行数与 zoom 无关</b>（画布口径稳定），节点高度按内容自适应。
        /// </para>
        /// <para>
        /// ★ P2：矩形高度、折行文本、端口位置<b>全部取自 <paramref name="layout"/></b>（与连线路由 / 命中
        /// 测试共用同一份几何）——不再就地从 <c>node.Height</c> 重算，P1 遗留的端口偏移由此消除。
        /// </para>
        /// </summary>
        public static void DrawNodes(ImDrawListPtr dl, GraphDocument doc, IGraphHost host, GraphCanvas canvas,
            GraphSceneLayout layout, Vector2 origin, GraphNode? hoverNode, GraphPortHit? hoverPort)
        {
            float zoom = canvas.Zoom;

            // —— 文本缩放参数（画布口径折算；stb 字体 advance 与字号线性 ⇒ 测量按比例缩放）——
            float baseFontSize = ImGuiNET.ImGui.GetFontSize();             // 编辑器全局字号
            float fontScreen = Math.Clamp(baseFontSize * zoom, 10f, 24f);  // 目标字形字号（屏幕）
            float textScale = fontScreen / baseFontSize;
            var font = ImGuiNET.ImGui.GetFont();
            float lineHScreen = (ImGuiNET.ImGui.GetTextLineHeight() + 5f) * textScale;  // 行高（含行距）

            float padXScreen = 8f * zoom;
            float headerHScreen = MathF.Max(4f, 22f * zoom);
            float padYScreen = 4f * zoom;
            bool drawText = zoom >= 0.55f;   // 低缩放不绘制正文（保留既有可读性策略）

            foreach (var node in doc.Nodes)
            {
                if (!layout.Rects.TryGetValue(node.Id, out var rect)) continue;
                var min = canvas.CanvasToScreen(new Vector2(rect.X, rect.Y), origin);
                var max = canvas.CanvasToScreen(new Vector2(rect.Right, rect.Bottom), origin);
                if (max.X < origin.X - 8f || min.X > origin.X + 4000f) continue;   // 粗裁剪（性能）

                uint border = node.IsSelected || hoverNode == node ? ColNodeBorderSelected : ColNodeBorder;
                dl.AddRectFilled(min, max, ColNodeBg, 6f);
                dl.AddRect(min, max, border, 6f, ImDrawFlags.None, node.IsSelected ? 2f : 1f);

                // 头部色条
                uint headerCol = 0xFF6B8E23u;
                foreach (var kind in host.NodeKinds)
                {
                    if (string.Equals(kind.Id, node.Kind, StringComparison.Ordinal)) { headerCol = kind.HeaderColor; break; }
                }
                dl.AddRectFilled(min, new Vector2(max.X, min.Y + headerHScreen), headerCol, 6f,
                    ImDrawFlags.RoundCornersTop);

                // 标题（随缩放字号，header 内垂直居中）
                string title = string.IsNullOrEmpty(node.Title) ? "(未命名)" : node.Title;
                float titleYScreen = min.Y + MathF.Max(2f, (headerHScreen - ImGuiNET.ImGui.GetTextLineHeight() * textScale) * 0.5f);
                dl.AddText(font, fontScreen, new Vector2(min.X + padXScreen, titleYScreen), ColText, title);

                // 可选徽标（宿主能力；如 AI 状态机初始状态「● 初始」）：标题栏右侧对齐，标题过长时让位（不压标题）。
                if (drawText)
                {
                    string? badge = host.GetNodeBadge(doc, node);
                    if (!string.IsNullOrEmpty(badge))
                    {
                        Vector2 badgeSize = ImGuiNET.ImGui.CalcTextSize(badge) * textScale;
                        float titleW = ImGuiNET.ImGui.CalcTextSize(title).X * textScale;
                        float badgeX = max.X - padXScreen - badgeSize.X;
                        if (badgeX > min.X + padXScreen + titleW + 4f * zoom)
                            dl.AddText(font, fontScreen, new Vector2(badgeX, titleYScreen), 0xFF7FE08Au, badge);
                    }
                }

                // 端口（P2：沿各方位按槽位分布绘制；无槽位方位画"隐式端口"提示点——
                // 用户反馈"只能靠光标猜位置"的修复：可起拖 / 可落线的位置必须可见）
                bool nodeHovered = ReferenceEquals(hoverNode, node);
                DrawNodePorts(dl, layout, node, canvas, origin, hoverPort, nodeHovered, zoom);

                // 主属性：label 行 + 值行（折行结果取自布局，完整显示）
                if (drawText && layout.Labels.TryGetValue(node.Id, out string? labelText) && labelText != null)
                {
                    float textXScreen = min.X + padXScreen;
                    float textYScreen = min.Y + headerHScreen + padYScreen;
                    dl.AddText(font, fontScreen, new Vector2(textXScreen, textYScreen), ColTextDim, labelText);
                    textYScreen += lineHScreen;

                    if (layout.ValueLines.TryGetValue(node.Id, out var valueLines))
                    {
                        for (int i = 0; i < valueLines.Count; i++)
                        {
                            if (valueLines[i].Length > 0)
                                dl.AddText(font, fontScreen, new Vector2(textXScreen, textYScreen), ColText, valueLines[i]);
                            textYScreen += lineHScreen;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 节点的端口圆点：<b>按布局的实际槽位绘制</b>（每方位 0~N 个）；
        /// 方位<b>尚无任何槽位</b>时绘制一个"隐式端口"提示点（暗色、中点位置）——
        /// 该位置正是 <see cref="GraphSceneLayout.HitPort"/> 判定隐式端口的地方（n = max(1,0) 中点）⇒
        /// 「画出来的」=「点得到的」。★ 修复（2026-10-16 用户反馈"只能猜位置"）：旧实现只画已有槽位，
        /// 新节点 / 未连接方位完全无视觉 ⇒ 用户无从判断可拖拽点。
        /// <para>悬停节点时全部端口加高亮光圈（"接线点高亮"）；悬停端口时该点额外放大高亮。</para>
        /// </summary>
        private static void DrawNodePorts(ImDrawListPtr dl, GraphSceneLayout layout, GraphNode node,
            GraphCanvas canvas, Vector2 origin, GraphPortHit? hoverPort, bool nodeHovered, float zoom)
        {
            if (!layout.Rects.TryGetValue(node.Id, out var rect)) return;
            float r = MathF.Max(2.5f, PortRadius * zoom);
            float rIdle = MathF.Max(2f, r * 0.75f);

            for (int s = 0; s < 4; s++)
            {
                var side = (GraphSide)s;
                int outN = layout.SlotCount(node.Id, side, true);
                int inN = layout.SlotCount(node.Id, side, false);
                int n = Math.Max(outN, inN);
                if (n > 0)
                {
                    for (int i = 0; i < n; i++)
                    {
                        var p = canvas.CanvasToScreen(GraphRouting.SlotPoint(rect, side, i, n), origin);
                        dl.AddCircleFilled(p, r, ColPort, 16);
                        dl.AddCircle(p, r, 0xFF202020u, 16);
                        if (nodeHovered) dl.AddCircle(p, r + 2f, ColPortHot, 16);
                    }
                }
                else
                {
                    // 隐式端口（该方位尚无槽位）：可起拖 / 可落线的提示点，画在中点（= 命中判定点）
                    var p = canvas.CanvasToScreen(GraphRouting.SlotPoint(rect, side, 0, 1), origin);
                    dl.AddCircleFilled(p, rIdle, nodeHovered ? ColPort : ColPortIdle, 16);
                    dl.AddCircle(p, rIdle, 0xFF202020u, 16);
                }
            }

            if (hoverPort.HasValue && ReferenceEquals(hoverPort.Value.Node, node))
            {
                var p = canvas.CanvasToScreen(hoverPort.Value.Point, origin);
                dl.AddCircleFilled(p, r + 2f, ColPortHot, 16);
            }
        }

        /// <summary>框选矩形（屏幕坐标）。</summary>
        public static void DrawSelectionRect(ImDrawListPtr dl, Vector2 a, Vector2 b)
        {
            var min = Vector2.Min(a, b);
            var max = Vector2.Max(a, b);
            dl.AddRectFilled(min, max, 0x3040A0FFu);
            dl.AddRect(min, max, 0xFF40A0FFu);
        }

        private static void DrawArrowHead(ImDrawListPtr dl, Vector2 from, Vector2 to, uint col, float size = 7f)
        {
            var dir = to - from;
            float len = dir.Length();
            if (len < 0.001f) return;
            dir /= len;
            var normal = new Vector2(-dir.Y, dir.X);
            var basePos = to - dir * size;
            dl.AddTriangleFilled(to, basePos + normal * (size * 0.45f), basePos - normal * (size * 0.45f), col);
        }
    }
}
