using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;

namespace StoneEngine.Rendering.Canvas
{
    /// <summary>
    /// 图元手柄的分派中心：查数量 / 取位置 / 应用拖拽。
    /// <para>
    /// <b>为什么用静态分派而不是虚成员</b>：10 个 <c>sealed</c> 图元各加 4 个 override 是 40 处样板，
    /// 而手柄逻辑高度同构（角/边/端点/顶点）。集中在一处 <c>switch</c> 里：
    /// 新增图元只改一个文件、断言可以脱离编辑器直接跑、也不会让"图元定义"被 UI 概念污染。
    /// </para>
    /// </summary>
    public static class CanvasHandleProvider
    {
        /// <summary>手柄最小尺寸（拖到翻转时防止宽高归零）。</summary>
        public const float MinSize = 1f;

        /// <summary>该图元支持的手柄数量（0 = 不支持）。</summary>
        public static int GetCount(CanvasShape? shape) => shape switch
        {
            CanvasRectangleCommand => 8,
            CanvasRoundedRectangleCommand => 8,
            CanvasCircleCommand => 4,
            CanvasEllipseCommand => 4,
            CanvasLineCommand => 2,
            CanvasPolylineCommand p => p.Points?.Length ?? 0,
            CanvasPolygonCommand g => g.Points?.Length ?? 0,
            CanvasCurveCommand c => c.Points?.Length ?? 0,
            CanvasBezierCommand b => Math.Min(4, b.ControlPoints?.Length ?? 0),
            CanvasSectorCommand => 3,
            CanvasImageCommand => 8,
            _ => 0,
        };

        /// <summary>是否支持手柄。</summary>
        public static bool Supports(CanvasShape? shape) => GetCount(shape) > 0;

        /// <summary>取第 <paramref name="index"/> 个手柄的位置与种类。</summary>
        public static bool TryGet(CanvasShape? shape, int index, out CanvasHandle handle)
        {
            handle = default;
            if (shape == null || index < 0) return false;

            switch (shape)
            {
                case CanvasRectangleCommand rect:
                    return TryGetBoxHandle(rect.Rect, index, out handle);

                case CanvasRoundedRectangleCommand rounded:
                    return TryGetBoxHandle(rounded.Rect, index, out handle);

                case CanvasImageCommand image:
                    return TryGetBoxHandle(image.Destination, index, out handle);

                case CanvasCircleCommand circle:
                {
                    var handles = new[]
                    {
                        new CanvasHandle(new Vector2(circle.Center.X + circle.Radius, circle.Center.Y), CanvasHandleKind.RadiusX, 0),
                        new CanvasHandle(new Vector2(circle.Center.X, circle.Center.Y + circle.Radius), CanvasHandleKind.RadiusY, 1),
                        new CanvasHandle(new Vector2(circle.Center.X - circle.Radius, circle.Center.Y), CanvasHandleKind.RadiusX, 2),
                        new CanvasHandle(new Vector2(circle.Center.X, circle.Center.Y - circle.Radius), CanvasHandleKind.RadiusY, 3),
                    };
                    if (index >= handles.Length) return false;
                    handle = handles[index];
                    return true;
                }

                case CanvasEllipseCommand ellipse:
                {
                    var handles = new[]
                    {
                        new CanvasHandle(new Vector2(ellipse.Center.X + ellipse.RadiusX, ellipse.Center.Y), CanvasHandleKind.RadiusX, 0),
                        new CanvasHandle(new Vector2(ellipse.Center.X, ellipse.Center.Y + ellipse.RadiusY), CanvasHandleKind.RadiusY, 1),
                        new CanvasHandle(new Vector2(ellipse.Center.X - ellipse.RadiusX, ellipse.Center.Y), CanvasHandleKind.RadiusX, 2),
                        new CanvasHandle(new Vector2(ellipse.Center.X, ellipse.Center.Y - ellipse.RadiusY), CanvasHandleKind.RadiusY, 3),
                    };
                    if (index >= handles.Length) return false;
                    handle = handles[index];
                    return true;
                }

                case CanvasLineCommand line:
                {
                    if (index == 0) { handle = new CanvasHandle(line.Start, CanvasHandleKind.LineStart, 0); return true; }
                    if (index == 1) { handle = new CanvasHandle(line.End, CanvasHandleKind.LineEnd, 1); return true; }
                    return false;
                }

                case CanvasPolylineCommand polyline:
                    return TryGetVertex(polyline.Points, index, out handle);

                case CanvasPolygonCommand polygon:
                    return TryGetVertex(polygon.Points, index, out handle);

                case CanvasCurveCommand curve:
                    return TryGetVertex(curve.Points, index, out handle);

                case CanvasBezierCommand bezier:
                {
                    if (bezier.ControlPoints == null || index >= bezier.ControlPoints.Length || index >= 4) return false;
                    handle = new CanvasHandle(bezier.ControlPoints[index], CanvasHandleKind.ControlPoint, index);
                    return true;
                }

                case CanvasSectorCommand sector:
                {
                    float r = MathF.Abs(sector.Radius);
                    switch (index)
                    {
                        case 0:
                            handle = new CanvasHandle(
                                CanvasShapeGeometry.Polar(sector.Center, r, sector.StartAngle + sector.SweepAngle * 0.5f),
                                CanvasHandleKind.SectorRadius, 0);
                            return true;
                        case 1:
                            handle = new CanvasHandle(
                                CanvasShapeGeometry.Polar(sector.Center, r, sector.StartAngle),
                                CanvasHandleKind.SectorStart, 1);
                            return true;
                        case 2:
                            handle = new CanvasHandle(
                                CanvasShapeGeometry.Polar(sector.Center, r, sector.StartAngle + sector.SweepAngle),
                                CanvasHandleKind.SectorEnd, 2);
                            return true;
                        default:
                            return false;
                    }
                }

                default:
                    return false;
            }
        }

