using Microsoft.Xna.Framework;
using XnaRectangleF = StoneEngine.Core.RectangleF;
using System;
using System.Collections.Generic;

namespace StoneEngine.Editor.CanvasEdit
{
    /// <summary>一条对齐参考线（用于叠加层高亮）。</summary>
    public readonly struct CanvasSnapGuide
    {
        /// <summary>构造对齐线。</summary>
        public CanvasSnapGuide(bool vertical, float position, float from, float to)
        {
            Vertical = vertical;
            Position = position;
            From = from;
            To = to;
        }

        /// <summary>true = 竖线（X 对齐）；false = 横线（Y 对齐）。</summary>
        public bool Vertical { get; }

        /// <summary>线所在的局部坐标（竖线为 x，横线为 y）。</summary>
        public float Position { get; }

        /// <summary>线起点（另一轴）。</summary>
        public float From { get; }

        /// <summary>线终点（另一轴）。</summary>
        public float To { get; }
    }

    /// <summary>
    /// 画布吸附引擎：纯函数、画布局部坐标、可无人值守断言。
    /// <para>
    /// 算法结构对照 <c>GuiTreeLayout.SnapRect</c>（GUI 拖动已在用）：自身 左/中/右 × 目标 左/中/右 取最小绝对差，
    /// 超过阈值不吸附；对象吸附未命中时再用网格兜底。
    /// </para>
    /// <para>
    /// 与 GUI 版的差异：这里是 <see cref="float"/> 精度 + 画布局部坐标（GUI 版是 int 像素 + 屏幕坐标），
    /// 因此不能直接复用 —— 缩放后 int 取整会累积误差。
    /// </para>
    /// </summary>
    public static class CanvasSnapEngine
    {
        /// <summary>包围盒是否所有分量都有限（NaN/∞ 一律视为脏数据）。</summary>
        private static bool IsFiniteRect(XnaRectangleF rect)
            => float.IsFinite(rect.X) && float.IsFinite(rect.Y)
               && float.IsFinite(rect.Width) && float.IsFinite(rect.Height);

        /// <summary>把单个值吸附到网格（超过阈值保持原值）。</summary>
        /// <param name="value">待吸附值。</param>
        /// <param name="gridStep">网格步长（&lt;=0 表示不启用）。</param>
        /// <param name="threshold">吸附阈值（局部单位）。</param>
        public static float SnapValueToGrid(float value, float gridStep, float threshold)
        {
            if (gridStep <= 0f) return value;
            float snapped = MathF.Round(value / gridStep) * gridStep;
            return MathF.Abs(snapped - value) <= threshold ? snapped : value;
        }

