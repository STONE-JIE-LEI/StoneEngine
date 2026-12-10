using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Canvas;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaRectangleF = StoneEngine.Core.RectangleF;

namespace StoneEngine.Editor.CanvasEdit
{
    /// <summary>
    /// 画布视口叠加层：让 <see cref="CanvasNode"/> 在编辑器里"看得见"。
    /// <para>
    /// 只画装饰（边界框 / 设计尺寸 / 内容轮廓 / 选中图元高亮），<b>不改任何数据</b>，
    /// 也不参与运行时/存档。开关由 <c>UiFlags.ShowCanvasOverlay</c>（默认开）与
    /// <c>UiFlags.ShowCanvasShapeOutlines</c>（默认关，只给选中节点画图元轮廓）控制。
    /// </para>
    /// <para>
    /// 为什么不画每个图元的完整轮廓：长清单会变成"满屏框线压住画面"（GUI 早期版本踩过）。
    /// 默认只画<b>资产边界 + 内容包围盒</b>，细节留给检查器/面板。
    /// </para>
    /// </summary>
    public static class CanvasOverlay
    {
        /// <summary>边界框颜色（与选中框区分：青蓝）。</summary>
        public static readonly XnaColor BoundsColor = new(80, 190, 255, 210);

        /// <summary>内容轮廓颜色（更淡）。</summary>
        public static readonly XnaColor ContentColor = new(80, 190, 255, 120);

        /// <summary>内容网格颜色（最淡：只在内容编辑态出现，不抢图元视觉）。</summary>
        public static readonly XnaColor GridColor = new(120, 200, 255, 46);

        /// <summary>吸附目标锚点颜色（高亮青：拖动时提示"能吸到哪"）。</summary>
        public static readonly XnaColor AnchorColor = new(150, 240, 255, 240);

        /// <summary>旋转环颜色（很淡的橙：提示"可以在这里转"，但不抢图元）。</summary>
        public static readonly XnaColor RingColor = new(255, 140, 70, 90);

        /// <summary>被拖拽图元自身锚点颜色（白：与"目标锚点"的青色明确区分）。</summary>
        public static readonly XnaColor OwnAnchorColor = new(255, 255, 255, 235);

        /// <summary>锚点深色描边（亮背景图元上保证对比度）。</summary>
        public static readonly XnaColor AnchorHaloColor = new(10, 25, 40, 200);

        /// <summary>本帧命中锚点的颜色（橙：与选中/对齐线同色系）。</summary>
        public static readonly XnaColor HitAnchorColor = new(255, 120, 40, 255);

        /// <summary>选中图元高亮颜色（橙，与 Gizmo 一致）。</summary>
        public static readonly XnaColor SelectedColor = new(255, 120, 40, 255);

        /// <summary>
        /// 导出区域框颜色（<b>黄</b>、次要）：只在它与内容框尺寸不同（= 有内边距）时画。
        /// <para>
        /// 主次不能反：早先这条线是亮青实线、内容包围盒反而更淡，用户看到的第一眼就是"节点工作区域
        /// 比内容大一圈"，以为那是节点的实际范围。工作区域 = 内容（青），导出区域只是黄色提示线。
        /// </para>
        /// </summary>
        public static readonly XnaColor BakeAreaColor = new(255, 205, 80, 150);

        /// <summary>内容包围盒颜色（<b>主</b>：节点实际工作区域）。</summary>
        public static readonly XnaColor ContentBoundsColor = new(120, 200, 245, 220);

        /// <summary>屏幕空间工作区参考框颜色（暗黄，与内容框的青色区分）。</summary>
        public static readonly XnaColor WorkspaceColor = new(255, 210, 90, 170);

