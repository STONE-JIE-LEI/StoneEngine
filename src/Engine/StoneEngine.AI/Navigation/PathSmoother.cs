using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.AI.Navigation
{
    /// <summary>
    /// 路径平滑与视线检测。
    /// <para>视线判定使用 supercover 风格的格遍历：线段经过的每一格都必须可走；
    /// 线段恰好穿过格角时，若启用切角保护则还要求两侧正交邻格均可走（关闭时允许从两阻挡格之间斜穿）。</para>
    /// <para>端点所在格不可走/越界直接返回 false（端点在同一可走格内时为 true）。</para>
    /// </summary>
    public static class PathSmoother
    {
        private const double CornerEpsilon = 1e-6;

        /// <summary>
        /// 视线拉直（string pulling）：从锚点出发，尽量连到最远的可见路径点，循环直到终点。
        /// <para>保持首尾端点不变；每个保留的捷径都经过 <see cref="HasLineOfSight(NavGrid, Vector2, Vector2, bool?)"/> 校验，
        /// 不会穿过阻挡格或违规切角。<paramref name="maxIterations"/> 为视线检测次数上限；达到上限后其余原始点原样保留。</para>
        /// </summary>
        /// <param name="grid">导航网格。</param>
        /// <param name="points">原始折线点（通常为格中心序列，首尾可为任意世界坐标）。</param>
        /// <param name="preventCornerCutting">是否禁止切角；null 表示沿用网格设置。</param>
        /// <param name="maxIterations">最多执行的视线检测次数（≤0 时不进行任何捷径尝试，返回原始点副本）。</param>
        /// <returns>平滑后的新列表；点数 ≤ 原始点数，首尾点保持不变。</returns>
        public static List<Vector2> Smooth(NavGrid grid, IReadOnlyList<Vector2> points, bool? preventCornerCutting = null, int maxIterations = 2048)
        {
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            if (points == null) throw new ArgumentNullException(nameof(points));
            int count = points.Count;
            var result = new List<Vector2>(count);
            if (count <= 1)
            {
                for (int i = 0; i < count; i++) result.Add(points[i]);
                return result;
            }
            if (maxIterations <= 0)
            {
                for (int i = 0; i < count; i++) result.Add(points[i]);
                return result;
            }
            bool prevent = preventCornerCutting ?? grid.PreventCornerCutting;
            result.Add(points[0]);
            int checks = 0;
            int anchor = 0;
            while (anchor < count - 1 && checks < maxIterations)
            {
                int farthest = anchor + 1;
                for (int j = anchor + 2; j < count; j++)
                {
                    if (checks >= maxIterations) break;
                    checks++;
                    if (HasLineOfSight(grid, points[anchor], points[j], prevent))
                    {
                        farthest = j;
                    }
                }
                result.Add(points[farthest]);
                anchor = farthest;
            }
            // 达到迭代上限：剩余原始点原样保留，保证连通性与首尾端点不变。
            for (int i = anchor + 1; i < count; i++) result.Add(points[i]);
            return result;
        }

        /// <summary>
        /// 判断两点之间是否有视线。
        /// <para>遍历线段穿过的所有格（含起点格与终点格），任何一格不可走即 false；
        /// 穿过格角时若启用切角保护，还要求两个正交邻格均可走。
        /// 端点所在格不可走或越界直接 false；两端点位于同一可走格内时直接 true。</para>
        /// </summary>
        /// <param name="grid">导航网格。</param>
        /// <param name="from">起点世界坐标。</param>
        /// <param name="to">终点世界坐标。</param>
        /// <param name="preventCornerCutting">是否禁止切角；null 表示沿用网格设置。</param>
        /// <returns>视线畅通为 true。</returns>
        public static bool HasLineOfSight(NavGrid grid, Vector2 from, Vector2 to, bool? preventCornerCutting = null)
        {
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            bool prevent = preventCornerCutting ?? grid.PreventCornerCutting;
            if (!grid.TryWorldToRawCell(from, out int startX, out int startY)) return false;
            if (!grid.TryWorldToRawCell(to, out int endX, out int endY)) return false;
            if (!grid.InBounds(startX, startY) || !grid.InBounds(endX, endY)) return false;
            if (!grid.IsWalkable(startX, startY) || !grid.IsWalkable(endX, endY)) return false;
            if (startX == endX && startY == endY) return true;

            double ax = ((double)from.X - grid.Origin.X) / grid.CellSize;
            double ay = ((double)from.Y - grid.Origin.Y) / grid.CellSize;
            double bx = ((double)to.X - grid.Origin.X) / grid.CellSize;
            double by = ((double)to.Y - grid.Origin.Y) / grid.CellSize;
            double dx = bx - ax;
            double dy = by - ay;
            int stepX = dx > 0 ? 1 : (dx < 0 ? -1 : 0);
            int stepY = dy > 0 ? 1 : (dy < 0 ? -1 : 0);
            double tDeltaX = stepX != 0 ? Math.Abs(1.0 / dx) : double.PositiveInfinity;
            double tDeltaY = stepY != 0 ? Math.Abs(1.0 / dy) : double.PositiveInfinity;
            double tMaxX = stepX > 0 ? (startX + 1 - ax) / dx : (stepX < 0 ? (startX - ax) / dx : double.PositiveInfinity);
            double tMaxY = stepY > 0 ? (startY + 1 - ay) / dy : (stepY < 0 ? (startY - ay) / dy : double.PositiveInfinity);
            int cx = startX;
            int cy = startY;
            int guard = Math.Abs(endX - startX) + Math.Abs(endY - startY) + 8;
            while (cx != endX || cy != endY)
            {
                if (guard-- <= 0) return false;
                if (stepX != 0 && stepY != 0)
                {
                    bool canStepX = stepX > 0 ? cx < endX : cx > endX;
                    bool canStepY = stepY > 0 ? cy < endY : cy > endY;
                    double diff = tMaxX - tMaxY;
                    if (canStepX && canStepY && Math.Abs(diff) <= CornerEpsilon)
                    {
                        // 线段恰好穿过格角：切角保护要求两侧正交邻格均可走。
                        if (prevent)
                        {
                            if (!grid.IsWalkable(cx + stepX, cy) || !grid.IsWalkable(cx, cy + stepY)) return false;
                        }
                        cx += stepX;
                        cy += stepY;
                        tMaxX += tDeltaX;
                        tMaxY += tDeltaY;
                        if (!grid.IsWalkable(cx, cy)) return false;
                    }
                    else if (!canStepX)
                    {
                        // 已到终点列，剩余线段只沿 Y 前进。
                        cy += stepY;
                        tMaxY += tDeltaY;
                        if (!grid.IsWalkable(cx, cy)) return false;
                    }
                    else if (!canStepY)
                    {
                        // 已到终点行，剩余线段只沿 X 前进。
                        cx += stepX;
                        tMaxX += tDeltaX;
                        if (!grid.IsWalkable(cx, cy)) return false;
                    }
                    else if (diff < 0)
                    {
                        cx += stepX;
                        tMaxX += tDeltaX;
                        if (!grid.IsWalkable(cx, cy)) return false;
                    }
                    else
                    {
                        cy += stepY;
                        tMaxY += tDeltaY;
                        if (!grid.IsWalkable(cx, cy)) return false;
                    }
                }
                else if (stepX != 0)
                {
                    cx += stepX;
                    tMaxX += tDeltaX;
                    if (!grid.IsWalkable(cx, cy)) return false;
                }
                else
                {
                    cy += stepY;
                    tMaxY += tDeltaY;
                    if (!grid.IsWalkable(cx, cy)) return false;
                }
            }
            return true;
        }
    }
}