        /// <summary>
        /// 整体平移吸附：返回修正后的位移（含对象对齐或网格对齐）。
        /// </summary>
        /// <param name="moving">被拖动图元的原始包围盒（吸附前）。</param>
        /// <param name="proposedDelta">鼠标给出的原始位移。</param>
        /// <param name="targets">其他图元的包围盒（对齐目标）。</param>
        /// <param name="canvasArea">画布区域（画布局部；可空）。</param>
        /// <param name="gridStep">网格步长（0 = 不用网格）。</param>
        /// <param name="threshold">吸附阈值（局部单位；0 = 关闭吸附）。</param>
        /// <param name="guides">命中的对齐线（追加写入；可空）。</param>
        public static Vector2 SnapMove(XnaRectangleF moving, Vector2 proposedDelta,
            IReadOnlyList<XnaRectangleF>? targets, XnaRectangleF? canvasArea,
            float gridStep, float threshold, List<CanvasSnapGuide>? guides = null)
        {
            if (threshold <= 0f) return proposedDelta;

            var rects = new List<XnaRectangleF>();
            if (targets != null)
            {
                foreach (var t in targets)
                {
                    if (IsFiniteRect(t)) rects.Add(t);   // 脏包围盒（NaN/∞）直接跳过
                }
            }
            if (canvasArea is { Width: > 0f, Height: > 0f } area && IsFiniteRect(area)) rects.Add(area);

            float left = moving.Left + proposedDelta.X;
            float centerX = left + moving.Width * 0.5f;
            float right = left + moving.Width;
            float top = moving.Top + proposedDelta.Y;
            float centerY = top + moving.Height * 0.5f;
            float bottom = top + moving.Height;

            float bestDx = 0f, bestDxAbs = float.MaxValue;
            float lineX = 0f;
            XnaRectangleF rectX = default;
            bool hitX = false;

            float bestDy = 0f, bestDyAbs = float.MaxValue;
            float lineY = 0f;
            XnaRectangleF rectY = default;
            bool hitY = false;

            void ConsiderX(float own, float pos, XnaRectangleF rect)
            {
                float diff = pos - own;
                float abs = MathF.Abs(diff);
                // ★ 跳过非有限值：NaN 参与比较会让 `abs > threshold` 与 `abs >= best` 双双为 false，
                //   于是 NaN 被"采纳"为最优吸附量 ⇒ 位移变 NaN ⇒ 写进 Transform 后矩阵退化，
                //   图元看起来"锁死在原点"（实测故障）。脏包围盒必须在这里被挡掉。
                if (!float.IsFinite(abs) || abs > threshold || abs >= bestDxAbs) return;
                bestDxAbs = abs; bestDx = diff; lineX = pos; rectX = rect; hitX = true;
            }

            void ConsiderY(float own, float pos, XnaRectangleF rect)
            {
                float diff = pos - own;
                float abs = MathF.Abs(diff);
                if (!float.IsFinite(abs) || abs > threshold || abs >= bestDyAbs) return;   // 同上：防 NaN
                bestDyAbs = abs; bestDy = diff; lineY = pos; rectY = rect; hitY = true;
            }

            foreach (var rect in rects)
            {
                float tcx = rect.X + rect.Width * 0.5f;
                float tcy = rect.Y + rect.Height * 0.5f;

                ConsiderX(left, rect.Left, rect); ConsiderX(left, tcx, rect); ConsiderX(left, rect.Right, rect);
                ConsiderX(centerX, rect.Left, rect); ConsiderX(centerX, tcx, rect); ConsiderX(centerX, rect.Right, rect);
                ConsiderX(right, rect.Left, rect); ConsiderX(right, tcx, rect); ConsiderX(right, rect.Right, rect);

                ConsiderY(top, rect.Top, rect); ConsiderY(top, tcy, rect); ConsiderY(top, rect.Bottom, rect);
                ConsiderY(centerY, rect.Top, rect); ConsiderY(centerY, tcy, rect); ConsiderY(centerY, rect.Bottom, rect);
                ConsiderY(bottom, rect.Top, rect); ConsiderY(bottom, tcy, rect); ConsiderY(bottom, rect.Bottom, rect);
            }

            // 网格兜底（仅在对象吸附未命中时，避免两套吸附互相拉扯）
            if (!hitX && gridStep > 0f)
            {
                float snapped = SnapValueToGrid(left, gridStep, threshold);
                if (snapped != left) bestDx = snapped - left;
                else
                {
                    snapped = SnapValueToGrid(centerX, gridStep, threshold);
                    if (snapped != centerX) bestDx = snapped - centerX;
                }
            }
            if (!hitY && gridStep > 0f)
            {
                float snapped = SnapValueToGrid(top, gridStep, threshold);
                if (snapped != top) bestDy = snapped - top;
                else
                {
                    snapped = SnapValueToGrid(centerY, gridStep, threshold);
                    if (snapped != centerY) bestDy = snapped - centerY;
                }
            }

            if (guides != null)
            {
                if (hitX)
                    guides.Add(new CanvasSnapGuide(true, lineX,
                        MathF.Min(top, rectX.Top) - 8f, MathF.Max(bottom, rectX.Bottom) + 8f));
                if (hitY)
                    guides.Add(new CanvasSnapGuide(false, lineY,
                        MathF.Min(left, rectY.Left) - 8f, MathF.Max(right, rectY.Right) + 8f));
            }

            return new Vector2(proposedDelta.X + bestDx, proposedDelta.Y + bestDy);
        }