        /// <summary>绘制叠加层（内部已做开关与类型判断；非画布节点直接返回）。</summary>
        /// <param name="app">编辑器应用（读开关）。</param>
        /// <param name="sb">共享 SpriteBatch（渲染帧内，Rendered 阶段）。</param>
        /// <param name="scene">当前编辑场景（取相机）。</param>
        /// <param name="selected">当前选中节点。</param>
        public static void Draw(EditorApp app, SpriteBatch sb, Scene? scene, Node? selected)
        {
            if (app == null || sb == null || scene == null) return;
            if (!app.Flags.ShowCanvasOverlay) return;

            var camera = (scene as Scenes.EditorScene)?.EditorCamera;
            if (camera == null) return;

            var session = app.ActiveCanvasSession;
            var guides = app.CanvasGuides;

            foreach (var node in Scene.EnumerateAllNodesRecursive(scene))
            {
                if (node is not CanvasNode canvasNode) continue;
                if (!canvasNode.Visible) continue;

                bool isSelected = ReferenceEquals(node, selected);
                bool contentScope = app.Scope.MatchesNode(node.Guid) && app.Scope.IsCanvasContent;
                DrawOne(sb, canvasNode, camera, isSelected, app.Flags.ShowCanvasShapeOutlines, session,
                    contentScope ? app.Flags.CanvasGridStep : 0f);

                // 对齐线只画在"正在编辑的那台画布"上（其它画布的局部坐标没有意义）
                if (guides.Count > 0 && app.Scope.MatchesNode(node.Guid))
                {
                    using var g = DebugDraw.Screen(sb);
                    DrawGuides(g, CanvasViewTransform.For(canvasNode, camera), guides);
                }

                // 吸附锚点可视化：**只在"选中图元 + 正在拖拽"时显示**（用户明确要求的状态门控）。
                // 空闲时满屏十字会被误认为是图元标记，反而干扰观察。
                if (app.Flags.ShowCanvasSnapAnchors && app.Scope.MatchesNode(node.Guid))
                {
                    IReadOnlyList<Vector2> snapTargets = app.CanvasSnapTargets;   // 非拖拽时为空
                    IReadOnlyList<Vector2> dragAnchors = app.CanvasDragAnchors;   // 自身锚点（跟着拖拽走）
                    if (snapTargets.Count > 0 || dragAnchors.Count > 0)
                    {
                        using var g = DebugDraw.Screen(sb);
                        DrawSnapAnchors(g, CanvasViewTransform.For(canvasNode, camera),
                            dragAnchors, snapTargets, app.CanvasHitAnchor);
                    }
                }

                // Screen 模式：在视口 (0,0)-(虚拟分辨率) 处画"屏幕空间工作区"，
                // 让用户看到"画布内容在屏幕空间里的位置"。缺了它，相机一动内容看似在飘。
                if (isSelected && canvasNode.Mode == CanvasSpaceMode.Screen)
                {
                    var vr = app.VirtualResolution;
                    if (vr.Width > 0 && vr.Height > 0)
                    {
                        using var g = DebugDraw.Screen(sb);
                        var workspace = ToViewRect(new XnaRectangleF(0f, 0f, vr.Width, vr.Height),
                            CanvasViewTransform.Identity);
                        g.DrawRectangle(workspace, WorkspaceColor, 1.5f);
                    }
                }
            }
        }

