using Microsoft.Xna.Framework;
using StoneEngine.Rendering.Canvas;
using System;
using System.Collections.Generic;

namespace StoneEngine.Editor.CanvasEdit
{
    /// <summary>
    /// 折线 / 多边形 / 曲线的顶点编辑（插入 · 删除 · 就近线段查找）。
    /// <para>
    /// <b>为什么是纯函数</b>：顶点增删是"几何操作"，不该依赖 ImGui 或相机；抽出来之后
    /// 控制器只负责"什么时候调用"，断言直接调这里 —— 同一条逻辑不会有两份。
    /// </para>
    /// <para>
    /// <b>最小顶点数</b>：多边形 ≥ 3（再少就不成面）、折线/曲线 ≥ 2（再少就不成线）。
    /// 删除时低于下限直接拒绝，不做"自动降级成别的图元"。
    /// </para>
    /// </summary>
    public static class CanvasVertexEdit
    {
        /// <summary>该图元是否支持顶点编辑（目前：折线 / 多边形 / 曲线）。</summary>
        public static bool Supports(CanvasShape? shape) => shape switch
        {
            CanvasPolylineCommand => true,
            CanvasPolygonCommand => true,
            CanvasCurveCommand => true,
            _ => false,
        };

        /// <summary>取可编辑的顶点数组（不可编辑返回 null）。</summary>
        public static Vector2[]? GetPoints(CanvasShape? shape) => shape switch
        {
            CanvasPolylineCommand poly => poly.Points,
            CanvasPolygonCommand gon => gon.Points,
            CanvasCurveCommand curve => curve.Points,
            _ => null,
        };

        /// <summary>写回顶点数组（保持同一实例，避免打断选中/组引用）。</summary>
        private static bool SetPoints(CanvasShape shape, Vector2[] points)
        {
            switch (shape)
            {
                case CanvasPolylineCommand poly: poly.Points = points; return true;
                case CanvasPolygonCommand gon: gon.Points = points; return true;
                case CanvasCurveCommand curve: curve.Points = points; return true;
                default: return false;
            }
        }

        /// <summary>顶点数下限（多边形 3，其余 2）。</summary>
        public static int MinPoints(CanvasShape? shape) => shape is CanvasPolygonCommand ? 3 : 2;

        /// <summary>
        /// 找离 <paramref name="local"/> 最近的线段（多边形含闭合边），用于"双击边插入顶点"。
        /// </summary>
        /// <param name="shape">图元。</param>
        /// <param name="local">画布局部坐标。</param>
        /// <param name="afterIndex">最近线段起点索引（插入点应插在 afterIndex+1）。</param>
        /// <param name="projected">投影点（用于把新顶点吸附在线段上，而不是鼠标原始位置）。</param>
        /// <param name="distance">点到线段距离。</param>
        public static bool TryFindNearestSegment(CanvasShape? shape, Vector2 local,
            out int afterIndex, out Vector2 projected, out float distance)
        {
            afterIndex = -1;
            projected = local;
            distance = float.MaxValue;

            Vector2[]? points = GetPoints(shape);
            if (points == null || points.Length < 2) return false;

            bool closed = shape is CanvasPolygonCommand;
            int segments = closed ? points.Length : points.Length - 1;
            for (int i = 0; i < segments; i++)
            {
                Vector2 a = points[i];
                Vector2 b = points[(i + 1) % points.Length];
                Vector2 p = ProjectOnSegment(local, a, b);
                float d = Vector2.Distance(local, p);
                if (!float.IsFinite(d) || d >= distance) continue;
                distance = d;
                projected = p;
                afterIndex = i;
            }
            return afterIndex >= 0;
        }

        /// <summary>点在线段上的投影（clamp 到端点内）。</summary>
        public static Vector2 ProjectOnSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float len2 = ab.LengthSquared();
            if (!float.IsFinite(len2) || len2 <= 1e-6f) return a;
            float t = Vector2.Dot(p - a, ab) / len2;
            t = Math.Clamp(t, 0f, 1f);
            return a + ab * t;
        }

        /// <summary>在 <paramref name="afterIndex"/> 之后插入一个顶点。</summary>
        public static bool Insert(CanvasShape? shape, int afterIndex, Vector2 point)
        {
            Vector2[]? points = GetPoints(shape);
            if (shape == null || points == null) return false;
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) return false;

            int insertAt = Math.Clamp(afterIndex + 1, 0, points.Length);
            var next = new Vector2[points.Length + 1];
            Array.Copy(points, 0, next, 0, insertAt);
            next[insertAt] = point;
            Array.Copy(points, insertAt, next, insertAt + 1, points.Length - insertAt);
            return SetPoints(shape, next);
        }

        /// <summary>删除第 <paramref name="index"/> 个顶点（低于下限时拒绝）。</summary>
        public static bool Remove(CanvasShape? shape, int index)
        {
            Vector2[]? points = GetPoints(shape);
            if (shape == null || points == null) return false;
            if (index < 0 || index >= points.Length) return false;
            if (points.Length <= MinPoints(shape)) return false;

            var next = new Vector2[points.Length - 1];
            Array.Copy(points, 0, next, 0, index);
            Array.Copy(points, index + 1, next, index, points.Length - index - 1);
            return SetPoints(shape, next);
        }

        /// <summary>顶点坐标列表（叠加层提示用；不可编辑返回空）。</summary>
        public static IReadOnlyList<Vector2> EnumeratePoints(CanvasShape? shape)
            => GetPoints(shape) ?? (IReadOnlyList<Vector2>)Array.Empty<Vector2>();
    }
}