        /// <summary>
        /// 单点吸附（手柄拖拽用）：点分别对 X/Y 找最近的目标线；对象未命中时网格兜底。
        /// </summary>
        /// <param name="point">提议的局部坐标。</param>
        /// <param name="targets">对齐目标包围盒。</param>
        /// <param name="canvasArea">画布区域（可空）。</param>
        /// <param name="gridStep">网格步长（0 = 不用）。</param>
        /// <param name="threshold">吸附阈值（0 = 关闭）。</param>
        /// <param name="guides">命中的对齐线（追加写入；可空）。</param>
        public static Vector2 SnapPoint(Vector2 point,
            IReadOnlyList<XnaRectangleF>? targets, XnaRectangleF? canvasArea,
            float gridStep, float threshold, List<CanvasSnapGuide>? guides = null)
        {
            if (threshold <= 0f) return point;

            var rects = new List<XnaRectangleF>();
            if (targets != null)
            {
                foreach (var t in targets)
                {
                    if (IsFiniteRect(t)) rects.Add(t);   // 脏包围盒（NaN/∞）直接跳过
                }
            }
            if (canvasArea is { Width: > 0f, Height: > 0f } area && IsFiniteRect(area)) rects.Add(area);

            float bestX = point.X, bestXAbs = float.MaxValue;
            float lineX = 0f;
            XnaRectangleF rectX = default;
            bool hitX = false;

            float bestY = point.Y, bestYAbs = float.MaxValue;
            float lineY = 0f;
            XnaRectangleF rectY = default;
            bool hitY = false;

            foreach (var rect in rects)
            {
                float tcx = rect.X + rect.Width * 0.5f;
                float tcy = rect.Y + rect.Height * 0.5f;

                foreach (float pos in new[] { rect.Left, tcx, rect.Right })
                {
                    float abs = MathF.Abs(pos - point.X);
                    if (!float.IsFinite(abs) || abs > threshold || abs >= bestXAbs) continue;
                    bestXAbs = abs; bestX = pos; lineX = pos; rectX = rect; hitX = true;
                }
                foreach (float pos in new[] { rect.Top, tcy, rect.Bottom })
                {
                    float abs = MathF.Abs(pos - point.Y);
                    if (!float.IsFinite(abs) || abs > threshold || abs >= bestYAbs) continue;
                    bestYAbs = abs; bestY = pos; lineY = pos; rectY = rect; hitY = true;
                }
            }

            if (!hitX) bestX = SnapValueToGrid(point.X, gridStep, threshold);
            if (!hitY) bestY = SnapValueToGrid(point.Y, gridStep, threshold);

            if (guides != null)
            {
                if (hitX) guides.Add(new CanvasSnapGuide(true, lineX, rectX.Top - 8f, rectX.Bottom + 8f));
                if (hitY) guides.Add(new CanvasSnapGuide(false, lineY, rectY.Left - 8f, rectY.Right + 8f));
            }

            return new Vector2(bestX, bestY);
        }

        // ==================== 锚点吸附（P3：矩形中心 / 圆心 / 端点 / 中点 / 顶点） ====================

        /// <summary>
        /// 吸附锚点类型。**按图元类型裁剪**（矩形不吐圆心、线不吐四角），避免目标点集爆炸。
        /// </summary>
        [Flags]
        public enum SnapAnchor
        {
            /// <summary>不产生锚点。</summary>
            None = 0,
            /// <summary>包围盒 4 角。</summary>
            Corners = 1,
            /// <summary>包围盒 4 边中点。</summary>
            EdgeMidpoints = 2,
            /// <summary>包围盒中心（圆 / 椭圆 / 扇形的圆心与它重合）。</summary>
            Center = 4,
            /// <summary>开放路径端点（线 / 折线 / 曲线）。</summary>
            Endpoints = 8,
            /// <summary>折线 / 多边形顶点。</summary>
            Vertices = 16,
            /// <summary>线段中点。</summary>
            SegmentMidpoints = 32,
            /// <summary>包围盒全套（角 + 边中点 + 中心）。</summary>
            Bounds = Corners | EdgeMidpoints | Center,
        }