        private static void DrawOne(SpriteBatch sb, CanvasNode node, ICamera2D camera,
            bool selected, bool showShapeOutlines, CanvasEditSession? session, float gridStep)
        {
            var view = CanvasViewTransform.For(node, camera);
            var asset = node.ShapeAsset;
            var bounds = asset?.GetLocalBounds() ?? XnaRectangleF.Empty;

            // 没有资产时也画一个"占位标记"（原点十字），否则新加的节点在视口里完全无反应
            using var g = DebugDraw.Screen(sb);
            Vector2 origin = view.LocalToView(Vector2.Zero);

            if (bounds.IsEmpty)
            {
                DrawOriginCross(g, origin, selected ? SelectedColor : ContentColor);
                return;
            }

            // ★ 非选中画布只画一个原点标记，不画整个内容框：
            //   多画布场景下"每个画布都有一个大蓝框"会让人误以为那是当前选中对象的范围
            //   （实测反馈：选中 A 却看到一个与内容位置不符的蓝框，实际是 B 的框）。
            if (!selected)
            {
                DrawOriginCross(g, origin, BoundsColor);
                return;
            }

            // ★ 主次：内容包围盒 = 节点工作区域（青色亮线 + 角标）；导出区域只是**黄色**提示线，
            //   而且只在"确实设了内边距"时才画 —— 没有内边距时两者逐像素重合，
            //   画了只是一条重叠线（看起来像没对齐/双线）。
            var rect = ToViewRect(bounds, view);
            Microsoft.Xna.Framework.Point bakeSize = node.ActualBakeSize;
            if (node.Canvas.BakePadding > 0 && bakeSize.X > 0 && bakeSize.Y > 0)
            {
                Microsoft.Xna.Framework.Point bakeOrigin = node.BakeOrigin;
                var bakeRect = ToViewRect(new XnaRectangleF(
                    bakeOrigin.X, bakeOrigin.Y, bakeSize.X, bakeSize.Y), view);
                bool biggerThanContent =
                    bakeRect.Width - rect.Width > 0.5f || bakeRect.Height - rect.Height > 0.5f;
                if (biggerThanContent) g.DrawRectangle(bakeRect, BakeAreaColor, 1.2f);
            }

            g.DrawRectangle(rect, ContentBoundsColor, 1.4f);

            // 设计尺寸参考框（资产显式声明时才有意义）
            if (asset?.DesignSize is { } design && design.X > 0f && design.Y > 0f)
            {
                // 设计尺寸框以"中心基准"绘制（v3 起局部原点 = 画布中心，见 .cvsh 迁移说明）
                var designRect = ToViewRect(
                    new XnaRectangleF(-design.X * 0.5f, -design.Y * 0.5f, design.X, design.Y), view);
                g.DrawRectangle(designRect, ContentColor, 1f);
            }

            // 内容包围盒（与拾取范围区分：描边带轻微内缩的虚线感 —— 用两段短线示意）
            if (asset != null)
            {
                DrawCorners(g, rect, SelectedColor);
                if (showShapeOutlines) DrawShapeOutlines(g, asset, view);

                // 内容网格（只在内容编辑态 + 步长 > 0）：屏幕间距 < 4px 自动按 2 的幂抽稀，
                // 线数超 2000 再抽一档 —— 高缩放/小步长时不会把叠加层画成实心。
                if (gridStep > 0f) DrawGrid(g, asset.GetLocalBounds(), view, gridStep);

                // 多选：非主选的成员只画细框（手柄仍只在主选上，避免"拖哪个"歧义）
                if (session != null && session.SelectedCount > 1)
                {
                    foreach (string id in session.SelectedShapeIds)
                    {
                        if (string.Equals(id, session.SelectedShapeId, StringComparison.Ordinal)) continue;
                        CanvasShape? other = asset.FindShape(id);
                        if (other == null) continue;
                        XnaRectangleF ob = other.GetLocalBounds();
                        if (ob.IsEmpty) continue;
                        g.DrawRectangle(ToViewRect(ob, view), SelectedColor, 1.2f);
                    }
                }

                // 旋转环 + 旋转手柄（画在所有手柄之后，视觉上"最外层"）
                if (session?.SelectedShape is { } rotShape)
                    DrawRotationRing(g, rotShape, view);

                // 选中图元的可拖拽手柄（屏幕恒定 3.5px 半边长）
                if (session?.SelectedShape is { } selectedShape && CanvasHandleProvider.Supports(selectedShape))
                    DrawHandles(g, selectedShape, view);
            }
        }

        /// <summary>
        /// 内容网格：局部等距线，**按屏幕间距抽稀**。
        /// <para>
        /// 抽稀规则（顺序执行）：屏幕间距 &lt; 4px ⇒ 步长 ×2 直到 ≥ 4px；线数 &gt; 2000 ⇒ 再 ×2。
        /// 这样"缩小到很远"或"步长设成 0.1"都不会把叠加层画成一片实心（性能与可读性双保）。
        /// </para>
        /// </summary>
        /// <param name="g">调试绘制器（视口像素空间）。</param>
        /// <param name="area">内容包围盒（局部坐标；网格只画在内容范围内）。</param>
        /// <param name="view">画布 → 视口变换。</param>
        /// <param name="step">网格步长（局部单位）。</param>
        /// <summary>网格线数的硬上限（超过就继续抽稀）。</summary>
        public const int MaxGridLines = 2000;

