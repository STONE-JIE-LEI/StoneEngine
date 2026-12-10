using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.GUI
{
    /// <summary>选中框上的缩放手柄。</summary>
    public enum GuiHandleKind
    {
        /// <summary>没有手柄。</summary>
        None,
        /// <summary>左上角。</summary>
        TopLeft,
        /// <summary>上边中。</summary>
        Top,
        /// <summary>右上角。</summary>
        TopRight,
        /// <summary>右边中。</summary>
        Right,
        /// <summary>右下角。</summary>
        BottomRight,
        /// <summary>下边中。</summary>
        Bottom,
        /// <summary>左下角。</summary>
        BottomLeft,
        /// <summary>左边中。</summary>
        Left,
    }

    /// <summary>控件树的一个布局条目（控件 + 绝对设计矩形）。</summary>
    public readonly struct GuiLayoutEntry
    {
        /// <summary>控件数据。</summary>
        public GuiNodeData Node { get; }

        /// <summary>绝对设计矩形（父链偏移已叠加）。</summary>
        public Rectangle Rect { get; }

        /// <summary>层级（根 = 0）。</summary>
        public int Depth { get; }

        /// <summary>父控件（根为 null）。</summary>
        public GuiNodeData? Parent { get; }

        /// <summary>自身及所有祖先是否可见（命中测试只考虑可见控件）。</summary>
        public bool Visible { get; }

        /// <summary>创建布局条目。</summary>
        public GuiLayoutEntry(GuiNodeData node, Rectangle rect, int depth, GuiNodeData? parent, bool visible)
        {
            Node = node;
            Rect = rect;
            Depth = depth;
            Parent = parent;
            Visible = visible;
        }
    }

    /// <summary>对齐参考线（设计坐标；Position 为 X 或 Y）。</summary>
    public readonly struct GuiGuide
    {
        /// <summary>true = 竖线（X 对齐），false = 横线（Y 对齐）。</summary>
        public bool Vertical { get; }

        /// <summary>线位置（竖线的 X / 横线的 Y）。</summary>
        public int Position { get; }

        /// <summary>线段起点（竖线为 Y，横线为 X）。</summary>
        public int From { get; }

        /// <summary>线段终点。</summary>
        public int To { get; }

        /// <summary>创建参考线。</summary>
        public GuiGuide(bool vertical, int position, int from, int to)
        {
            Vertical = vertical;
            Position = position;
            From = Math.Min(from, to);
            To = Math.Max(from, to);
        }
    }

    /// <summary>
    /// 控件树设计坐标布局：绝对矩形、命中测试、缩放手柄、网格/参考线吸附。
    /// <para>
    /// ★ 全部是<b>纯函数</b>（不碰 ImGui / 鼠标 / 渲染），ConsoleVerify 可直接断言。
    /// 坐标语义与运行时 <c>Control</c> 一致：<see cref="GuiNodeData.X"/>/<see cref="GuiNodeData.Y"/>
    /// 相对父容器，根相对桌面原点；绝对矩形 = 父链偏移叠加。
    /// </para>
    /// </summary>
    public static class GuiTreeLayout
    {
        /// <summary>默认网格吸附步长（设计像素）。</summary>
        public const int DefaultSnapStep = 8;

        /// <summary>默认手柄边长（设计像素，视口 1:1 时等于屏幕像素）。</summary>
        public const int DefaultHandleSize = 8;

        /// <summary>默认对齐吸附阈值（设计像素）。</summary>
        public const int DefaultSnapThreshold = 6;

        /// <summary>最小控件尺寸（宽/高都不小于 1，与序列化归一化一致）。</summary>
        public const int MinSize = 1;

        /// <summary>
        /// 深度优先展开控件树（含隐藏控件；顺序 = 绘制顺序，父在前）。
        /// <para>
        /// <paramref name="rectOverride"/>：对个别节点改用外部给的**绝对矩形**（例如 TabPage 的
        /// 实际页面区域由运行时 TabControl 决定，资产里的 x/y/w/h 只是占位），其子孙仍相对它计算。
        /// </para>
        /// </summary>
        public static List<GuiLayoutEntry> Flatten(GuiNodeData? root,
            Func<GuiNodeData, Rectangle?>? rectOverride = null,
            Func<GuiNodeData, bool>? visibleOverride = null)
        {
            var result = new List<GuiLayoutEntry>();
            if (root != null) FlattenInto(root, 0, 0, 0, null, true, result, rectOverride, visibleOverride);
            return result;
        }

        private static void FlattenInto(GuiNodeData node, int offsetX, int offsetY, int depth, GuiNodeData? parent,
            bool inheritedVisible, List<GuiLayoutEntry> output,
            Func<GuiNodeData, Rectangle?>? rectOverride, Func<GuiNodeData, bool>? visibleOverride)
        {
            Rectangle rect;
            Rectangle? overridden = rectOverride?.Invoke(node);
            if (overridden is Rectangle absolute)
            {
                rect = new Rectangle(absolute.X, absolute.Y,
                    Math.Max(MinSize, absolute.Width), Math.Max(MinSize, absolute.Height));
            }
            else
            {
                rect = new Rectangle(offsetX + node.X, offsetY + node.Y,
                    Math.Max(MinSize, node.Width), Math.Max(MinSize, node.Height));
            }
            bool visible = inheritedVisible && node.Visible && (visibleOverride?.Invoke(node) ?? true);
            output.Add(new GuiLayoutEntry(node, rect, depth, parent, visible));
            List<GuiNodeData>? children = node.Children;
            if (children == null) return;
            foreach (GuiNodeData child in children)
                FlattenInto(child, rect.X, rect.Y, depth + 1, node, visible, output, rectOverride, visibleOverride);
        }

        /// <summary>取某控件的绝对设计矩形（找不到返回空矩形）。</summary>
        public static Rectangle AbsoluteRect(GuiNodeData? root, GuiNodeData? target,
            Func<GuiNodeData, Rectangle?>? rectOverride = null)
        {
            if (root == null || target == null) return Rectangle.Empty;
            foreach (GuiLayoutEntry entry in Flatten(root, rectOverride))
            {
                if (ReferenceEquals(entry.Node, target)) return entry.Rect;
            }
            return Rectangle.Empty;
        }

        /// <summary>取父控件（根返回 null）。</summary>
        public static GuiNodeData? FindParent(GuiNodeData? root, GuiNodeData? target)
        {
            if (root == null || target == null) return null;
            foreach (GuiLayoutEntry entry in Flatten(root))
            {
                if (ReferenceEquals(entry.Node, target)) return entry.Parent;
            }
            return null;
        }

        /// <summary>取控件在其父容器中的索引（找不到 -1）。</summary>
        public static int IndexInParent(GuiNodeData? root, GuiNodeData? target)
        {
            GuiNodeData? parent = FindParent(root, target);
            return parent?.Children?.IndexOf(target!) ?? -1;
        }

        /// <summary>控件在树中的深度（根 = 0；找不到 -1）。</summary>
        public static int DepthOf(GuiNodeData? root, GuiNodeData? target)
        {
            if (root == null || target == null) return -1;
            foreach (GuiLayoutEntry entry in Flatten(root))
            {
                if (ReferenceEquals(entry.Node, target)) return entry.Depth;
            }
            return -1;
        }

        /// <summary>
        /// 命中测试：与 Desktop.FindDeepestHoveredControl 同口径——按**绘制顺序从后往前**
        /// 返回第一个命中的可见控件。上层控件（后绘）先命中并阻断下层控件，只有
        /// InputTransparent 容器才允许在自身无子控件命中时继续向下穿透。
        /// 容器会裁剪子控件；ToolTip 等非视觉层不参与命中。
        /// </summary>
        public static GuiNodeData? HitTest(GuiNodeData? root, Vector2 point,
            Func<GuiNodeData, Rectangle?>? rectOverride = null,
            Func<GuiNodeData, bool>? visibleOverride = null)
            => HitTest(root, point, out _, rectOverride, visibleOverride);

        /// <inheritdoc cref="HitTest(GuiNodeData?, Vector2, Func{GuiNodeData, Rectangle?>?, Func{GuiNodeData, bool>?)"/>
        public static GuiNodeData? HitTest(GuiNodeData? root, Vector2 point, out GuiLayoutEntry hit,
            Func<GuiNodeData, Rectangle?>? rectOverride = null,
            Func<GuiNodeData, bool>? visibleOverride = null)
        {
            hit = default;
            if (root == null) return null;
            List<GuiLayoutEntry> entries = Flatten(root, rectOverride, visibleOverride);
            int px = (int)MathF.Floor(point.X);
            int py = (int)MathF.Floor(point.Y);

            // Flatten 顺序 = 绘制顺序（父在前）；倒序 = 最上层 -> 最下层。
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                GuiLayoutEntry entry = entries[i];
                if (!entry.Visible) continue;
                if (GuiControlFactory.IsNonVisual(entry.Node.Type)) continue;
                if (!entry.Rect.Contains(px, py)) continue;
                if (!AncestorsContain(entries, entry, point)) continue;
                // 输入穿透容器不接收自身命中；若其子控件已在上方被检查且命中，会先返回。
                if (entry.Node.InputTransparent == true) continue;
                hit = entry;
                return entry.Node;
            }
            return null;
        }

        private static bool AncestorsContain(List<GuiLayoutEntry> entries, GuiLayoutEntry entry, Vector2 point)
        {
            GuiNodeData? parent = entry.Parent;
            int px = (int)MathF.Floor(point.X);
            int py = (int)MathF.Floor(point.Y);
            while (parent != null)
            {
                bool found = false;
                for (int i = entries.Count - 1; i >= 0; i--)
                {
                    if (!ReferenceEquals(entries[i].Node, parent)) continue;
                    found = true;
                    if (!entries[i].Rect.Contains(px, py)) return false;
                    parent = entries[i].Parent;
                    break;
                }
                if (!found) break;
            }
            return true;
        }

        /// <summary>手柄矩形（边长 <paramref name="handleSize"/>，边中手柄居中于该边）。</summary>
        public static Rectangle HandleRect(Rectangle rect, GuiHandleKind kind, int handleSize = DefaultHandleSize)
        {
            int s = Math.Max(2, handleSize);
            int half = s / 2;
            return kind switch
            {
                GuiHandleKind.TopLeft => new Rectangle(rect.Left, rect.Top, s, s),
                GuiHandleKind.Top => new Rectangle(rect.Center.X - half, rect.Top, s, s),
                GuiHandleKind.TopRight => new Rectangle(rect.Right - s, rect.Top, s, s),
                GuiHandleKind.Right => new Rectangle(rect.Right - s, rect.Center.Y - half, s, s),
                GuiHandleKind.BottomRight => new Rectangle(rect.Right - s, rect.Bottom - s, s, s),
                GuiHandleKind.Bottom => new Rectangle(rect.Center.X - half, rect.Bottom - s, s, s),
                GuiHandleKind.BottomLeft => new Rectangle(rect.Left, rect.Bottom - s, s, s),
                GuiHandleKind.Left => new Rectangle(rect.Left, rect.Center.Y - half, s, s),
                _ => Rectangle.Empty,
            };
        }

        /// <summary>命中的手柄（角优先于边；未命中返回 None）。</summary>
        public static GuiHandleKind HandleAt(Rectangle rect, Vector2 point, int handleSize = DefaultHandleSize)
        {
            int px = (int)MathF.Floor(point.X);
            int py = (int)MathF.Floor(point.Y);
            GuiHandleKind[] order =
            {
                GuiHandleKind.TopLeft, GuiHandleKind.TopRight,
                GuiHandleKind.BottomLeft, GuiHandleKind.BottomRight,
                GuiHandleKind.Top, GuiHandleKind.Bottom,
                GuiHandleKind.Left, GuiHandleKind.Right,
            };
            foreach (GuiHandleKind kind in order)
            {
                if (HandleRect(rect, kind, handleSize).Contains(px, py)) return kind;
            }
            return GuiHandleKind.None;
        }

        /// <summary>拖动整体（delta 四舍五入到设计像素）。</summary>
        public static Rectangle ApplyMove(Rectangle start, Vector2 delta)
            => new(start.X + (int)MathF.Round(delta.X), start.Y + (int)MathF.Round(delta.Y),
                start.Width, start.Height);

        /// <summary>按手柄拖拽计算新矩形（自动保持最小尺寸，反向拖不会翻转）。</summary>
        public static Rectangle ApplyResize(Rectangle start, GuiHandleKind kind, Vector2 delta, int minSize = MinSize)
        {
            int dx = (int)MathF.Round(delta.X);
            int dy = (int)MathF.Round(delta.Y);
            int left = start.Left;
            int top = start.Top;
            int right = start.Right;
            int bottom = start.Bottom;
            minSize = Math.Max(MinSize, minSize);

            bool west = kind is GuiHandleKind.Left or GuiHandleKind.TopLeft or GuiHandleKind.BottomLeft;
            bool east = kind is GuiHandleKind.Right or GuiHandleKind.TopRight or GuiHandleKind.BottomRight;
            bool north = kind is GuiHandleKind.Top or GuiHandleKind.TopLeft or GuiHandleKind.TopRight;
            bool south = kind is GuiHandleKind.Bottom or GuiHandleKind.BottomLeft or GuiHandleKind.BottomRight;

            if (west) left = Math.Min(left + dx, right - minSize);
            if (east) right = Math.Max(right + dx, left + minSize);
            if (north) top = Math.Min(top + dy, bottom - minSize);
            if (south) bottom = Math.Max(bottom + dy, top + minSize);

            return new Rectangle(left, top, right - left, bottom - top);
        }

        /// <summary>两个矩形是否相交（含边贴边为 false，与 UI 选择语义一致）。</summary>
        public static bool Intersects(Rectangle a, Rectangle b)
            => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

        /// <summary>由两个角点构造规范化矩形。</summary>
        public static Rectangle Normalize(Vector2 a, Vector2 b)
        {
            int x1 = (int)MathF.Floor(MathF.Min(a.X, b.X));
            int y1 = (int)MathF.Floor(MathF.Min(a.Y, b.Y));
            int x2 = (int)MathF.Ceiling(MathF.Max(a.X, b.X));
            int y2 = (int)MathF.Ceiling(MathF.Max(a.Y, b.Y));
            return new Rectangle(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));
        }

        /// <summary>把值吸附到最近的网格点（负数也正确）。</summary>
        public static int SnapToGrid(int value, int step)
        {
            if (step <= 1) return value;
            return (int)MathF.Round(value / (float)step) * step;
        }

        /// <summary>
        /// 计算吸附后的矩形：先对齐（左/中/右、上/中/下 对齐到 target 与 bounds 的对应边），
        /// 未对齐的轴再落到网格。返回的矩形是<b>绝对设计坐标</b>。
        /// </summary>
        /// <param name="proposed">拖动产生的原始矩形（绝对坐标）。</param>
        /// <param name="targets">参考矩形（同级控件等，绝对坐标）。</param>
        /// <param name="bounds">容器/设计框（绝对坐标，可空）。</param>
        /// <param name="gridStep">网格步长（&lt;=1 表示不吸附）。</param>
        /// <param name="useGrid">是否启用网格吸附。</param>
        /// <param name="threshold">对齐阈值（&gt;0）。</param>
        /// <param name="guides">输出的对齐参考线。</param>
        public static Rectangle SnapRect(Rectangle proposed, IReadOnlyList<Rectangle> targets, Rectangle? bounds,
            int gridStep, bool useGrid, int threshold, out List<GuiGuide> guides)
        {
            guides = new List<GuiGuide>();
            threshold = Math.Max(1, threshold);

            // 候选"对齐点"：自身左/中/右 vs 参考左/中/右（Y 轴同理）。
            var xTargets = new List<(int Pos, Rectangle Rect)>();
            var yTargets = new List<(int Pos, Rectangle Rect)>();
            void AddTarget(Rectangle rect)
            {
                xTargets.Add((rect.Left, rect));
                xTargets.Add((rect.Center.X, rect));
                xTargets.Add((rect.Right, rect));
                yTargets.Add((rect.Top, rect));
                yTargets.Add((rect.Center.Y, rect));
                yTargets.Add((rect.Bottom, rect));
            }
            if (targets != null)
            {
                foreach (Rectangle target in targets) AddTarget(target);
            }
            if (bounds is Rectangle area && area.Width > 0 && area.Height > 0) AddTarget(area);

            int bestDx = 0;
            int bestDxAbs = int.MaxValue;
            int dxPosition = 0;
            Rectangle dxRect = Rectangle.Empty;
            int[] ownX = { proposed.Left, proposed.Center.X, proposed.Right };
            foreach (int own in ownX)
            {
                foreach ((int pos, Rectangle rect) in xTargets)
                {
                    int delta = pos - own;
                    int abs = Math.Abs(delta);
                    if (abs > threshold || abs >= bestDxAbs) continue;
                    bestDxAbs = abs;
                    bestDx = delta;
                    dxPosition = pos;
                    dxRect = rect;
                }
            }

            int bestDy = 0;
            int bestDyAbs = int.MaxValue;
            int dyPosition = 0;
            Rectangle dyRect = Rectangle.Empty;
            int[] ownY = { proposed.Top, proposed.Center.Y, proposed.Bottom };
            foreach (int own in ownY)
            {
                foreach ((int pos, Rectangle rect) in yTargets)
                {
                    int delta = pos - own;
                    int abs = Math.Abs(delta);
                    if (abs > threshold || abs >= bestDyAbs) continue;
                    bestDyAbs = abs;
                    bestDy = delta;
                    dyPosition = pos;
                    dyRect = rect;
                }
            }

            var result = new Rectangle(proposed.X + bestDx, proposed.Y + bestDy, proposed.Width, proposed.Height);

            if (bestDxAbs != int.MaxValue)
            {
                guides.Add(new GuiGuide(true, dxPosition,
                    Math.Min(result.Top, dxRect.Top), Math.Max(result.Bottom, dxRect.Bottom)));
            }
            else if (useGrid && gridStep > 1)
            {
                result.X = SnapToGrid(result.X, gridStep);
            }

            if (bestDyAbs != int.MaxValue)
            {
                guides.Add(new GuiGuide(false, dyPosition,
                    Math.Min(result.Left, dyRect.Left), Math.Max(result.Right, dyRect.Right)));
            }
            else if (useGrid && gridStep > 1)
            {
                result.Y = SnapToGrid(result.Y, gridStep);
            }

            if (bounds is Rectangle area2 && area2.Width > 0 && area2.Height > 0)
            {
                result.X = Math.Clamp(result.X, area2.Left, Math.Max(area2.Left, area2.Right - result.Width));
                result.Y = Math.Clamp(result.Y, area2.Top, Math.Max(area2.Top, area2.Bottom - result.Height));
            }

            return result;
        }

        /// <summary>把绝对矩形换算回某父容器的本地 X/Y（宽高不变）。</summary>
        public static Rectangle ToLocal(Rectangle absolute, Rectangle parentAbsolute)
            => new(absolute.X - parentAbsolute.X, absolute.Y - parentAbsolute.Y, absolute.Width, absolute.Height);

        /// <summary>
        /// 按"整体框"缩放：把 <paramref name="rect"/> 按它相对 <paramref name="fromBounds"/> 的比例
        /// 映射到 <paramref name="toBounds"/>（多选整体缩放用；等比/非等比都支持）。
        /// </summary>
        public static Rectangle ScaleRect(Rectangle rect, Rectangle fromBounds, Rectangle toBounds)
        {
            float sx = toBounds.Width / (float)Math.Max(1, fromBounds.Width);
            float sy = toBounds.Height / (float)Math.Max(1, fromBounds.Height);
            return new Rectangle(
                toBounds.X + (int)MathF.Round((rect.X - fromBounds.X) * sx),
                toBounds.Y + (int)MathF.Round((rect.Y - fromBounds.Y) * sy),
                Math.Max(MinSize, (int)MathF.Round(rect.Width * sx)),
                Math.Max(MinSize, (int)MathF.Round(rect.Height * sy)));
        }

        /// <summary>对齐方式（多选布局工具）。</summary>
        public enum GuiAlignKind
        {
            /// <summary>左对齐。</summary>
            Left,
            /// <summary>水平居中（按整体框中线）。</summary>
            CenterX,
            /// <summary>右对齐。</summary>
            Right,
            /// <summary>上对齐。</summary>
            Top,
            /// <summary>垂直居中。</summary>
            CenterY,
            /// <summary>下对齐。</summary>
            Bottom,
        }

        /// <summary>
        /// 多选对齐：按这组矩形自己的外接框对齐（不传 <paramref name="bounds"/> 时）。
        /// 返回与输入等长的新矩形数组。
        /// </summary>
        public static Rectangle[] AlignRects(IReadOnlyList<Rectangle> rects, GuiAlignKind kind,
            Rectangle? bounds = null)
        {
            if (rects == null || rects.Count == 0) return Array.Empty<Rectangle>();
            Rectangle frame = bounds ?? UnionRect(rects);
            var result = new Rectangle[rects.Count];
            for (int i = 0; i < rects.Count; i++)
            {
                Rectangle r = rects[i];
                int x = r.X, y = r.Y;
                switch (kind)
                {
                    case GuiAlignKind.Left: x = frame.Left; break;
                    case GuiAlignKind.CenterX: x = frame.Center.X - r.Width / 2; break;
                    case GuiAlignKind.Right: x = frame.Right - r.Width; break;
                    case GuiAlignKind.Top: y = frame.Top; break;
                    case GuiAlignKind.CenterY: y = frame.Center.Y - r.Height / 2; break;
                    case GuiAlignKind.Bottom: y = frame.Bottom - r.Height; break;
                }
                result[i] = new Rectangle(x, y, r.Width, r.Height);
            }
            return result;
        }

        /// <summary>
        /// 等间距分布：按横/纵向排序，首尾不动，中间项让"间隙"等分。
        /// 少于 3 个时原样返回（复制输入）。
        /// </summary>
        public static Rectangle[] DistributeRects(IReadOnlyList<Rectangle> rects, bool horizontal)
        {
            if (rects == null || rects.Count == 0) return Array.Empty<Rectangle>();
            var result = new Rectangle[rects.Count];
            for (int i = 0; i < rects.Count; i++) result[i] = rects[i];
            if (rects.Count < 3) return result;

            var order = new List<int>(rects.Count);
            for (int i = 0; i < rects.Count; i++) order.Add(i);
            order.Sort((a, b) => horizontal
                ? rects[a].X.CompareTo(rects[b].X)
                : rects[a].Y.CompareTo(rects[b].Y));

            int first = order[0];
            int last = order[order.Count - 1];
            int spanStart = horizontal ? rects[first].Left : rects[first].Top;
            int spanEnd = horizontal ? rects[last].Right : rects[last].Bottom;
            int totalSize = 0;
            for (int i = 0; i < order.Count; i++)
            {
                Rectangle r = rects[order[i]];
                totalSize += horizontal ? r.Width : r.Height;
            }
            float gap = (spanEnd - spanStart - totalSize) / (float)(order.Count - 1);
            float cursor = spanStart;
            for (int i = 0; i < order.Count; i++)
            {
                int index = order[i];
                Rectangle r = rects[index];
                int pos = (int)MathF.Round(cursor);
                result[index] = horizontal
                    ? new Rectangle(pos, r.Y, r.Width, r.Height)
                    : new Rectangle(r.X, pos, r.Width, r.Height);
                cursor += (horizontal ? r.Width : r.Height) + gap;
            }
            return result;
        }

        /// <summary>这组矩形的外接框（空表返回空矩形）。</summary>
        public static Rectangle UnionRect(IReadOnlyList<Rectangle> rects)
        {
            if (rects == null || rects.Count == 0) return Rectangle.Empty;
            int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
            foreach (Rectangle r in rects)
            {
                left = Math.Min(left, r.Left);
                top = Math.Min(top, r.Top);
                right = Math.Max(right, r.Right);
                bottom = Math.Max(bottom, r.Bottom);
            }
            return new Rectangle(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }

        /// <summary>
        /// 缩放吸附：只对齐**正在拖动的那条边**（对边保持不动），未对齐的轴落网格。
        /// <para>与 <see cref="SnapRect"/> 的区别：整体移动是整框对齐，缩放必须固定对边，否则手感“跳”。</para>
        /// </summary>
        public static Rectangle SnapResize(Rectangle proposed, GuiHandleKind kind, IReadOnlyList<Rectangle> targets,
            int gridStep, bool useGrid, int threshold, out List<GuiGuide> guides)
        {
            guides = new List<GuiGuide>();
            threshold = Math.Max(1, threshold);
            bool west = kind is GuiHandleKind.Left or GuiHandleKind.TopLeft or GuiHandleKind.BottomLeft;
            bool east = kind is GuiHandleKind.Right or GuiHandleKind.TopRight or GuiHandleKind.BottomRight;
            bool north = kind is GuiHandleKind.Top or GuiHandleKind.TopLeft or GuiHandleKind.TopRight;
            bool south = kind is GuiHandleKind.Bottom or GuiHandleKind.BottomLeft or GuiHandleKind.BottomRight;

            int left = proposed.Left, top = proposed.Top, right = proposed.Right, bottom = proposed.Bottom;

            if (west || east)
            {
                int moving = west ? left : right;
                int anchored = west ? right : left;
                int snapped = BestEdge(moving, targets, vertical: true, out Rectangle match, threshold);
                bool aligned = snapped != int.MinValue;
                if (!aligned) snapped = useGrid && gridStep > 1 ? SnapToGrid(moving, gridStep) : moving;
                if (west)
                {
                    left = Math.Min(snapped, anchored - MinSize);
                    if (aligned) guides.Add(new GuiGuide(true, left, Math.Min(top, match.Top), Math.Max(bottom, match.Bottom)));
                }
                else
                {
                    right = Math.Max(snapped, anchored + MinSize);
                    if (aligned) guides.Add(new GuiGuide(true, right, Math.Min(top, match.Top), Math.Max(bottom, match.Bottom)));
                }
            }

            if (north || south)
            {
                int moving = north ? top : bottom;
                int anchored = north ? bottom : top;
                int snapped = BestEdge(moving, targets, vertical: false, out Rectangle match, threshold);
                bool aligned = snapped != int.MinValue;
                if (!aligned) snapped = useGrid && gridStep > 1 ? SnapToGrid(moving, gridStep) : moving;
                if (north)
                {
                    top = Math.Min(snapped, anchored - MinSize);
                    if (aligned) guides.Add(new GuiGuide(false, top, Math.Min(left, match.Left), Math.Max(right, match.Right)));
                }
                else
                {
                    bottom = Math.Max(snapped, anchored + MinSize);
                    if (aligned) guides.Add(new GuiGuide(false, bottom, Math.Min(left, match.Left), Math.Max(right, match.Right)));
                }
            }

            return new Rectangle(left, top, Math.Max(MinSize, right - left), Math.Max(MinSize, bottom - top));
        }

        /// <summary>在参考矩形里找与 <paramref name="value"/> 最近的边/中线（阈值内）；没有返回 <see cref="int.MinValue"/>。</summary>
        private static int BestEdge(int value, IReadOnlyList<Rectangle> targets, bool vertical, out Rectangle match, int threshold)
        {
            match = Rectangle.Empty;
            int best = int.MinValue;
            int bestAbs = int.MaxValue;
            if (targets == null) return best;
            foreach (Rectangle target in targets)
            {
                int[] candidates = vertical
                    ? new[] { target.Left, target.Center.X, target.Right }
                    : new[] { target.Top, target.Center.Y, target.Bottom };
                foreach (int candidate in candidates)
                {
                    int abs = Math.Abs(candidate - value);
                    if (abs > threshold || abs >= bestAbs) continue;
                    bestAbs = abs;
                    best = candidate;
                    match = target;
                }
            }
            return best;
        }

        /// <summary>设计框（0,0,DesignWidth,DesignHeight）。</summary>
        public static Rectangle DesignFrame(GuiTreeAsset? asset)
            => asset == null
                ? Rectangle.Empty
                : new Rectangle(0, 0, Math.Max(1, asset.DesignWidth), Math.Max(1, asset.DesignHeight));

        /// <summary>矩形是否完全落在设计框内（用于「根控件铺满设计尺寸」等提示）。</summary>
        public static bool Contains(Rectangle outer, Rectangle inner)
            => outer.Left <= inner.Left && outer.Top <= inner.Top
               && outer.Right >= inner.Right && outer.Bottom >= inner.Bottom;
    }
}