        /// <summary>
        /// 角度吸附（旋转用）：把当前角度吸到"中心 → 某个目标锚点"的方向上。
        /// <para>
        /// 只比较<b>方向</b>、不比较距离 —— 语义是"把这个图元转到正对某个锚点的方向"，
        /// 与手柄半径无关（否则远图元永远吸不到）。容差用角度（度）。
        /// </para>
        /// </summary>
        public static bool TrySnapAngle(Vector2 center, float angleDeg, IReadOnlyList<Vector2>? targets,
            float toleranceDeg, out float snappedDeg, out Vector2 snappedTarget)
        {
            snappedDeg = angleDeg;
            snappedTarget = default;
            if (targets == null || targets.Count == 0 || toleranceDeg <= 0f) return false;

            float bestDiff = float.MaxValue;
            bool hit = false;
            foreach (Vector2 t in targets)
            {
                float dx = t.X - center.X;
                float dy = t.Y - center.Y;
                if (!float.IsFinite(dx) || !float.IsFinite(dy)) continue;
                if (dx * dx + dy * dy <= 1e-4f) continue;   // 与中心重合的锚点没有方向

                float targetDeg = MathF.Atan2(dy, dx) * 180f / MathF.PI;
                float diff = NormalizeAngleDifference(targetDeg - angleDeg);
                float abs = MathF.Abs(diff);
                if (!float.IsFinite(abs) || abs > toleranceDeg || abs >= bestDiff) continue;
                bestDiff = abs;
                snappedDeg = targetDeg;
                snappedTarget = t;
                hit = true;
            }
            return hit;
        }

        /// <summary>角度差归一化到 (-180,180]。</summary>
        public static float NormalizeAngleDifference(float degrees)
        {
            if (!float.IsFinite(degrees)) return 0f;
            float d = degrees % 360f;
            if (d > 180f) d -= 360f;
            if (d <= -180f) d += 360f;
            return d;
        }


        /// <summary>
        /// 两个包围盒是否相交（<paramref name="margin"/> &gt; 0 时把 <paramref name="b"/> 外扩，
        /// 用于"靠近就参与吸附 / 显示锚点"）。非有限值一律判为不相交（NaN 不传染）。
        /// </summary>
        public static bool RectIntersects(XnaRectangleF a, XnaRectangleF b, float margin = 0f)
        {
            if (!IsFiniteRect(a) || !IsFiniteRect(b)) return false;
            if (margin < 0f) margin = 0f;
            return a.Left <= b.Right + margin && a.Right >= b.Left - margin
                && a.Top <= b.Bottom + margin && a.Bottom >= b.Top - margin;
        }

        /// <summary>单个图元最多收集的锚点数（防御：极端路径不把目标集撑爆）。</summary>
        public const int MaxAnchorsPerShape = 48;

        /// <summary>诊断：最近一次锚点吸附的"测试次数"（自身锚点 × 目标点 × 2 轴），供性能断言。</summary>
        public static int LastAnchorTests { get; private set; }