        /// <summary>网格线的最小屏幕间距（像素；低于它就按 2 的幂放大步长）。</summary>
        public const float MinGridSpacingPx = 4f;

        /// <summary>
        /// 计算实际使用的网格步长（纯函数，可断言）：先按屏幕间距抽稀，再按线数上限抽稀。
        /// </summary>
        /// <param name="area">内容包围盒（局部）。</param>
        /// <param name="step">请求步长（局部）。</param>
        /// <param name="spacingPerStep">当前缩放下"一个步长"等于多少屏幕像素。</param>
        public static float ThinGridStep(XnaRectangleF area, float step, float spacingPerStep)
        {
            if (step <= 0f || !float.IsFinite(step)) return 0f;
            if (!float.IsFinite(spacingPerStep) || spacingPerStep <= 0f) return step;

            float spacing = spacingPerStep;
            while (spacing < MinGridSpacingPx && step * 2f > step)
            {
                step *= 2f;
                spacing *= 2f;
            }

            int columns = (int)MathF.Ceiling(area.Width / step);
            int rows = (int)MathF.Ceiling(area.Height / step);
            while ((long)(columns + 1) * (rows + 1) > MaxGridLines && step * 2f > step)
            {
                step *= 2f;
                columns = (int)MathF.Ceiling(area.Width / step);
                rows = (int)MathF.Ceiling(area.Height / step);
            }
            return step;
        }

        public static void DrawGrid(DebugDraw g, XnaRectangleF area, CanvasViewTransform view, float step)
        {
            if (step <= 0f || area.Width <= 0f || area.Height <= 0f) return;
            if (!float.IsFinite(step)) return;

            // 屏幕间距 = 一个步长在视口里有多长（含相机缩放）
            Vector2 origin = view.LocalToView(new Vector2(area.X, area.Y));
            Vector2 stepVec = view.LocalToView(new Vector2(area.X + step, area.Y));
            float spacing = Vector2.Distance(origin, stepVec);
            if (!float.IsFinite(spacing) || spacing <= 0f) return;

            step = ThinGridStep(area, step, spacing);
            if (step <= 0f) return;
            int columns = (int)MathF.Ceiling(area.Width / step);
            int rows = (int)MathF.Ceiling(area.Height / step);

            for (int i = 0; i <= columns; i++)
            {
                float x = area.X + i * step;
                Vector2 a = view.LocalToView(new Vector2(x, area.Top));
                Vector2 b = view.LocalToView(new Vector2(x, area.Bottom));
                g.DrawLine(a.X, a.Y, b.X, b.Y, GridColor, 1f);
            }
            for (int j = 0; j <= rows; j++)
            {
                float y = area.Y + j * step;
                Vector2 a = view.LocalToView(new Vector2(area.Left, y));
                Vector2 b = view.LocalToView(new Vector2(area.Right, y));
                g.DrawLine(a.X, a.Y, b.X, b.Y, GridColor, 1f);
            }
        }

        /// <summary>锚点菱形半径（屏幕像素；含深色描边时整体约 7px）。</summary>
        public const float AnchorDiamondRadius = 5f;