        /// <summary>
        /// 应用手柄拖拽：把第 <paramref name="handle"/> 个手柄拖到 <paramref name="local"/> 后的新状态写回图元。
        /// <para>矩形类会归一化（允许拖成翻转）并保证宽高不小于 <see cref="MinSize"/>。</para>
        /// </summary>
        public static void Apply(CanvasShape? shape, CanvasHandle handle, Vector2 local)
        {
            if (shape == null) return;

            switch (shape)
            {
                case CanvasRectangleCommand rect:
                    rect.Rect = ApplyBoxHandle(rect.Rect, handle, local);
                    break;

                case CanvasRoundedRectangleCommand rounded:
                    rounded.Rect = ApplyBoxHandle(rounded.Rect, handle, local);
                    break;

                case CanvasImageCommand image:
                    image.Destination = ApplyBoxHandle(image.Destination, handle, local);
                    break;

                case CanvasCircleCommand circle:
                    if (handle.Kind == CanvasHandleKind.RadiusX)
                        circle.Radius = MathF.Max(0.5f, MathF.Abs(local.X - circle.Center.X));
                    else if (handle.Kind == CanvasHandleKind.RadiusY)
                        circle.Radius = MathF.Max(0.5f, MathF.Abs(local.Y - circle.Center.Y));
                    break;

                case CanvasEllipseCommand ellipse:
                    if (handle.Kind == CanvasHandleKind.RadiusX)
                        ellipse.RadiusX = MathF.Max(0.5f, MathF.Abs(local.X - ellipse.Center.X));
                    else if (handle.Kind == CanvasHandleKind.RadiusY)
                        ellipse.RadiusY = MathF.Max(0.5f, MathF.Abs(local.Y - ellipse.Center.Y));
                    break;

                case CanvasLineCommand line:
                    if (handle.Kind == CanvasHandleKind.LineStart) line.Start = local;
                    else if (handle.Kind == CanvasHandleKind.LineEnd) line.End = local;
                    break;

                case CanvasPolylineCommand polyline:
                    SetVertex(polyline.Points, handle, local);
                    break;

                case CanvasPolygonCommand polygon:
                    SetVertex(polygon.Points, handle, local);
                    break;

                case CanvasCurveCommand curve:
                    SetVertex(curve.Points, handle, local);
                    break;

                case CanvasBezierCommand bezier:
                    if (bezier.ControlPoints != null && handle.Index >= 0 && handle.Index < bezier.ControlPoints.Length)
                        bezier.ControlPoints[handle.Index] = local;
                    break;

                case CanvasSectorCommand sector:
                    ApplySectorHandle(sector, handle, local);
                    break;
            }
        }

        // ===== 内部 =====

        private static bool TryGetVertex(Vector2[]? points, int index, out CanvasHandle handle)
        {
            handle = default;
            if (points == null || index < 0 || index >= points.Length) return false;
            handle = new CanvasHandle(points[index], CanvasHandleKind.Vertex, index);
            return true;
        }