        /// <summary>
        /// 收集整份资产的吸附目标点集（其它图元锚点 + 画布区域锚点），**排除指定图元**。
        /// <para>
        /// 这是<b>唯一</b>的目标集构建实现：控制器在拖拽开始时调一次并缓存，自检/压测直接调它 ——
        /// 两条路径共用同一段代码，避免"编辑器里和断言里算的不是一回事"。
        /// </para>
        /// </summary>
        /// <param name="asset">资产。</param>
        /// <param name="exclude">要排除的图元 Id（通常是整个选中集）。</param>
        /// <param name="output">输出列表（会先 Clear）。</param>
        /// <param name="canvasArea">画布区域（可空；提供时会补 9 个区域锚点）。</param>
        /// <returns>收集到的目标点数量。</returns>
        public static int CollectTargets(StoneEngine.Rendering.Canvas.CanvasShapeAsset? asset,
            IReadOnlyCollection<string>? exclude, List<Vector2> output, XnaRectangleF? canvasArea = null,
            XnaRectangleF? nearArea = null, float nearMargin = 0f)
        {
            if (output == null) return 0;
            output.Clear();
            if (asset == null) return 0;

            var buffer = new Vector2[MaxAnchorsPerShape];
            foreach (StoneEngine.Rendering.Canvas.CanvasShapeLayer layer in asset.Layers)
            {
                if (!layer.Visible) continue;   // 隐藏图层不参与吸附（看不见的东西不该吸）
                foreach (StoneEngine.Rendering.Canvas.CanvasShape shape in layer.Shapes)
                {
                    if (exclude != null && exclude.Contains(shape.Id)) continue;
                    if (!shape.Visible) continue;
                    // 靠近才参与：只收"与拖拽包围盒（外扩 nearMargin）相交"的图元
                    if (nearArea is { } near && !RectIntersects(shape.GetLocalBounds(), near, nearMargin)) continue;
                    int count = CollectAnchors(shape, buffer);
                    for (int i = 0; i < count; i++) output.Add(buffer[i]);
                }
            }

            if (canvasArea is { Width: > 0f, Height: > 0f } r && IsFiniteRect(r))
            {
                float cx = r.X + r.Width * 0.5f;
                float cy = r.Y + r.Height * 0.5f;
                output.Add(new Vector2(r.Left, r.Top));
                output.Add(new Vector2(r.Right, r.Top));
                output.Add(new Vector2(r.Left, r.Bottom));
                output.Add(new Vector2(r.Right, r.Bottom));
                output.Add(new Vector2(cx, r.Top));
                output.Add(new Vector2(cx, r.Bottom));
                output.Add(new Vector2(r.Left, cy));
                output.Add(new Vector2(r.Right, cy));
                output.Add(new Vector2(cx, cy));
            }

            return output.Count;
        }

        /// <summary>
        /// 全局启用的锚点种类（检查器「吸附」区可勾选；默认全开）。
        /// <para>先按图元类型裁剪（<see cref="AnchorsFor"/>），再与本掩码求交 —— 两道过滤互不替代。</para>
        /// </summary>
        public static SnapAnchor ActiveAnchors =
            SnapAnchor.Corners | SnapAnchor.EdgeMidpoints | SnapAnchor.Center
            | SnapAnchor.Endpoints | SnapAnchor.Vertices | SnapAnchor.SegmentMidpoints;

        /// <summary>该图元默认启用哪些锚点（按类型裁剪）。</summary>
        public static SnapAnchor AnchorsFor(StoneEngine.Rendering.Canvas.CanvasShape? shape)
        {
            return shape switch
            {
                StoneEngine.Rendering.Canvas.CanvasLineCommand => SnapAnchor.Endpoints | SnapAnchor.SegmentMidpoints,
                StoneEngine.Rendering.Canvas.CanvasPolylineCommand => SnapAnchor.Vertices | SnapAnchor.Endpoints | SnapAnchor.SegmentMidpoints,
                StoneEngine.Rendering.Canvas.CanvasPolygonCommand => SnapAnchor.Vertices | SnapAnchor.SegmentMidpoints | SnapAnchor.Center,
                StoneEngine.Rendering.Canvas.CanvasCurveCommand => SnapAnchor.Vertices | SnapAnchor.Endpoints,
                StoneEngine.Rendering.Canvas.CanvasBezierCommand => SnapAnchor.Vertices | SnapAnchor.Endpoints,
                StoneEngine.Rendering.Canvas.CanvasCircleCommand => SnapAnchor.Center | SnapAnchor.EdgeMidpoints,
                StoneEngine.Rendering.Canvas.CanvasEllipseCommand => SnapAnchor.Center | SnapAnchor.EdgeMidpoints,
                StoneEngine.Rendering.Canvas.CanvasSectorCommand => SnapAnchor.Center,
                null => SnapAnchor.None,
                _ => SnapAnchor.Bounds,
            };
        }

