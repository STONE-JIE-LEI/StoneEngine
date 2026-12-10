using System;
using System.Collections.Generic;
using System.Numerics;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>节点边缘方位</b>（P2 正交路由的出/入方向）：连线端点的几何归属边。
    /// 与 <see cref="GraphPortIO"/>（逻辑方向：输出/输入）正交——同一输入端口的方位可以是四者之一。
    /// </summary>
    public enum GraphSide
    {
        Left = 0,
        Right = 1,
        Top = 2,
        Bottom = 3,
    }

    /// <summary>
    /// <b>画布坐标矩形</b>（P2 统一几何口径）。
    /// <b>可视矩形</b>：高度 = <c>max(数据高, 内容自适应高)</c>——端口、命中、拖拽、路由全部以它为准，
    /// 消除 P1 遗留的"端口按数据高定位、卡片按内容高渲染"的偏差。
    /// </summary>
    public readonly struct GraphRect
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Width;
        public readonly float Height;

        public GraphRect(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public float Right => X + Width;
        public float Bottom => Y + Height;
        public float CenterX => X + Width * 0.5f;
        public float CenterY => Y + Height * 0.5f;

        public bool Contains(float x, float y) => x >= X && x <= Right && y >= Y && y <= Bottom;

        /// <summary>几何近似相等（容差 0.01）——用于"同节点自环"与障碍排除判定。</summary>
        public bool ApproxEquals(GraphRect o)
            => MathF.Abs(X - o.X) < 0.01f && MathF.Abs(Y - o.Y) < 0.01f
               && MathF.Abs(Width - o.Width) < 0.01f && MathF.Abs(Height - o.Height) < 0.01f;
    }

    /// <summary>
    /// <b>画布口径的节点排版度量</b>（P2 渲染 / 路由共用的唯一口径）。
    /// 设计取向：所有字段都是<b>画布单位</b>（不随 zoom 变），渲染侧乘 zoom 折算为屏幕值——
    /// 因此"折行数 / 节点高 / 端口槽位"在任何缩放下布局稳定（真源公式见 <c>GraphRenderer.BuildMetrics</c>）。
    /// 测量函数<b>注入</b>（无 ImGui 依赖）⇒ 可无窗口断言。
    /// </summary>
    public readonly struct GraphNodeMetrics
    {
        /// <summary>行高（含行距），画布单位。</summary>
        public readonly float LineHeight;

        /// <summary>节点头部高（标题条），画布单位。</summary>
        public readonly float HeaderHeight;

        /// <summary>水平内边距，画布单位。</summary>
        public readonly float PadX;

        /// <summary>垂直内边距，画布单位。</summary>
        public readonly float PadY;

        /// <summary>换行宽下限，画布单位（防极窄节点把每行压到 1 字）。</summary>
        public readonly float MinWrapWidth;

        /// <summary>文本宽测量（画布单位）；null ⇒ 退回 <see cref="Default"/> 的等宽近似。</summary>
        public readonly Func<string, float> Measure;

        public GraphNodeMetrics(float lineHeight, float headerHeight, float padX, float padY,
            float minWrapWidth, Func<string, float> measure)
        {
            LineHeight = lineHeight;
            HeaderHeight = headerHeight;
            PadX = padX;
            PadY = padY;
            MinWrapWidth = minWrapWidth;
            Measure = measure;
        }

        /// <summary>
        /// 离线默认度量（无 ImGui 场景：控制台断言 / 纯逻辑）。
        /// 等宽近似：ASCII 8 / 其余 16，行高 22，头高 22，内边距 8/4，换行宽下限 24。
        /// </summary>
        public static GraphNodeMetrics Default { get; } = new GraphNodeMetrics(
            22f, 22f, 8f, 4f, 24f,
            s =>
            {
                float w = 0f;
                foreach (char c in s ?? string.Empty) w += c < 0x2E80 ? 8f : 16f;
                return w;
            });
    }

    /// <summary>
    /// <b>正交圆角路由（纯函数）</b>：方位选择 → 端口槽位 → 正交折线（横平竖直）→ 8px 圆角 → 折线命中。
    /// 全部 <c>static</c>、无 ImGui / 窗口依赖 ⇒ <b>可无窗口断言</b>（槽位互不重叠、路径不穿节点、交叉统计）。
    /// <para>
    /// 形态取舍：<b>不做全局 A*</b>。主线只用两种形态——① 三段 Z 形（端口退让空间足够）；
    /// ② 五段回绕（空间不足时走中间通道）。避障只在"通道坐标"上做确定性步进搜索（±k×lane），
    /// 稳定、可测、无搜索爆炸。
    /// </para>
    /// </summary>
    public static class GraphRouting
    {
        /// <summary>出/入端口的"出线残段"长度（画布单位）——保证线从端口垂直/水平伸出后再转弯。</summary>
        public const float StubLength = 18f;

        /// <summary>同通道多条线的 lane 间距（画布单位）。</summary>
        public const float LaneStep = 12f;

        /// <summary>绕行通道与节点之间的间隙（画布单位）。</summary>
        public const float ChannelGap = 20f;

        /// <summary>折线拐角圆角半径（画布单位）。</summary>
        public const float CornerRadius = 8f;

        /// <summary>避障通道搜索的最大步数（每侧）。</summary>
        public const int MaxObstacleTries = 6;

        /// <summary>障碍膨胀量（画布单位）——避免线贴着节点边缘走。</summary>
        public const float ObstacleInflate = 2f;

        /// <summary>槽位间距设计目标（画布单位）：节点可视高足够时，相邻槽位间距不小于它。</summary>
        public const float SlotSpacingTarget = 14f;

        /// <summary>
        /// 端口命中的"边缘深度"容差（画布单位）：<c>requireOutside</c> 时点相对该方位边缘的
        /// <b>内侧</b>深度不得超过它（外侧不受限，由命中半径决定）。
        /// <para>
        /// ★ 语义修正（2026-10-16 用户反馈）：旧值 1 单位 ≈ 0.67 屏幕 px（zoom 0.67）——
        /// 端口圆点画在边缘线上，用户瞄准圆点点击时鼠标稍偏内侧即 miss ⇒ 起拖被误判为"拖动节点"。
        /// 真实瞄准抖动 ≈ 2~4 屏幕 px，故容差取 <b>与端口视觉半径同量级（5）</b>：覆盖瞄准抖动；
        /// 同时"节点内部明显处"（如标题中线 depth ≈ 11）仍不命中 ⇒ 节点拖动不受影响。
        /// </para>
        /// </summary>
        public const float PortEdgeDepth = 5f;

        /// <summary>方位单位向量的 X 分量（"从节点内部指向外"）。</summary>
        public static float DirX(GraphSide side) => side switch
        {
            GraphSide.Right => 1f,
            GraphSide.Left => -1f,
            _ => 0f,
        };

        /// <summary>方位单位向量的 Y 分量（"从节点内部指向外"）。</summary>
        public static float DirY(GraphSide side) => side switch
        {
            GraphSide.Bottom => 1f,
            GraphSide.Top => -1f,
            _ => 0f,
        };

        /// <summary>是否水平方位（左/右）。</summary>
        public static bool IsHorizontal(GraphSide side) => side == GraphSide.Left || side == GraphSide.Right;

        /// <summary>
        /// <b>方位选择</b>（方位感知的入口）：按源/目标可视矩形的相对位置，选"两侧面对"的出/入边。
        /// 规则：水平主导（|dx| ≥ |dy|）⇒ 右出左入 / 左出右入；垂直主导 ⇒ 底出顶入 / 顶出底入。
        /// 自环（同一矩形）恒取（右出，左入），由 <see cref="BuildPath"/> 的自环分支绕行。
        /// </summary>
        public static (GraphSide Out, GraphSide In) ChooseSides(GraphRect from, GraphRect to)
        {
            float dx = to.CenterX - from.CenterX;
            float dy = to.CenterY - from.CenterY;
            if (MathF.Abs(dx) >= MathF.Abs(dy))
                return dx >= 0f ? (GraphSide.Right, GraphSide.Left) : (GraphSide.Left, GraphSide.Right);
            return dy >= 0f ? (GraphSide.Bottom, GraphSide.Top) : (GraphSide.Top, GraphSide.Bottom);
        }

        /// <summary>
        /// <b>端口槽位点</b>（画布坐标）：沿指定边缘把 <paramref name="slotCount"/> 个槽位均匀分布，
        /// 第 <paramref name="slot"/> 个位置的坐标为 <c>边起点 + 边长 × (slot+1)/(count+1)</c>。
        /// <para>
        /// 性质：count = 1 时恒为边缘中点（<b>与 P2 之前的"单点锚"行为完全一致</b>，向后兼容）；
        /// count ≥ 2 时相邻间距 = 边长/(count+1)——节点可视高 ≥ (count+1)×<see cref="SlotSpacingTarget"/>
        /// 时即满足间距目标。
        /// </para>
        /// </summary>
        public static Vector2 SlotPoint(GraphRect rect, GraphSide side, int slot, int slotCount)
        {
            int n = Math.Max(1, slotCount);
            int i = Math.Clamp(slot, 0, n - 1);
            float t = (i + 1f) / (n + 1f);
            return side switch
            {
                GraphSide.Left => new Vector2(rect.X, rect.Y + rect.Height * t),
                GraphSide.Right => new Vector2(rect.Right, rect.Y + rect.Height * t),
                GraphSide.Top => new Vector2(rect.X + rect.Width * t, rect.Y),
                _ => new Vector2(rect.X + rect.Width * t, rect.Bottom),
            };
        }

        /// <summary>
        /// <b>槽位命中</b>：在某边缘上找离点最近的槽位；返回槽位号，未命中返回 -1。
        /// </summary>
        public static int HitSlot(GraphRect rect, GraphSide side, int slotCount, float x, float y, float radius)
        {
            var p = new Vector2(x, y);
            int best = -1;
            float bestDist = radius;
            int n = Math.Max(1, slotCount);
            for (int i = 0; i < n; i++)
            {
                float d = Vector2.Distance(p, SlotPoint(rect, side, i, n));
                if (d <= bestDist) { bestDist = d; best = i; }
            }
            return best;
        }

        /// <summary>
        /// <b>正交路径构建</b>（画布坐标；首点 = <paramref name="p0"/>，末点 = <paramref name="p1"/>）：
        /// 三段 Z 形或五段回绕，通道坐标做确定性避障（±k×<see cref="LaneStep"/> 步进）。
        /// <paramref name="lane"/> 是同"无序端点对"（A→B 与 B→A）内的序号，用于把重叠通道错开。
        /// </summary>
        /// <param name="p0">源端口点（已含槽位）。</param>
        /// <param name="outSide">源端口方位。</param>
        /// <param name="p1">目标端口点（已含槽位）。</param>
        /// <param name="inSide">目标端口方位。</param>
        /// <param name="fromRect">源节点可视矩形（自环时与 <paramref name="toRect"/> 相同）。</param>
        /// <param name="toRect">目标节点可视矩形。</param>
        /// <param name="obstacles">障碍（全部节点可视矩形；内部自动排除源/目标自身）。</param>
        /// <param name="lane">同通道 lane 序号（0 = 基准）。</param>
        public static List<Vector2> BuildPath(Vector2 p0, GraphSide outSide, Vector2 p1, GraphSide inSide,
            GraphRect fromRect, GraphRect toRect, IReadOnlyList<GraphRect> obstacles, int lane = 0)
        {
            var pts = new List<Vector2>(10) { p0 };
            var obs = Exclude(obstacles, fromRect, toRect);

            if (fromRect.ApproxEquals(toRect))
            {
                BuildSelfLoopPath(pts, p0, outSide, p1, inSide, fromRect, obs, lane);
                return pts;
            }

            Vector2 a = new(p0.X + DirX(outSide) * StubLength, p0.Y + DirY(outSide) * StubLength);
            // ★ 入侧 stub 也沿"该方位的向外法线"：Left 端口 ⇒ B 在 p1 左侧（而非右侧）。
            //   写成相减会让 B 落进目标节点内部、末段方向反转（实测：末段 -18 而非 +18）。
            Vector2 b = new(p1.X + DirX(inSide) * StubLength, p1.Y + DirY(inSide) * StubLength);
            AddPoint(pts, a);

            if (IsHorizontal(outSide))
            {
                float xa = a.X, xb = b.X;
                if (xa <= xb)
                {
                    // 三段 Z 形：竖直通道（x = cx ∈ [xa, xb]，夹取保证不折返）
                    float cx = Math.Clamp((xa + xb) * 0.5f + LaneOffset(lane), xa, xb);
                    cx = ResolveChannelX(cx, xa, xb, p0, a, b, p1, obs);
                    AddPoint(pts, new Vector2(cx, a.Y));
                    AddPoint(pts, new Vector2(cx, b.Y));
                }
                else
                {
                    // 五段回绕：水平通道（y = cy 自由，避障步进）
                    float cy = ResolveChannelY((a.Y + b.Y) * 0.5f + LaneOffset(lane), a, b, obs);
                    AddPoint(pts, new Vector2(a.X, cy));
                    AddPoint(pts, new Vector2(b.X, cy));
                }
            }
            else
            {
                float ya = a.Y, yb = b.Y;
                if (ya <= yb)
                {
                    // 三段 Z 形：水平通道（y = cy ∈ [ya, yb]）
                    float cy = Math.Clamp((ya + yb) * 0.5f + LaneOffset(lane), ya, yb);
                    cy = ResolveChannelY2(cy, ya, yb, p0, a, b, p1, obs);
                    AddPoint(pts, new Vector2(a.X, cy));
                    AddPoint(pts, new Vector2(b.X, cy));
                }
                else
                {
                    // 五段回绕：竖直通道（x = cx 自由）
                    float cx = ResolveChannelX2((a.X + b.X) * 0.5f + LaneOffset(lane), a, b, obs);
                    AddPoint(pts, new Vector2(cx, a.Y));
                    AddPoint(pts, new Vector2(cx, b.Y));
                }
            }

            AddPoint(pts, b);
            AddPoint(pts, p1);
            return pts;
        }

        /// <summary>
        /// <b>折线圆角化</b>：把每个内部拐角替换为半径 <paramref name="radius"/> 的圆弧采样点
        /// （半径按相邻段长一半夹取；共线/掉头处不圆角）。纯几何、不改首尾点。
        /// </summary>
        public static List<Vector2> RoundCorners(IReadOnlyList<Vector2> pts, float radius, int segsPerCorner = 5)
        {
            var outPts = new List<Vector2>();
            if (pts == null || pts.Count == 0) return outPts;
            if (pts.Count < 3)
            {
                outPts.AddRange(pts);
                return outPts;
            }

            outPts.Add(pts[0]);
            for (int i = 1; i < pts.Count - 1; i++)
            {
                Vector2 prev = pts[i - 1], cur = pts[i], next = pts[i + 1];
                Vector2 d1 = cur - prev, d2 = next - cur;
                float len1 = d1.Length(), len2 = d2.Length();
                if (len1 < 1e-4f || len2 < 1e-4f) { AddPoint(outPts, cur); continue; }

                Vector2 n1 = d1 / len1, n2 = d2 / len2;
                float dot = Vector2.Dot(n1, n2);
                if (dot > 0.9999f || dot < -0.9999f) { AddPoint(outPts, cur); continue; }  // 共线 / 掉头

                float r = MathF.Min(radius, MathF.Min(len1, len2) * 0.5f);
                var ca = cur - n1 * r;
                var cb = cur + n2 * r;
                AddPoint(outPts, ca);

                float a0 = MathF.Atan2(ca.Y - cur.Y, ca.X - cur.X);
                float a1 = MathF.Atan2(cb.Y - cur.Y, cb.X - cur.X);
                float sweep = a1 - a0;
                while (sweep > MathF.PI) sweep -= 2f * MathF.PI;
                while (sweep < -MathF.PI) sweep += 2f * MathF.PI;
                for (int s = 1; s < segsPerCorner; s++)
                {
                    float ang = a0 + sweep * (s / (float)segsPerCorner);
                    outPts.Add(new Vector2(cur.X + MathF.Cos(ang) * r, cur.Y + MathF.Sin(ang) * r));
                }
                AddPoint(outPts, cb);
            }
            AddPoint(outPts, pts[pts.Count - 1]);
            return outPts;
        }

        /// <summary><b>点到折线的最近距离</b>（画布坐标）——连线命中的新口径（取代贝塞尔采样距离）。</summary>
        public static float DistanceToPolyline(IReadOnlyList<Vector2> pts, Vector2 point)
        {
            if (pts == null || pts.Count == 0) return float.MaxValue;
            if (pts.Count == 1) return Vector2.Distance(point, pts[0]);
            float best = float.MaxValue;
            for (int i = 0; i + 1 < pts.Count; i++)
                best = MathF.Min(best, GraphAlgorithms.DistancePointToSegment(point, pts[i], pts[i + 1]));
            return best;
        }

        /// <summary>折线按弧长的中点（标签 / 聚合徽标锚点）。</summary>
        public static Vector2 PolylineMidPoint(IReadOnlyList<Vector2> pts)
        {
            if (pts == null || pts.Count == 0) return Vector2.Zero;
            if (pts.Count == 1) return pts[0];
            float total = 0f;
            for (int i = 0; i + 1 < pts.Count; i++) total += Vector2.Distance(pts[i], pts[i + 1]);
            if (total < 1e-4f) return pts[0];
            float half = total * 0.5f, acc = 0f;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                float seg = Vector2.Distance(pts[i], pts[i + 1]);
                if (acc + seg >= half)
                {
                    float t = seg < 1e-6f ? 0f : (half - acc) / seg;
                    return Vector2.Lerp(pts[i], pts[i + 1], t);
                }
                acc += seg;
            }
            return pts[pts.Count - 1];
        }

        /// <summary>
        /// <b>折线交叉统计</b>（同场景布线质量度量）：两两路径之间"严格相交"的线段对数量。
        /// 排除共享端点与共线重叠 ⇒ 平行错开的线不计交叉（这正是 lane 分离的验收口径）。
        /// </summary>
        public static int CountCrossings(IReadOnlyList<IReadOnlyList<Vector2>> paths)
        {
            if (paths == null) return 0;
            int count = 0;
            for (int i = 0; i < paths.Count; i++)
                for (int j = i + 1; j < paths.Count; j++)
                    count += CountCrossings(paths[i], paths[j]);
            return count;
        }

        /// <summary>两条折线之间的严格相交段对数。</summary>
        public static int CountCrossings(IReadOnlyList<Vector2> p, IReadOnlyList<Vector2> q)
        {
            if (p == null || q == null) return 0;
            int count = 0;
            for (int i = 0; i + 1 < p.Count; i++)
            {
                for (int j = 0; j + 1 < q.Count; j++)
                {
                    if (SegmentsCrossProper(p[i], p[i + 1], q[j], q[j + 1])) count++;
                }
            }
            return count;
        }

        /// <summary>线段严格相交（交点参数都在 (ε, 1-ε)；平行/共线/共享端点不算）。</summary>
        public static bool SegmentsCrossProper(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            Vector2 r = b - a, s = d - c;
            float denom = Cross(r, s);
            if (MathF.Abs(denom) < 1e-6f) return false;
            Vector2 ac = c - a;
            float t = Cross(ac, s) / denom;
            float u = Cross(ac, r) / denom;
            const float eps = 1e-4f;
            return t > eps && t < 1f - eps && u > eps && u < 1f - eps;
        }

        /// <summary>正交段（水平或竖直）与矩形是否相交（含膨胀量）。</summary>
        public static bool OrthoSegmentHitsRect(Vector2 a, Vector2 b, GraphRect r, float inflate = ObstacleInflate)
        {
            float l = r.X - inflate, t = r.Y - inflate, rr = r.Right + inflate, bb = r.Bottom + inflate;
            if (MathF.Abs(a.Y - b.Y) < 1e-4f)   // 水平段
            {
                float y = a.Y;
                float x0 = MathF.Min(a.X, b.X), x1 = MathF.Max(a.X, b.X);
                return y >= t && y <= bb && x0 <= rr && x1 >= l;
            }
            if (MathF.Abs(a.X - b.X) < 1e-4f)   // 竖直段
            {
                float x = a.X;
                float y0 = MathF.Min(a.Y, b.Y), y1 = MathF.Max(a.Y, b.Y);
                return x >= l && x <= rr && y0 <= bb && y1 >= t;
            }
            return false;   // 非正交段不参与本判定
        }

        // ==================== 内部实现 ====================

        /// <summary>lane 序号 → 通道偏移（0, +1, -1, +2, -2, ...）× 步长：让同通道多线对称错开。</summary>
        private static float LaneOffset(int lane)
        {
            if (lane <= 0) return 0f;
            int mag = (lane + 1) / 2;
            float sign = lane % 2 == 1 ? 1f : -1f;
            return sign * mag * LaneStep;
        }

        private static float Cross(Vector2 v, Vector2 w) => v.X * w.Y - v.Y * w.X;

        private static void AddPoint(List<Vector2> pts, Vector2 p)
        {
            if (pts.Count > 0 && Vector2.DistanceSquared(pts[pts.Count - 1], p) < 1e-4f) return;
            pts.Add(p);
        }

        /// <summary>路径是否与任一障碍相交（<paramref name="skipEnds"/> = 跳过首/末 stub 段）。</summary>
        private static bool PathHitsObstacles(IReadOnlyList<Vector2> pts, IReadOnlyList<GraphRect> obstacles,
            bool skipEnds = false)
        {
            if (obstacles == null || obstacles.Count == 0) return false;
            int i0 = skipEnds ? 1 : 0;
            int i1 = skipEnds ? pts.Count - 2 : pts.Count - 1;
            for (int i = i0; i < i1; i++)
            {
                for (int k = 0; k < obstacles.Count; k++)
                {
                    if (OrthoSegmentHitsRect(pts[i], pts[i + 1], obstacles[k])) return true;
                }
            }
            return false;
        }

        private static List<GraphRect> Exclude(IReadOnlyList<GraphRect> obstacles, GraphRect from, GraphRect to)
        {
            var list = new List<GraphRect>();
            if (obstacles == null) return list;
            foreach (var r in obstacles)
            {
                if (r.ApproxEquals(from) || r.ApproxEquals(to)) continue;
                list.Add(r);
            }
            return list;
        }

        /// <summary>
        /// 竖直通道（三段 Z 形）避障：x ∈ [xa, xb] 内步进找无碰撞候选。
        /// ★ 检测<b>整条候选路径</b>（而非只看竖直段）——Z 形的两个水平臂同样可能穿过中间节点
        /// （实测：350 宽通道位上挑到竖直段空位后，入口水平臂仍横穿障碍）。
        /// </summary>
        private static float ResolveChannelX(float cx, float xa, float xb, Vector2 p0, Vector2 a, Vector2 b,
            Vector2 p1, IReadOnlyList<GraphRect> obstacles)
        {
            if (obstacles.Count == 0) return cx;
            for (int k = 0; k <= MaxObstacleTries; k++)
            {
                float cand = Math.Clamp(cx + LaneOffset(k), xa, xb);
                var trial = new List<Vector2> { p0, a, new(cand, a.Y), new(cand, b.Y), b, p1 };
                if (!PathHitsObstacles(trial, obstacles, skipEnds: true)) return cand;
            }
            return cx;
        }

        /// <summary>水平通道（三段 Z 形，垂直相对）避障：y ∈ [ya, yb] 内步进，检测整条候选路径。</summary>
        private static float ResolveChannelY2(float cy, float ya, float yb, Vector2 p0, Vector2 a, Vector2 b,
            Vector2 p1, IReadOnlyList<GraphRect> obstacles)
        {
            if (obstacles.Count == 0) return cy;
            for (int k = 0; k <= MaxObstacleTries; k++)
            {
                float cand = Math.Clamp(cy + LaneOffset(k), ya, yb);
                var trial = new List<Vector2> { p0, a, new(a.X, cand), new(b.X, cand), b, p1 };
                if (!PathHitsObstacles(trial, obstacles, skipEnds: true)) return cand;
            }
            return cy;
        }

        /// <summary>五段回绕的水平通道避障（水平相对、空间不足时）：cy 自由 ⇒ 步进找无碰撞候选。</summary>
        private static float ResolveChannelY(float cy0, Vector2 a, Vector2 b, IReadOnlyList<GraphRect> obstacles)
        {
            if (obstacles.Count == 0) return cy0;
            for (int k = 0; k <= MaxObstacleTries; k++)
            {
                float cy = cy0 + LaneOffset(k);
                var trial = new List<Vector2> { a, new(a.X, cy), new(b.X, cy), b };
                if (!PathHitsObstacles(trial, obstacles)) return cy;
            }
            return cy0;
        }

        /// <summary>五段回绕的竖直通道避障（垂直相对、空间不足时）。</summary>
        private static float ResolveChannelX2(float cx0, Vector2 a, Vector2 b, IReadOnlyList<GraphRect> obstacles)
        {
            if (obstacles.Count == 0) return cx0;
            for (int k = 0; k <= MaxObstacleTries; k++)
            {
                float cx = cx0 + LaneOffset(k);
                var trial = new List<Vector2> { a, new(cx, a.Y), new(cx, b.Y), b };
                if (!PathHitsObstacles(trial, obstacles)) return cx;
            }
            return cx0;
        }

        /// <summary>
        /// <b>自环路径</b>（同一节点的自身过渡）：从出边绕节点外侧回到入边（上方优先、碰撞换下方）。
        /// 形态 = 五段回绕（出 stub → 外侧通道 → 入 stub）。
        /// </summary>
        private static void BuildSelfLoopPath(List<Vector2> pts, Vector2 p0, GraphSide outSide, Vector2 p1,
            GraphSide inSide, GraphRect rect, IReadOnlyList<GraphRect> obstacles, int lane)
        {
            Vector2 a = new(p0.X + DirX(outSide) * StubLength, p0.Y + DirY(outSide) * StubLength);
            // ★ 入侧 stub 也沿"该方位的向外法线"：Left 端口 ⇒ B 在 p1 左侧（而非右侧）。
            //   写成相减会让 B 落进目标节点内部、末段方向反转（实测：末段 -18 而非 +18）。
            Vector2 b = new(p1.X + DirX(inSide) * StubLength, p1.Y + DirY(inSide) * StubLength);
            AddPoint(pts, a);

            if (IsHorizontal(outSide))
            {
                float gap = ChannelGap + MathF.Max(0f, lane) * LaneStep;
                float[] candidates = { rect.Y - gap, rect.Bottom + gap };
                foreach (float cy in candidates)
                {
                    var trial = new List<Vector2> { a, new(a.X, cy), new(b.X, cy), b };
                    if (!PathHitsObstacles(trial, obstacles))
                    {
                        AddPoint(pts, new Vector2(a.X, cy));
                        AddPoint(pts, new Vector2(b.X, cy));
                        AddPoint(pts, b);
                        AddPoint(pts, p1);
                        return;
                    }
                }
                float fallbackY = candidates[0];
                AddPoint(pts, new Vector2(a.X, fallbackY));
                AddPoint(pts, new Vector2(b.X, fallbackY));
            }
            else
            {
                float gap = ChannelGap + MathF.Max(0f, lane) * LaneStep;
                float[] candidates = { rect.X - gap, rect.Right + gap };
                foreach (float cx in candidates)
                {
                    var trial = new List<Vector2> { a, new(cx, a.Y), new(cx, b.Y), b };
                    if (!PathHitsObstacles(trial, obstacles))
                    {
                        AddPoint(pts, new Vector2(cx, a.Y));
                        AddPoint(pts, new Vector2(cx, b.Y));
                        AddPoint(pts, b);
                        AddPoint(pts, p1);
                        return;
                    }
                }
                float fallbackX = candidates[0];
                AddPoint(pts, new Vector2(fallbackX, a.Y));
                AddPoint(pts, new Vector2(fallbackX, b.Y));
            }

            AddPoint(pts, b);
            AddPoint(pts, p1);
        }
    }

    /// <summary>端口命中结果（节点 + 逻辑方向 + 几何方位 + 槽位号）。</summary>
    public readonly struct GraphPortHit
    {
        public readonly GraphNode Node;
        public readonly GraphPortIO IO;
        public readonly GraphSide Side;
        public readonly int Slot;
        public readonly Vector2 Point;

        public GraphPortHit(GraphNode node, GraphPortIO io, GraphSide side, int slot, Vector2 point)
        {
            Node = node;
            IO = io;
            Side = side;
            Slot = slot;
            Point = point;
        }
    }

    /// <summary>
    /// <b>一条边的路由结果</b>（聚合组共享）：同一对「源 → 目标」的多条过渡合并为一条渲染线
    /// （<see cref="Group"/> 计数 &gt; 1 时渲染 ×N 徽标），数据模型不变（落盘仍是多条 <see cref="GraphEdge"/>）。
    /// </summary>
    public sealed class GraphEdgeRoute
    {
        /// <summary>代表边（聚合组首条；命中 / 右键菜单用它）。</summary>
        public GraphEdge Edge { get; init; } = new();

        /// <summary>聚合组（≥ 1 条；[0] == <see cref="Edge"/>）。</summary>
        public List<GraphEdge> Group { get; init; } = new();

        /// <summary>圆角后的折线（画布坐标）——渲染与命中口径。</summary>
        public List<Vector2> Path { get; init; } = new();

        /// <summary>圆角前的正交折线（画布坐标）——断言口径（严格横平竖直）。</summary>
        public List<Vector2> RawPath { get; init; } = new();

        /// <summary>标签 / 徽标锚点（折线弧长中点，画布坐标）。</summary>
        public Vector2 LabelAnchor { get; init; }

        /// <summary>组内是否有选中项（渲染高亮用）。</summary>
        public bool AnySelected
        {
            get
            {
                for (int i = 0; i < Group.Count; i++)
                    if (Group[i].IsSelected) return true;
                return false;
            }
        }
    }

    /// <summary>
    /// <b>每帧布局快照</b>（P2 统一几何真源）：节点可视矩形 + 端口槽位 + 连线折线。
    /// 渲染 / 命中 / 拖拽 / 连线预览全部读它，保证"画出来的"与"点得到的"是同一套几何。
    /// 由 <see cref="Build"/> 纯函数构建（测量函数注入）⇒ 可无窗口断言。
    /// </summary>
    public sealed class GraphSceneLayout
    {
        /// <summary>节点 Id → 可视矩形（画布坐标）。</summary>
        public readonly Dictionary<string, GraphRect> Rects = new(StringComparer.Ordinal);

        /// <summary>节点 Id → 主属性显示名（null = 无）。</summary>
        public readonly Dictionary<string, string?> Labels = new(StringComparer.Ordinal);

        /// <summary>节点 Id → 主属性值折行（渲染直接复用，不再二次换行）。</summary>
        public readonly Dictionary<string, List<string>> ValueLines = new(StringComparer.Ordinal);

        /// <summary>节点 Id → 各方位输出槽位数（索引 = <see cref="GraphSide"/>）。</summary>
        public readonly Dictionary<string, int[]> OutSlots = new(StringComparer.Ordinal);

        /// <summary>节点 Id → 各方位输入槽位数（索引 = <see cref="GraphSide"/>）。</summary>
        public readonly Dictionary<string, int[]> InSlots = new(StringComparer.Ordinal);

        /// <summary>全部障碍矩形（画布坐标；路由内部按需排除源/目标）。</summary>
        public readonly List<GraphRect> AllRects = new();

        /// <summary>每条聚合组的路由（渲染 / 交叉统计用）。</summary>
        public readonly List<GraphEdgeRoute> Routes = new();

        /// <summary>任意边 → 其所属聚合组的路由（组内共享同一条折线）。</summary>
        public readonly Dictionary<GraphEdge, GraphEdgeRoute> RouteOf = new();

        /// <summary>
        /// <b>构建布局</b>：① 算节点可视矩形与主属性折行；② 按「源→目标」聚合过渡；
        /// ③ 方位选择 + 槽位分配（每聚合组占 1 个槽位）；④ 正交圆角路由（lane 错开 + 避障）。
        /// </summary>
        public static GraphSceneLayout Build(GraphDocument doc, IGraphHost host, GraphNodeMetrics metrics)
        {
            var layout = new GraphSceneLayout();
            if (doc == null) return layout;

            var measure = metrics.Measure ?? GraphNodeMetrics.Default.Measure;

            // ① 节点可视矩形 + 主属性折行
            foreach (var node in doc.Nodes)
            {
                var primary = PrimaryParam(doc, host, node);
                string? label = primary?.Display;
                var lines = new List<string>();
                if (primary != null)
                {
                    string raw = GraphParamStore.Get(node.Payload, primary.Name, primary.Default);
                    float maxW = MathF.Max(metrics.MinWrapWidth, node.Width - 2f * metrics.PadX);
                    lines = GraphTextLayout.WrapLines(string.IsNullOrEmpty(raw) ? "-" : raw, maxW, measure);
                }

                float bodyH = (label != null ? metrics.LineHeight : 0f)
                              + MathF.Max(1, lines.Count) * metrics.LineHeight;
                float h = MathF.Max(node.Height,
                    metrics.HeaderHeight + metrics.PadY + bodyH + metrics.PadY);

                var rect = new GraphRect(node.X, node.Y, node.Width, h);
                layout.Rects[node.Id] = rect;
                layout.Labels[node.Id] = label;
                layout.ValueLines[node.Id] = lines;
                layout.OutSlots[node.Id] = new int[4];
                layout.InSlots[node.Id] = new int[4];
                layout.AllRects.Add(rect);
            }

            // ② 聚合：同一对「源 → 目标」的过渡合并为一组（渲染 1 条线 + ×N 徽标）
            var groups = new List<List<GraphEdge>>();
            var groupKey = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var e in doc.Edges)
            {
                if (layout.Rects.ContainsKey(e.FromNode) == false || layout.Rects.ContainsKey(e.ToNode) == false)
                    continue;   // 悬空边跳过（与文档加载期一致）
                string key = e.FromNode + "\u0001" + e.ToNode;
                if (!groupKey.TryGetValue(key, out int gi))
                {
                    gi = groups.Count;
                    groupKey[key] = gi;
                    groups.Add(new List<GraphEdge>());
                }
                groups[gi].Add(e);
            }

            // ③ 方位选择 + 槽位分配（两遍：先总数、再序号）
            var sides = new (GraphSide Out, GraphSide In)[groups.Count];
            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                sides[i] = GraphRouting.ChooseSides(layout.Rects[g[0].FromNode], layout.Rects[g[0].ToNode]);
            }

            var outCount = new Dictionary<string, int>(StringComparer.Ordinal);
            var inCount = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                string ko = SlotKey(g[0].FromNode, sides[i].Out);
                string ki = SlotKey(g[0].ToNode, sides[i].In);
                outCount[ko] = GetOrZero(outCount, ko) + 1;
                inCount[ki] = GetOrZero(inCount, ki) + 1;
            }
            var outCursor = new Dictionary<string, int>(StringComparer.Ordinal);
            var inCursor = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                string fromId = g[0].FromNode, toId = g[0].ToNode;
                var fromRect = layout.Rects[fromId];
                var toRect = layout.Rects[toId];
                var (outSide, inSide) = sides[i];

                string ko = SlotKey(fromId, outSide);
                string ki = SlotKey(toId, inSide);
                int outSlot = GetOrZero(outCursor, ko);
                int inSlot = GetOrZero(inCursor, ki);
                outCursor[ko] = outSlot + 1;
                inCursor[ki] = inSlot + 1;

                // 槽位数记账（渲染端口圆点 / 命中检测用）
                layout.OutSlots[fromId][(int)outSide]++;
                layout.InSlots[toId][(int)inSide]++;

                Vector2 p0 = GraphRouting.SlotPoint(fromRect, outSide, outSlot, GetOrZero(outCount, ko));
                Vector2 p1 = GraphRouting.SlotPoint(toRect, inSide, inSlot, GetOrZero(inCount, ki));

                // ★ lane = 全局路由序号（0, 1, 2, ...）：偏移序列 0 / +12 / -12 / +24 …
                //   以"端点对"为单位分组不够——不同端点对也可能撞进同一条通道（实测 2×2 对角场景），
                //   全局序号让任何同通道的线都错开；单条边场景恒为 lane 0（通道落在中点，行为不变）。
                int lane = i;

                var raw = GraphRouting.BuildPath(p0, outSide, p1, inSide, fromRect, toRect, layout.AllRects, lane);
                var path = GraphRouting.RoundCorners(raw, GraphRouting.CornerRadius);
                var route = new GraphEdgeRoute
                {
                    Edge = g[0],
                    Group = g,
                    RawPath = raw,
                    Path = path,
                    LabelAnchor = GraphRouting.PolylineMidPoint(path),
                };
                layout.Routes.Add(route);
                foreach (var e in g) layout.RouteOf[e] = route;
            }

            return layout;
        }

        /// <summary>单节点可视矩形（不含路由；auto-fit 的探测路径用它，避免整图重建两次）。</summary>
        public static GraphRect MeasureNodeRect(GraphNode node, GraphDocument doc, IGraphHost host,
            GraphNodeMetrics metrics)
        {
            var measure = metrics.Measure ?? GraphNodeMetrics.Default.Measure;
            var primary = PrimaryParam(doc, host, node);
            string? label = primary?.Display;
            int lineCount = 1;
            if (primary != null)
            {
                string raw = GraphParamStore.Get(node.Payload, primary.Name, primary.Default);
                float maxW = MathF.Max(metrics.MinWrapWidth, node.Width - 2f * metrics.PadX);
                lineCount = Math.Max(1, GraphTextLayout.WrapLines(
                    string.IsNullOrEmpty(raw) ? "-" : raw, maxW, measure).Count);
            }
            float bodyH = (label != null ? metrics.LineHeight : 0f) + lineCount * metrics.LineHeight;
            float h = MathF.Max(node.Height, metrics.HeaderHeight + metrics.PadY + bodyH + metrics.PadY);
            return new GraphRect(node.X, node.Y, node.Width, h);
        }

        /// <summary>某节点某方位的槽位数（<paramref name="output"/> 区分出/入侧）。</summary>
        public int SlotCount(string nodeId, GraphSide side, bool output)
        {
            var map = output ? OutSlots : InSlots;
            if (!map.TryGetValue(nodeId, out var arr)) return 0;
            return arr[(int)side];
        }

        /// <summary>
        /// <b>端口命中</b>（P2 槽位版）：遍历节点的四个方位（含尚无槽位的方位，按单槽位中点检测 ⇒
        /// 允许"拖到任意边新建连线"），取最近者。
        /// </summary>
        /// <param name="wantInput">是否接受输入端口（拖拽落点用）。</param>
        /// <param name="wantOutput">是否接受输出端口（拖拽起点用）。</param>
        /// <param name="requireOutside">
        /// true ⇒ 只接受落在该方位<b>边缘或外侧</b>的点（起拖端口时必须开）——
        /// 否则"鼠标在节点内部靠近边缘"会被端口抢走，节点再也拖不动。
        /// </param>
        public GraphPortHit? HitPort(IReadOnlyList<GraphNode> nodes, float x, float y, float radius,
            bool wantInput, bool wantOutput, bool requireOutside = false)
        {
            GraphNode? bestNode = null;
            GraphPortIO bestIO = GraphPortIO.Output;
            GraphSide bestSide = GraphSide.Right;
            int bestSlot = 0;
            Vector2 bestPoint = Vector2.Zero;
            float bestDist = radius;

            for (int ni = nodes.Count - 1; ni >= 0; ni--)   // 倒序：后加入者优先（与绘制/命中顺序一致）
            {
                var node = nodes[ni];
                if (!Rects.TryGetValue(node.Id, out var rect)) continue;
                for (int s = 0; s < 4; s++)
                {
                    var side = (GraphSide)s;
                    if (requireOutside && !IsOutsideSide(rect, side, x, y)) continue;
                    if (wantOutput)
                    {
                        int n = Math.Max(1, SlotCount(node.Id, side, true));
                        int slot = GraphRouting.HitSlot(rect, side, n, x, y, bestDist);
                        if (slot >= 0)
                        {
                            var p = GraphRouting.SlotPoint(rect, side, slot, n);
                            float d = Vector2.Distance(new Vector2(x, y), p);
                            // ★ 平局保持"先命中者"（Output 分支在前）⇒ 端口重合时优先起拖新连线
                            if (bestNode == null || d < bestDist - 1e-4f)
                            {
                                bestDist = d; bestNode = node; bestIO = GraphPortIO.Output;
                                bestSide = side; bestSlot = slot; bestPoint = p;
                            }
                        }
                    }
                    if (wantInput)
                    {
                        int n = Math.Max(1, SlotCount(node.Id, side, false));
                        int slot = GraphRouting.HitSlot(rect, side, n, x, y, bestDist);
                        if (slot >= 0)
                        {
                            var p = GraphRouting.SlotPoint(rect, side, slot, n);
                            float d = Vector2.Distance(new Vector2(x, y), p);
                            if (bestNode == null || d < bestDist - 1e-4f)
                            {
                                bestDist = d; bestNode = node; bestIO = GraphPortIO.Input;
                                bestSide = side; bestSlot = slot; bestPoint = p;
                            }
                        }
                    }
                }
                if (bestNode != null) break;   // 顶层节点优先：命中即停（避免被下层节点的近似槽位抢走）
            }

            if (bestNode == null) return null;
            return new GraphPortHit(bestNode, bestIO, bestSide, bestSlot, bestPoint);
        }

        /// <summary>
        /// 点是否位于指定方位的"边缘带"内（外侧不限；内侧深度 ≤ <see cref="PortEdgeDepth"/>）。
        /// ★ 2026-10-16 修正：旧实现容差恒 1 画布单位（≈0.67 屏幕 px）——用户瞄准端口圆点（画在边缘线上）
        /// 稍偏内侧即 miss ⇒ 起拖被误判为拖动节点、落线打不中目标端口。容差改由 <see cref="PortEdgeDepth"/> 定义。
        /// </summary>
        private static bool IsOutsideSide(GraphRect r, GraphSide side, float x, float y)
        {
            const float tol = GraphRouting.PortEdgeDepth;
            return side switch
            {
                GraphSide.Right => x >= r.Right - tol,
                GraphSide.Left => x <= r.X + tol,
                GraphSide.Bottom => y >= r.Bottom - tol,
                _ => y <= r.Y + tol,
            };
        }

        /// <summary>
        /// <b>节点命中（可视矩形口径）</b>：倒序扫描 ⇒ 后加入者优先。
        /// </summary>
        public GraphNode? HitTestNode(IReadOnlyList<GraphNode> nodes, float x, float y)
        {
            for (int i = nodes.Count - 1; i >= 0; i--)
            {
                var node = nodes[i];
                if (Rects.TryGetValue(node.Id, out var rect) && rect.Contains(x, y)) return node;
            }
            return null;
        }

        /// <summary>
        /// <b>连线命中（折线口径）</b>：返回离点最近且在阈值内的边；聚合组内返回<b>代表边</b>。
        /// 重叠/交叉处取最近者（便于在交叉线中选中目标过渡）。
        /// </summary>
        public GraphEdge? HitTestEdge(float x, float y, float threshold)
        {
            var point = new Vector2(x, y);
            GraphEdge? best = null;
            float bestDist = threshold;
            foreach (var route in Routes)
            {
                float d = GraphRouting.DistanceToPolyline(route.Path, point);
                if (d < bestDist) { bestDist = d; best = route.Edge; }
            }
            return best;
        }

        // ==================== 内部辅助 ====================

        private static string SlotKey(string nodeId, GraphSide side) => nodeId + "\u0001" + (int)side;

        private static int GetOrZero(Dictionary<string, int> map, string key)
            => map.TryGetValue(key, out int v) ? v : 0;

        private static GraphParamDef? PrimaryParam(GraphDocument doc, IGraphHost host, GraphNode node)
        {
            var schema = host?.GetNodeParamSchema(doc, node);
            if (schema == null) return null;
            foreach (var def in schema)
            {
                if (def != null && !string.IsNullOrEmpty(def.Name)) return def;
            }
            return null;
        }
    }
}
