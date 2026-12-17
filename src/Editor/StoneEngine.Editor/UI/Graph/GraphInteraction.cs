using System;
using System.Collections.Generic;
using System.Numerics;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>图算法（纯函数）</b>：命中检测、连线合法性、防环、框选。
    /// 全部为 <c>static</c> 且不依赖 ImGui / 窗口 ⇒ <b>可无窗口验证</b>（控制台断言）。
    /// 交互状态机（拖拽 / 连线拖拽 / 框选 / 视图抓取）见同文件的 <c>GraphInteraction</c>（批次 2）。
    /// </summary>
    public static class GraphAlgorithms
    {
        /// <summary>端口命中半径（画布单位）。</summary>
        public const float PortHitRadius = 10f;

        /// <summary>点是否落在节点矩形内（画布坐标）。</summary>
        public static bool HitNode(GraphNode node, float x, float y)
            => node != null && x >= node.X && x <= node.X + node.Width
                            && y >= node.Y && y <= node.Y + node.Height;

        /// <summary>
        /// 命中测试节点：倒序扫描 ⇒ <b>后加入者优先</b>（与绘制顺序一致，顶层优先）。
        /// </summary>
        public static GraphNode? HitTestNode(IReadOnlyList<GraphNode> nodes, float x, float y)
        {
            if (nodes == null) return null;
            for (int i = nodes.Count - 1; i >= 0; i--)
            {
                if (HitNode(nodes[i], x, y)) return nodes[i];
            }
            return null;
        }

        /// <summary>
        /// 端口中心（画布坐标）——<b>兼容口径</b>：按数据矩形、单槽位（左/右中点）。
        /// P2 起运行期走槽位版（<see cref="GraphRouting.SlotPoint"/> + <see cref="GraphSceneLayout"/>），
        /// 本方法只服务"无布局上下文"的旧调用（如控制台断言）。
        /// </summary>
        public static (float X, float Y) PortCanvasPos(GraphNode node, GraphPortIO io)
        {
            var rect = new GraphRect(node.X, node.Y, node.Width, node.Height);
            var side = io == GraphPortIO.Input ? GraphSide.Left : GraphSide.Right;
            var p = GraphRouting.SlotPoint(rect, side, 0, 1);
            return (p.X, p.Y);
        }

        /// <summary>端口命中（单槽位口径：以中点端口为圆心、<paramref name="radius"/> 为半径的圆）。</summary>
        public static bool HitPort(GraphNode node, GraphPortIO io, float x, float y, float radius = PortHitRadius)
        {
            if (node == null) return false;
            var rect = new GraphRect(node.X, node.Y, node.Width, node.Height);
            var side = io == GraphPortIO.Input ? GraphSide.Left : GraphSide.Right;
            return GraphRouting.HitSlot(rect, side, 1, x, y, radius) >= 0;
        }

        /// <summary>
        /// 在图中加入 <paramref name="fromNodeId"/> → <paramref name="toNodeId"/> 是否<b>成环</b>（DFS）。
        /// 自环（同一节点）视为成环。通用层用它实现"防环"；宿主可在此基础上追加域规则。
        /// </summary>
        public static bool WouldCreateCycle(GraphDocument doc, string? fromNodeId, string? toNodeId)
        {
            if (doc == null || string.IsNullOrEmpty(fromNodeId) || string.IsNullOrEmpty(toNodeId)) return true;
            if (string.Equals(fromNodeId, toNodeId, StringComparison.Ordinal)) return true;   // 自环

            // 从目标出发，沿现有边能否回到源 ⇒ 成环
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var stack = new Stack<string>();
            stack.Push(toNodeId);
            while (stack.Count > 0)
            {
                string cur = stack.Pop();
                if (!visited.Add(cur)) continue;
                if (string.Equals(cur, fromNodeId, StringComparison.Ordinal)) return true;
                for (int i = 0; i < doc.Edges.Count; i++)
                {
                    var e = doc.Edges[i];
                    if (string.Equals(e.FromNode, cur, StringComparison.Ordinal) && !visited.Contains(e.ToNode))
                        stack.Push(e.ToNode);
                }
            }
            return false;
        }

        /// <summary>
        /// 通用连线合法性：方向必须 Output → Input、两端节点存在、不重复、<b>不成环</b>。
        /// 宿主（<see cref="IGraphHost.CanConnect"/>）可在此基础上追加域规则。
        /// </summary>
        /// <param name="doc">图文档。</param>
        /// <param name="from">源端口（应为 Output）。</param>
        /// <param name="to">目标端口（应为 Input）。</param>
        /// <param name="reason">不合法时的中文原因（用于界面提示）。</param>
        /// <param name="allowParallelEdges">是否允许同源→同目标的多条连线（默认 false = 既有行为；见 <see cref="IGraphHost.AllowParallelEdges"/>）。</param>
        public static bool IsConnectable(GraphDocument doc, GraphPort from, GraphPort to, out string reason, bool allowParallelEdges = false)
        {
            reason = string.Empty;
            if (doc == null) { reason = "图不存在"; return false; }
            if (from.IO != GraphPortIO.Output || to.IO != GraphPortIO.Input)
            {
                reason = "连线方向必须是「输出 -> 输入」";
                return false;
            }
            if (doc.FindNode(from.NodeId) == null || doc.FindNode(to.NodeId) == null)
            {
                reason = "端点节点不存在";
                return false;
            }
            if (!allowParallelEdges && doc.FindEdge(from.NodeId, from.Index, to.NodeId, to.Index) != null)
            {
                reason = "该连线已存在";
                return false;
            }
            // ★ 环路判定（含自环）交由宿主决定：状态机允许"自身过渡"，行为树也可能允许自环回退，
            //   而通用层只保证"方向 + 不重复 + 端点存在"。宿主通常应调用
            //   <see cref="WouldCreateCycle"/> 做环检测，并按域语义决定是否放行自环。
            return true;
        }

        /// <summary>框选：返回与给定矩形（画布坐标，任意两对角点）相交的节点。</summary>
        public static List<GraphNode> NodesInRect(IReadOnlyList<GraphNode> nodes, float x0, float y0, float x1, float y1)
        {
            float minX = MathF.Min(x0, x1), maxX = MathF.Max(x0, x1);
            float minY = MathF.Min(y0, y1), maxY = MathF.Max(y0, y1);
            var result = new List<GraphNode>();
            if (nodes == null) return result;
            foreach (var n in nodes)
            {
                if (n.X <= maxX && n.X + n.Width >= minX && n.Y <= maxY && n.Y + n.Height >= minY)
                    result.Add(n);
            }
            return result;
        }

        /// <summary>点到线段的最短距离。</summary>
        public static float DistancePointToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.LengthSquared();
            if (lenSq <= 1e-6f) return Vector2.Distance(point, a);
            float t = Math.Clamp(Vector2.Dot(point - a, ab) / lenSq, 0f, 1f);
            return Vector2.Distance(point, a + ab * t);
        }

        /// <summary>
        /// <b>连线命中测试</b>：返回离 <paramref name="x"/>/<paramref name="y"/> 最近且在
        /// <paramref name="threshold"/>（画布单位）内的连线；无命中返回 null。
        /// 重叠/交叉处取"最近者"，便于在交叉线中选中目标过渡。
        /// <para>
        /// ★ P2 回归：口径已从"贝塞尔采样距离"改为<b>正交折线距离</b>（<see cref="GraphRouting.DistanceToPolyline"/>）——
        /// 否则会出现"看得到连线但点不中"（线的形态变了、命中用的旧曲线）。本重载无布局上下文，
        /// 内部按默认度量临时构图；运行期用 <see cref="GraphSceneLayout.HitTestEdge"/> 复用当帧布局。
        /// </para>
        /// </summary>
        public static GraphEdge? HitTestEdge(GraphDocument document, float x, float y, float threshold = 8f)
        {
            if (document == null) return null;
            var layout = GraphSceneLayout.Build(document, null, GraphNodeMetrics.Default);
            return layout.HitTestEdge(x, y, threshold);
        }
    }

    /// <summary>
    /// <b>图交互状态机</b>（每帧由面板调用一次）：拖节点 / 端口拖拽连线 / 框选 / 视图平移 / 滚轮缩放 / 双击适配。
    /// <para>
    /// 设计取向：交互本身<b>直接改动文档</b>（拖拽时实时更新节点坐标），但<b>不产生 Undo 命令</b>——
    /// 面板在拖拽/框选<b>结束的那一帧</b>读取 <see cref="ConsumeNodeDragCommit"/> / <see cref="ConsumeBoxCommit"/>
    /// 的结果，据 <see cref="MoveOrigins"/> 生成一条 Undo 命令（避免拖拽过程中每帧进栈）。
    /// </para>
    /// </summary>
    public sealed class GraphInteraction
    {
        private enum Mode { None, DragNodes, DragEdge, BoxSelect, PanView }

        private Mode _mode = Mode.None;
        private GraphPortHit? _edgeFromPort;
        private Vector2 _dragStartScreen;
        private readonly List<(GraphNode Node, float X, float Y)> _dragOrigins = new();
        private bool _releasedLeftThisFrame;
        private bool _releasedMiddleThisFrame;

        /// <summary>悬停节点（渲染高亮用；按<b>可视矩形</b>命中）。</summary>
        public GraphNode? HoverNode { get; private set; }

        /// <summary>悬停连线（渲染高亮 / 右键「删除该过渡」用）。节点命中时恒为 null。</summary>
        public GraphEdge? HoverEdge { get; private set; }

        /// <summary>
        /// 悬停端口（渲染高亮用；<b>输出优先</b> = 先展示"可起拖"意图）。
        /// ★ 悬停高亮必须用 <see cref="HoverOutPort"/> / <see cref="HoverInPort"/> 的合并结果：
        /// 起拖与落线是<b>两种意图</b>（见下），单一"both 查询"在"输出隐式点与输入槽位点重合"处
        /// 恒返回 Output（平局先命中者）⇒ 落线判据永远 false（2026-10-16 用户反馈"无法连线"根因）。
        /// </summary>
        public GraphPortHit? HoverPort { get; private set; }

        /// <summary>
        /// 悬停<b>输出</b>端口（按下起拖的判据；只查输出端）。
        /// 语义：点的方位上存在输出（含"尚无槽位"的隐式输出）且落在命中圆 + 边缘深度带内。
        /// </summary>
        public GraphPortHit? HoverOutPort { get; private set; }

        /// <summary>
        /// 悬停<b>输入</b>端口（拖拽落点 / 松开落线的判据；只查输入端）。
        /// 与 <see cref="HoverOutPort"/> 分开查询——同一处可能"既是可起拖点又是可落线点"，
        /// 合成一个查询会在平局时丢失其中一种意图。
        /// </summary>
        public GraphPortHit? HoverInPort { get; private set; }

        /// <summary>当前鼠标所在的画布坐标（连线预览终点用）。</summary>
        public Vector2 MouseCanvas { get; private set; }

        /// <summary>框选进行中。</summary>
        public bool BoxActive => _mode == Mode.BoxSelect;

        /// <summary>框选起点/终点（画布坐标）。</summary>
        public Vector2 BoxStartCanvas { get; private set; }
        public Vector2 BoxEndCanvas { get; private set; }

        /// <summary>连线拖拽进行中。</summary>
        public bool EdgeDragActive => _mode == Mode.DragEdge;

        /// <summary>连线拖拽预览折线（画布坐标）——P2 起与正式连线同口径（正交圆角）。</summary>
        public IReadOnlyList<Vector2> EdgePreviewPath => _edgePreviewPath;

        private readonly List<Vector2> _edgePreviewPath = new();

        /// <summary>连线预览当前是否合法（配色用）。</summary>
        public bool EdgeDragValid { get; private set; }

        /// <summary>拖拽开始时各被拖节点的原始坐标（面板据此生成 Undo 命令）。</summary>
        public IReadOnlyList<(GraphNode Node, float X, float Y)> MoveOrigins => _dragOrigins;

        private string? _statusMessage;

        /// <summary>取走一次性状态提示（如"该连线会造成环路"）；无则返回 null。</summary>
        public string? TakeStatusMessage()
        {
            string? m = _statusMessage;
            _statusMessage = null;
            return m;
        }

        /// <summary>
        /// 推进交互（每帧一次）。
        /// </summary>
        /// <param name="doc">图文档。</param>
        /// <param name="host">宿主（提供连线域规则）。</param>
        /// <param name="canvas">画布视图。</param>
        /// <param name="layout">当帧布局快照（P2：节点可视矩形 + 端口槽位 + 连线折线——命中与渲染共用）。</param>
        /// <param name="origin">画布区域左上角屏幕坐标。</param>
        /// <param name="size">画布区域尺寸。</param>
        /// <param name="hovered">鼠标是否在画布区域内。</param>
        /// <param name="onEdgeCreated">新建连线回调（面板在此落 Undo 命令）。</param>
        public void Update(GraphDocument doc, IGraphHost host, GraphCanvas canvas, GraphSceneLayout layout,
            Vector2 origin, Vector2 size, bool hovered, Action<GraphEdge> onEdgeCreated)
        {
            _releasedLeftThisFrame = ImGuiNET.ImGui.IsMouseReleased(ImGuiNET.ImGuiMouseButton.Left);
            _releasedMiddleThisFrame = ImGuiNET.ImGui.IsMouseReleased(ImGuiNET.ImGuiMouseButton.Middle);

            var io = ImGuiNET.ImGui.GetIO();
            Vector2 mouse = ImGuiNET.ImGui.GetMousePos();
            MouseCanvas = canvas.ScreenToCanvas(mouse, origin);
            bool shift = io.KeyShift;

            // —— 悬停检测（P2：节点 / 端口 / 连线全部读同一份布局快照）——
            HoverNode = hovered ? layout.HitTestNode(doc.Nodes, MouseCanvas.X, MouseCanvas.Y) : null;
            // ★ 端口命中分两次查询（起拖 = 输出意图；落线 = 输入意图）：
            //   单一 both 查询在"输出隐式点与输入槽位点重合"处（目标边缘 inN=1/outN=0）平局恒返回 Output，
            //   会让落线判据（is { IO: Input }）永远为 false —— 用户表现为"拖到目标却落不上线"。
            //   容差说明：requireOutside 的深度带 = PortEdgeDepth(5)——覆盖鼠标瞄准圆点的抖动；
            //   节点内部明显处（标题中部 depth≈11）仍不命中 ⇒ 节点拖动不被端口抢走。
            HoverOutPort = hovered
                ? layout.HitPort(doc.Nodes, MouseCanvas.X, MouseCanvas.Y, GraphAlgorithms.PortHitRadius,
                    wantInput: false, wantOutput: true, requireOutside: true)
                : null;
            HoverInPort = hovered
                ? layout.HitPort(doc.Nodes, MouseCanvas.X, MouseCanvas.Y, GraphAlgorithms.PortHitRadius,
                    wantInput: true, wantOutput: false, requireOutside: true)
                : null;
            HoverPort = HoverOutPort ?? HoverInPort;
            // 连线悬停：节点 / 端口优先（连线端点落在节点上，节点命中时不再报连线）
            HoverEdge = hovered && HoverNode == null && HoverPort == null
                ? layout.HitTestEdge(MouseCanvas.X, MouseCanvas.Y, EdgeHitRadiusPx / MathF.Max(0.01f, canvas.Zoom))
                : null;

            // —— 缩放（滚轮锚点）——
            if (hovered && io.MouseWheel != 0f)
                canvas.ZoomAt(canvas.Zoom * (io.MouseWheel > 0f ? 1.12f : 1f / 1.12f), mouse, origin);

            // —— 按下：决定本次交互模式 ——
            if (_mode == Mode.None && hovered)
            {
                if (ImGuiNET.ImGui.IsMouseClicked(ImGuiNET.ImGuiMouseButton.Middle))
                {
                    _mode = Mode.PanView;
                }
                else if (ImGuiNET.ImGui.IsMouseClicked(ImGuiNET.ImGuiMouseButton.Left))
                {
                    if (HoverOutPort is { } outPort)
                    {
                        // 从输出端口起拖 ⇒ 连线（P2：记住方位 + 槽位，预览起点与落点吸附都以它为准）
                        _mode = Mode.DragEdge;
                        _edgeFromPort = outPort;
                        _edgePreviewPath.Clear();
                        EdgeDragValid = false;
                    }
                    else if (HoverNode != null)
                    {
                        if (!HoverNode.IsSelected)
                        {
                            if (!shift) ClearSelection(doc);
                            HoverNode.IsSelected = true;
                        }
                        BeginNodeDrag(doc, mouse);
                    }
                    else
                    {
                        // ★ 优先命中「连线」：命中则选中该过渡（否则连线永远选不中、其参数/条件面板打不开）。
                        if (HoverEdge != null)
                        {
                            if (!shift) ClearSelection(doc);
                            HoverEdge.IsSelected = true;
                            SelectedEdge = HoverEdge;
                        }
                        else
                        {
                            if (!shift) ClearSelection(doc);
                            _mode = Mode.BoxSelect;
                            BoxStartCanvas = MouseCanvas;
                            BoxEndCanvas = MouseCanvas;
                        }
                    }
                }
            }

            // —— 拖动中 ——
            switch (_mode)
            {
                case Mode.DragNodes:
                {
                    var deltaScreen = mouse - _dragStartScreen;
                    var deltaCanvas = deltaScreen / canvas.Zoom;
                    var deltaCanvasStart = canvas.ScreenToCanvas(_dragStartScreen, origin);
                    _ = deltaCanvasStart;
                    for (int i = 0; i < _dragOrigins.Count; i++)
                    {
                        var (node, ox, oy) = _dragOrigins[i];
                        node.X = ox + deltaCanvas.X;
                        node.Y = oy + deltaCanvas.Y;
                    }
                    break;
                }
                case Mode.DragEdge:
                {
                    // ★ 每帧重算预览（含起点槽位）：起点只在按下帧缓存的话，拖动途中一旦缩放/平移
                    //   就会过期，表现为"曲线不随缩放、与节点错位"（曾报）。这里按当前布局实时求值。
                    BuildEdgePreview(doc, host, layout);
                    break;
                }
                case Mode.BoxSelect:
                {
                    BoxEndCanvas = MouseCanvas;
                    break;
                }
                case Mode.PanView:
                {
                    canvas.PanBy(io.MouseDelta);
                    break;
                }
            }

            // —— 松开 ——
            if (_releasedMiddleThisFrame && _mode == Mode.PanView) _mode = Mode.None;

            if (_releasedLeftThisFrame)
            {
                if (_mode == Mode.DragEdge && EdgeDragValid
                    && HoverInPort is { } target && _edgeFromPort is { } src)
                {
                    var edge = new GraphEdge
                    {
                        FromNode = src.Node.Id,
                        FromPort = 0,
                        ToNode = target.Node.Id,
                        ToPort = 0,
                    };
                    // ★ 只上报意图：变更由面板落成 AddGraphEdgeCommand（避免"先改集合再命令又改一次"的重复）
                    // ★ 槽位号不入档：它是布局派生量（每帧按边顺序重分配），持久化语义仍是"两端节点"。
                    onEdgeCreated(edge);
                }
                if (_mode == Mode.DragEdge || _mode == Mode.DragNodes || _mode == Mode.BoxSelect)
                    _mode = Mode.None;
                _edgeFromPort = null;
                _edgePreviewPath.Clear();
            }
        }

        /// <summary>连线命中阈值（屏幕像素；换算到画布单位需除以 zoom——低缩放下线变细但手感一致）。</summary>
        private const float EdgeHitRadiusPx = 8f;

        /// <summary>
        /// <b>重建连线拖拽预览</b>（每帧）：与正式连线<b>同口径</b>（方位感知 + 正交圆角 + 避障 + lane 0），
        /// 落点命中输入端口时吸附到其槽位点，否则跟随鼠标自由落点。
        /// </summary>
        private void BuildEdgePreview(GraphDocument doc, IGraphHost host, GraphSceneLayout layout)
        {
            _edgePreviewPath.Clear();
            EdgeDragValid = false;
            if (_edgeFromPort is not { } src) return;
            if (!layout.Rects.TryGetValue(src.Node.Id, out var fromRect)) return;

            int srcCount = Math.Max(1, layout.SlotCount(src.Node.Id, src.Side, true));
            Vector2 p0 = GraphRouting.SlotPoint(fromRect, src.Side, src.Slot, srcCount);

            GraphSide inSide;
            Vector2 p1;
            GraphRect toRect;
            if (HoverInPort is { } target)
            {
                // 落点吸附：吸到目标槽位点（视觉上"线头咬住端口"）
                toRect = layout.Rects.TryGetValue(target.Node.Id, out var tr)
                    ? tr
                    : new GraphRect(target.Point.X - 0.5f, target.Point.Y - 0.5f, 1f, 1f);
                inSide = target.Side;
                int count = Math.Max(1, layout.SlotCount(target.Node.Id, target.Side, false));
                p1 = GraphRouting.SlotPoint(toRect, inSide, target.Slot, count);

                var from = new GraphPort(src.Node.Id, GraphPortIO.Output, 0);
                var to = new GraphPort(target.Node.Id, GraphPortIO.Input, 0);
                if (!GraphAlgorithms.IsConnectable(doc, from, to, out string reasonBase, host.AllowParallelEdges))
                {
                    _statusMessage ??= reasonBase;
                }
                else
                {
                    EdgeDragValid = host.CanConnect(doc, from, to, out string reason);
                    if (!EdgeDragValid && !string.IsNullOrEmpty(reason)) _statusMessage ??= reason;
                }
            }
            else
            {
                // 自由落点：以 1 单位小矩形推方位（目标矩形退化）
                toRect = new GraphRect(MouseCanvas.X - 0.5f, MouseCanvas.Y - 0.5f, 1f, 1f);
                inSide = GraphRouting.ChooseSides(fromRect, toRect).In;
                p1 = MouseCanvas;
            }

            var raw = GraphRouting.BuildPath(p0, src.Side, p1, inSide, fromRect, toRect, layout.AllRects, 0);
            _edgePreviewPath.AddRange(GraphRouting.RoundCorners(raw, GraphRouting.CornerRadius));
        }

        /// <summary>
        /// 拖拽结束的提交（面板在松开帧调用）：返回是否有真实位移，并输出被拖节点及原始坐标。
        /// 始终清空内部拖拽记录。
        /// </summary>
        public bool ConsumeNodeDragCommit(out List<(GraphNode Node, float X, float Y)> origins)
        {
            origins = new List<(GraphNode, float, float)>(_dragOrigins);
            bool moved = false;
            for (int i = 0; i < _dragOrigins.Count; i++)
            {
                var (node, ox, oy) = _dragOrigins[i];
                if (MathF.Abs(node.X - ox) > 0.01f || MathF.Abs(node.Y - oy) > 0.01f) { moved = true; break; }
            }
            _dragOrigins.Clear();
            return moved;
        }

        /// <summary>框选结束的提交（面板在松开帧调用）：返回框内节点；无框选时返回 null。</summary>
        public List<GraphNode>? ConsumeBoxCommit(GraphDocument doc)
        {
            if (!BoxActive) return null;
            var hit = GraphAlgorithms.NodesInRect(doc.Nodes, BoxStartCanvas.X, BoxStartCanvas.Y, BoxEndCanvas.X, BoxEndCanvas.Y);
            _mode = Mode.None;
            return hit;
        }

        /// <summary>最近一次被选中的连线（面板据此显示过渡参数/条件面板）。</summary>
        public GraphEdge? SelectedEdge { get; private set; }

        /// <summary>视图是否处于"正在平移"（面板可据此隐藏联动 tooltip）。</summary>
        public bool IsPanning => _mode == Mode.PanView;

        private void BeginNodeDrag(GraphDocument doc, Vector2 mouseScreen)
        {
            _dragOrigins.Clear();
            foreach (var n in doc.Nodes)
            {
                if (n.IsSelected) _dragOrigins.Add((n, n.X, n.Y));
            }
            if (_dragOrigins.Count == 0) return;
            _mode = Mode.DragNodes;
            _dragStartScreen = mouseScreen;
        }

        /// <summary>清空全部选中（面板也可调用）。</summary>
        public static void ClearSelection(GraphDocument doc)
        {
            foreach (var n in doc.Nodes) n.IsSelected = false;
            foreach (var e in doc.Edges) e.IsSelected = false;
        }
    }
}