        /// <summary>
        /// 收集一个图元的吸附锚点（画布局部坐标，已去重）。
        /// </summary>
        /// <param name="shape">图元。</param>
        /// <param name="buffer">输出缓冲（建议长度 ≥ 8）。</param>
        /// <returns>写入的锚点数（不超过缓冲长度与 <see cref="MaxAnchorsPerShape"/>）。</returns>
        public static int CollectAnchors(StoneEngine.Rendering.Canvas.CanvasShape? shape, Vector2[] buffer)
        {
            int count = 0;
            if (shape == null || buffer.Length == 0) return 0;

            SnapAnchor mask = AnchorsFor(shape) & ActiveAnchors;
            if (mask == SnapAnchor.None) return 0;

            void Add(float x, float y)
            {
                if (count >= buffer.Length || count >= MaxAnchorsPerShape) return;
                if (!float.IsFinite(x) || !float.IsFinite(y)) return;
                for (int i = 0; i < count; i++)
                {
                    // 去重：同一位置（0.01 局部单位）只算一个锚点
                    if (MathF.Abs(buffer[i].X - x) <= 0.01f && MathF.Abs(buffer[i].Y - y) <= 0.01f) return;
                }
                buffer[count++] = new Vector2(x, y);
            }

            XnaRectangleF b = shape.GetLocalBounds();
            if (IsFiniteRect(b))
            {
                float cx = b.X + b.Width * 0.5f;
                float cy = b.Y + b.Height * 0.5f;
                if ((mask & SnapAnchor.Corners) != 0)
                {
                    Add(b.Left, b.Top); Add(b.Right, b.Top);
                    Add(b.Left, b.Bottom); Add(b.Right, b.Bottom);
                }
                if ((mask & SnapAnchor.EdgeMidpoints) != 0)
                {
                    Add(cx, b.Top); Add(cx, b.Bottom);
                    Add(b.Left, cy); Add(b.Right, cy);
                }
                if ((mask & SnapAnchor.Center) != 0) Add(cx, cy);
            }

            Vector2[]? points = shape switch
            {
                StoneEngine.Rendering.Canvas.CanvasPolylineCommand poly => poly.Points,
                StoneEngine.Rendering.Canvas.CanvasPolygonCommand gon => gon.Points,
                StoneEngine.Rendering.Canvas.CanvasCurveCommand curve => curve.Points,
                StoneEngine.Rendering.Canvas.CanvasBezierCommand bezier => bezier.ControlPoints,
                _ => null,
            };
            if (points != null && points.Length > 0)
            {
                if ((mask & (SnapAnchor.Endpoints | SnapAnchor.Vertices)) != 0)
                {
                    foreach (Vector2 p in points) Add(p.X, p.Y);
                }
                if ((mask & SnapAnchor.SegmentMidpoints) != 0)
                {
                    for (int i = 0; i + 1 < points.Length; i++)
                        Add((points[i].X + points[i + 1].X) * 0.5f, (points[i].Y + points[i + 1].Y) * 0.5f);
                }
            }
            else if (shape is StoneEngine.Rendering.Canvas.CanvasLineCommand line)
            {
                if ((mask & SnapAnchor.Endpoints) != 0)
                {
                    Add(line.Start.X, line.Start.Y);
                    Add(line.End.X, line.End.Y);
                }
                if ((mask & SnapAnchor.SegmentMidpoints) != 0)
                    Add((line.Start.X + line.End.X) * 0.5f, (line.Start.Y + line.End.Y) * 0.5f);
            }

            // 带旋转的图元：锚点整体绕包围盒中心旋转（跟着图元转，否则吸附点会留在原位）
            if (shape.HasRotation && count > 0)
            {
                Vector2 rc = shape.RotationCenter;
                float rdeg = shape.Rotation;
                for (int i = 0; i < count; i++)
                    buffer[i] = StoneEngine.Rendering.Canvas.CanvasShapeGeometry.RotatePoint(buffer[i], rc, rdeg);
            }

            return count;
        }