        private static void SetVertex(Vector2[]? points, CanvasHandle handle, Vector2 local)
        {
            if (points == null || handle.Index < 0 || handle.Index >= points.Length) return;
            points[handle.Index] = local;
        }

        /// <summary>包围盒 8 向手柄：0=左上 1=上 2=右上 3=右 4=右下 5=下 6=左下 7=左。</summary>
        private static bool TryGetBoxHandle(RectangleF rect, int index, out CanvasHandle handle)
        {
            handle = default;
            float cx = rect.X + rect.Width * 0.5f;
            float cy = rect.Y + rect.Height * 0.5f;

            (Vector2 Pos, CanvasHandleKind Kind) entry = index switch
            {
                0 => (new Vector2(rect.Left, rect.Top), CanvasHandleKind.TopLeft),
                1 => (new Vector2(cx, rect.Top), CanvasHandleKind.Top),
                2 => (new Vector2(rect.Right, rect.Top), CanvasHandleKind.TopRight),
                3 => (new Vector2(rect.Right, cy), CanvasHandleKind.Right),
                4 => (new Vector2(rect.Right, rect.Bottom), CanvasHandleKind.BottomRight),
                5 => (new Vector2(cx, rect.Bottom), CanvasHandleKind.Bottom),
                6 => (new Vector2(rect.Left, rect.Bottom), CanvasHandleKind.BottomLeft),
                7 => (new Vector2(rect.Left, cy), CanvasHandleKind.Left),
                _ => (Vector2.Zero, CanvasHandleKind.None),
            };

            if (entry.Kind == CanvasHandleKind.None) return false;
            handle = new CanvasHandle(entry.Pos, entry.Kind, index);
            return true;
        }

        /// <summary>扇形手柄：半径点改 Radius；起点/终点改角度（拖起点时保持终点不动）。</summary>
        private static void ApplySectorHandle(CanvasSectorCommand sector, CanvasHandle handle, Vector2 local)
        {
            Vector2 delta = local - sector.Center;
            float distance = delta.Length();
            float angleDeg = MathF.Atan2(delta.Y, delta.X) * 180f / MathF.PI;

            switch (handle.Kind)
            {
                case CanvasHandleKind.SectorRadius:
                    sector.Radius = MathF.Max(0.5f, distance);
                    break;

                case CanvasHandleKind.SectorStart:
                {
                    float endAngle = sector.StartAngle + sector.SweepAngle;
                    sector.StartAngle = angleDeg;
                    sector.SweepAngle = NormalizeSweep(endAngle - angleDeg);
                    break;
                }

                case CanvasHandleKind.SectorEnd:
                    sector.SweepAngle = NormalizeSweep(angleDeg - sector.StartAngle);
                    break;
            }
        }

        /// <summary>把角度差归一到 (-180, 180]，避免拖过一圈后扫掠角暴涨。</summary>
        private static float NormalizeSweep(float degrees)
        {
            degrees %= 360f;
            if (degrees <= -180f) degrees += 360f;
            else if (degrees > 180f) degrees -= 360f;
            return degrees;
        }

        /// <summary>按手柄种类改矩形的一条边/一个角，并归一化（允许拖过翻转），宽高至少 <see cref="MinSize"/>。</summary>
        private static RectangleF ApplyBoxHandle(RectangleF rect, CanvasHandle handle, Vector2 local)
        {
            float left = rect.Left, top = rect.Top, right = rect.Right, bottom = rect.Bottom;

            switch (handle.Kind)
            {
                case CanvasHandleKind.TopLeft: left = local.X; top = local.Y; break;
                case CanvasHandleKind.Top: top = local.Y; break;
                case CanvasHandleKind.TopRight: right = local.X; top = local.Y; break;
                case CanvasHandleKind.Right: right = local.X; break;
                case CanvasHandleKind.BottomRight: right = local.X; bottom = local.Y; break;
                case CanvasHandleKind.Bottom: bottom = local.Y; break;
                case CanvasHandleKind.BottomLeft: left = local.X; bottom = local.Y; break;
                case CanvasHandleKind.Left: left = local.X; break;
                default: return rect;
            }

            float x = MathF.Min(left, right);
            float y = MathF.Min(top, bottom);
            float w = MathF.Max(MinSize, MathF.Abs(right - left));
            float h = MathF.Max(MinSize, MathF.Abs(bottom - top));
            return new RectangleF(x, y, w, h);
        }
    }
}