        /// <summary>
        /// 画锚点：**菱形**（深色描边 + 亮色填充）。
        /// <para>
        /// 三种角色：<paramref name="ownAnchors"/> = 被拖拽图元自己的锚点（白，随拖拽移动）；
        /// <paramref name="targetAnchors"/> = 邻近图元的锚点（青，可吸附目标）；
        /// <paramref name="hitAnchor"/> = 本帧命中的那个（橙 + 白心）。
        /// </para>
        /// </summary>
        private static void DrawSnapAnchors(DebugDraw g, CanvasViewTransform view,
            IReadOnlyList<Vector2> ownAnchors, IReadOnlyList<Vector2> targetAnchors, Vector2? hitAnchor)
        {
            var pts = new Vector2[4];

            void Diamond(Vector2 p, float r, XnaColor color)
            {
                pts[0] = new Vector2(p.X, p.Y - r);
                pts[1] = new Vector2(p.X + r, p.Y);
                pts[2] = new Vector2(p.X, p.Y + r);
                pts[3] = new Vector2(p.X - r, p.Y);
                g.FillPolygon(pts, color);
            }

            void DrawOne(Vector2 local, XnaColor fill)
            {
                Vector2 p = view.LocalToView(local);
                // 先画大一圈的深色底：亮背景上也有边界
                Diamond(p, AnchorDiamondRadius + 1.6f, AnchorHaloColor);
                Diamond(p, AnchorDiamondRadius, fill);
            }

            // 先画目标（青），再画自身（白 + 青边）：自身锚点永远在最上层，不会被目标盖住
            foreach (Vector2 local in targetAnchors) DrawOne(local, AnchorColor);

            foreach (Vector2 local in ownAnchors)
            {
                Vector2 p = view.LocalToView(local);
                Diamond(p, AnchorDiamondRadius + 2.4f, AnchorHaloColor);
                Diamond(p, AnchorDiamondRadius + 0.8f, AnchorColor);      // 青色描边
                Diamond(p, AnchorDiamondRadius - 1.6f, OwnAnchorColor);   // 白色实心
            }

            if (hitAnchor is { } hit)
            {
                Vector2 p = view.LocalToView(hit);
                Diamond(p, AnchorDiamondRadius + 4f, AnchorHaloColor);
                Diamond(p, AnchorDiamondRadius + 2.4f, HitAnchorColor);
                g.FillRectangle(p - new Vector2(1.6f, 1.6f), new Vector2(3.2f, 3.2f), XnaColor.White);
            }
        }

        private static void DrawShapeOutlines(DebugDraw g, CanvasShapeAsset asset, CanvasViewTransform view)
        {
            foreach (var shape in asset.EnumerateDrawable())
            {
                var b = shape.GetBounds();
                if (b.IsEmpty) continue;
                g.DrawRectangle(ToViewRect(b, view), ContentColor, 1f);
            }
        }

        private static void DrawOriginCross(DebugDraw g, Vector2 origin, XnaColor color)
        {
            const float len = 8f;
            g.DrawLine(origin.X - len, origin.Y, origin.X + len, origin.Y, color, 1.5f);
            g.DrawLine(origin.X, origin.Y - len, origin.X, origin.Y + len, color, 1.5f);
        }

        /// <summary>选中态的四个角标（让"选中"与"未选中"一眼可分，且不糊住内容）。</summary>
        private static void DrawCorners(DebugDraw g, XnaRectangleF rect, XnaColor color)
        {
            float len = System.Math.Min(12f, System.Math.Min(rect.Width, rect.Height) * 0.25f);
            if (len <= 1f) return;

            g.DrawLine(rect.Left, rect.Top, rect.Left + len, rect.Top, color, 2f);
            g.DrawLine(rect.Left, rect.Top, rect.Left, rect.Top + len, color, 2f);

            g.DrawLine(rect.Right, rect.Top, rect.Right - len, rect.Top, color, 2f);
            g.DrawLine(rect.Right, rect.Top, rect.Right, rect.Top + len, color, 2f);

            g.DrawLine(rect.Left, rect.Bottom, rect.Left + len, rect.Bottom, color, 2f);
            g.DrawLine(rect.Left, rect.Bottom, rect.Left, rect.Bottom - len, color, 2f);

            g.DrawLine(rect.Right, rect.Bottom, rect.Right - len, rect.Bottom, color, 2f);
            g.DrawLine(rect.Right, rect.Bottom, rect.Right, rect.Bottom - len, color, 2f);
        }