        /// <summary>
        /// 锚点对锚点的整体位移吸附：自身包围盒的 9 个锚点（4 角 + 4 边中点 + 中心）对目标点集，
        /// 未命中时按网格兜底。**纯函数**，X/Y 各自取最小绝对差。
        /// </summary>
        /// <param name="moving">被拖动内容的合并包围盒（吸附前）。</param>
        /// <param name="proposedDelta">鼠标给出的原始位移。</param>
        /// <param name="targets">目标锚点（其它图元 + 画布区域，局部坐标）。</param>
        /// <param name="gridStep">网格步长（0 = 不用）。</param>
        /// <param name="threshold">吸附阈值（局部单位；0 = 关闭）。</param>
        /// <param name="guides">命中的对齐线（追加写入；可空）。</param>
        public static Vector2 SnapMoveByAnchors(XnaRectangleF moving, Vector2 proposedDelta,
            IReadOnlyList<Vector2>? targets, float gridStep, float threshold, List<CanvasSnapGuide>? guides = null)
        {
            if (threshold <= 0f || !IsFiniteRect(moving) || targets == null || targets.Count == 0)
                return SnapMove(moving, proposedDelta, null, null, gridStep, threshold, guides);

            float left = moving.Left + proposedDelta.X;
            float right = moving.Right + proposedDelta.X;
            float centerX = left + moving.Width * 0.5f;
            float top = moving.Top + proposedDelta.Y;
            float bottom = moving.Bottom + proposedDelta.Y;
            float centerY = top + moving.Height * 0.5f;

            float bestDx = 0f, bestDxAbs = float.MaxValue;
            float lineX = 0f;
            bool hitX = false;
            float bestDy = 0f, bestDyAbs = float.MaxValue;
            float lineY = 0f;
            bool hitY = false;
            int tests = 0;

            foreach (Vector2 target in targets)
            {
                if (!float.IsFinite(target.X) || !float.IsFinite(target.Y)) continue;
                tests += 6;
                ConsiderX(target.X, left);
                ConsiderX(target.X, centerX);
                ConsiderX(target.X, right);
                ConsiderY(target.Y, top);
                ConsiderY(target.Y, centerY);
                ConsiderY(target.Y, bottom);
            }

            LastAnchorTests = tests;

            if (!hitX) bestDx = SnapValueToGrid(left, gridStep, threshold) - left;
            if (!hitY) bestDy = SnapValueToGrid(top, gridStep, threshold) - top;

            if (guides != null)
            {
                float gx = left + bestDx;
                float gy = top + bestDy;
                if (hitX) guides.Add(new CanvasSnapGuide(true, lineX, gy - 8f, gy + moving.Height + 8f));
                if (hitY) guides.Add(new CanvasSnapGuide(false, lineY, gx - 8f, gx + moving.Width + 8f));
            }

            return new Vector2(proposedDelta.X + bestDx, proposedDelta.Y + bestDy);

            void ConsiderX(float target, float own)
            {
                float diff = target - own;
                float abs = MathF.Abs(diff);
                // NaN 防护：NaN 参与比较会让条件全 false 并被"采纳"，位移变 NaN → 图元锁死在原点
                if (!float.IsFinite(abs) || abs > threshold || abs >= bestDxAbs) return;
                bestDxAbs = abs;
                bestDx = diff;
                lineX = target;
                hitX = true;
            }

            void ConsiderY(float target, float own)
            {
                float diff = target - own;
                float abs = MathF.Abs(diff);
                if (!float.IsFinite(abs) || abs > threshold || abs >= bestDyAbs) return;
                bestDyAbs = abs;
                bestDy = diff;
                lineY = target;
                hitY = true;
            }
        }
    }
}