        /// <summary>画选中图元的可拖拽手柄（小方块；屏幕尺寸恒定，不随相机缩放变大）。</summary>
        /// <summary>
        /// 旋转外接圆环 + 旋转手柄（橙色实心点）。
        /// 环半径 = 包围盒外接圆半对角线 + 26px（屏幕恒定距离），手柄位于形状自身"上方向"射线与环的交点。
        /// </summary>
        private static void DrawRotationRing(DebugDraw g, CanvasShape shape, CanvasViewTransform view)
        {
            StoneEngine.Core.RectangleF b = shape.GetLocalBounds();
            if (b.Width <= 0f || b.Height <= 0f) return;

            float halfDiag = 0.5f * MathF.Sqrt(b.Width * b.Width + b.Height * b.Height);
            float pad = view.ViewToLocalLength(CanvasEditController.RotateHandlePaddingPx);
            float radius = halfDiag + pad;
            Vector2 c = shape.RotationCenter;

            // 环：48 段折线（每段单独画，不依赖闭包接口）
            const int segments = 48;
            Vector2 prev = view.LocalToView(new Vector2(c.X + radius, c.Y));
            for (int i = 1; i <= segments; i++)
            {
                float a = i * MathF.PI * 2f / segments;
                Vector2 p = view.LocalToView(new Vector2(c.X + MathF.Cos(a) * radius, c.Y + MathF.Sin(a) * radius));
                g.DrawLine(prev, p, RingColor, 1f);
                prev = p;
            }

            // 手柄：深色底 + 橙色实心圆点（比普通手柄大一圈，可点区域也更大）
            Vector2 h = view.LocalToView(CanvasEditController.RotateHandleLocal(shape, view));
            g.FillCircle(h, 6f, AnchorHaloColor);
            g.FillCircle(h, 4f, SelectedColor);
            g.FillCircle(h, 1.6f, XnaColor.White);
        }

        private static void DrawHandles(DebugDraw g, CanvasShape shape, CanvasViewTransform view)
        {
            const float half = 3.5f;
            int count = CanvasHandleProvider.GetCount(shape);
            Vector2 center = shape.RotationCenter;
            for (int i = 0; i < count; i++)
            {
                if (!CanvasHandleProvider.TryGet(shape, i, out var handle)) continue;
                // 旋转图元：手柄本身定义在未旋转空间里，画的时候要跟着转过去
                Vector2 local = shape.HasRotation
                    ? CanvasShapeGeometry.RotatePoint(handle.Local, center, shape.Rotation)
                    : handle.Local;
                var p = view.LocalToView(local);
                g.DrawRectangle(new XnaRectangleF(p.X - half, p.Y - half, half * 2f, half * 2f), SelectedColor, 1.2f);
            }
        }

        /// <summary>画对齐参考线（橙色，略向外延伸）。</summary>
        private static void DrawGuides(DebugDraw g, CanvasViewTransform view, IReadOnlyList<CanvasSnapGuide> guides)
        {
            var color = new XnaColor(255, 170, 60, 220);
            foreach (var guide in guides)
            {
                Vector2 a, b;
                if (guide.Vertical)
                {
                    a = view.LocalToView(new Vector2(guide.Position, guide.From));
                    b = view.LocalToView(new Vector2(guide.Position, guide.To));
                }
                else
                {
                    a = view.LocalToView(new Vector2(guide.From, guide.Position));
                    b = view.LocalToView(new Vector2(guide.To, guide.Position));
                }
                g.DrawLine(a, b, color, 1f);
            }
        }

        /// <summary>把局部矩形按变换映射到视口矩形（旋转时取四角包围盒，叠加层只求"看得出范围"）。</summary>
        private static XnaRectangleF ToViewRect(XnaRectangleF local, CanvasViewTransform view)
        {
            Vector2 p0 = view.LocalToView(new Vector2(local.Left, local.Top));
            Vector2 p1 = view.LocalToView(new Vector2(local.Right, local.Top));
            Vector2 p2 = view.LocalToView(new Vector2(local.Right, local.Bottom));
            Vector2 p3 = view.LocalToView(new Vector2(local.Left, local.Bottom));

            float minX = System.Math.Min(System.Math.Min(p0.X, p1.X), System.Math.Min(p2.X, p3.X));
            float minY = System.Math.Min(System.Math.Min(p0.Y, p1.Y), System.Math.Min(p2.Y, p3.Y));
            float maxX = System.Math.Max(System.Math.Max(p0.X, p1.X), System.Math.Max(p2.X, p3.X));
            float maxY = System.Math.Max(System.Math.Max(p0.Y, p1.Y), System.Math.Max(p2.Y, p3.Y));
            return new XnaRectangleF(minX, minY, maxX - minX, maxY - minY);
        }
    }
}
