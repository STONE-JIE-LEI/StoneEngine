using System;
using System.Collections.Generic;
using System.Numerics;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>图画布视图状态与坐标换算</b>——纯数学、无 ImGui 依赖，可无窗口验证（控制台断言）。
    /// <para>
    /// 约定：<c>screen = origin + pan + canvas * zoom</c>（与 <c>AtlasSplitPanel</c> 的锚点缩放同一套数学）。
    /// <paramref name="origin"/> 为画布区域左上角的屏幕坐标（每帧由调用方传入，故本类不持有窗口位置）。
    /// </para>
    /// </summary>
    public sealed class GraphCanvas
    {
        /// <summary>缩放（1 = 100%）。</summary>
        public float Zoom { get; set; } = 1f;

        /// <summary>平移（屏幕像素；相对画布区域左上角）。</summary>
        public Vector2 Pan { get; set; } = Vector2.Zero;

        /// <summary>最小缩放。</summary>
        public const float MinZoom = 0.35f;

        /// <summary>最大缩放。</summary>
        public const float MaxZoom = 2.5f;

        /// <summary>画布坐标 → 屏幕坐标。</summary>
        public Vector2 CanvasToScreen(Vector2 canvas, Vector2 origin)
            => origin + Pan + canvas * Zoom;

        /// <summary>屏幕坐标 → 画布坐标。</summary>
        public Vector2 ScreenToCanvas(Vector2 screen, Vector2 origin)
            => (screen - origin - Pan) / Zoom;

        /// <summary>
        /// 以某屏幕点为锚点缩放：保持锚点下的画布点不动。
        /// <c>pan' = (anchor - origin) - anchorCanvas * zoom'</c>
        /// </summary>
        public void ZoomAt(float newZoom, Vector2 anchorScreen, Vector2 origin)
        {
            newZoom = Math.Clamp(newZoom, MinZoom, MaxZoom);
            Vector2 anchorCanvas = ScreenToCanvas(anchorScreen, origin);
            Zoom = newZoom;
            Pan = (anchorScreen - origin) - anchorCanvas * Zoom;
        }

        /// <summary>按屏幕像素平移。</summary>
        public void PanBy(Vector2 deltaScreen) => Pan += deltaScreen;

        /// <summary>
        /// 把全部节点适配进视口（含内边距），并居中。
        /// </summary>
        /// <param name="nodes">节点集合（画布坐标）。</param>
        /// <param name="viewportSize">画布区域尺寸（像素）。</param>
        public void FitToNodes(IReadOnlyList<GraphNode> nodes, Vector2 viewportSize)
        {
            if (nodes == null || nodes.Count == 0)
            {
                Zoom = 1f;
                Pan = Vector2.Zero;
                return;
            }
            var rects = new List<GraphRect>(nodes.Count);
            foreach (var n in nodes) rects.Add(new GraphRect(n.X, n.Y, n.Width, n.Height));
            FitToNodes(rects, viewportSize);
        }

        /// <summary>
        /// 把全部<b>可视矩形</b>适配进视口（P2 口径：高 = max(数据高, 内容自适应高)），并居中。
        /// </summary>
        /// <param name="rects">节点可视矩形（画布坐标）。</param>
        /// <param name="viewportSize">画布区域尺寸（像素）。</param>
        public void FitToNodes(IReadOnlyList<GraphRect> rects, Vector2 viewportSize)
        {
            if (rects == null || rects.Count == 0)
            {
                Zoom = 1f;
                Pan = Vector2.Zero;
                return;
            }

            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            foreach (var n in rects)
            {
                minX = MathF.Min(minX, n.X);
                minY = MathF.Min(minY, n.Y);
                maxX = MathF.Max(maxX, n.Right);
                maxY = MathF.Max(maxY, n.Bottom);
            }

            const float padPx = 28f;
            float contentW = MathF.Max(1f, maxX - minX);
            float contentH = MathF.Max(1f, maxY - minY);
            float fitZoom = MathF.Min(
                MathF.Max(1f, viewportSize.X - padPx * 2f) / contentW,
                MathF.Max(1f, viewportSize.Y - padPx * 2f) / contentH);
            Zoom = Math.Clamp(fitZoom, MinZoom, MaxZoom);

            var contentCenter = new Vector2((minX + maxX) * 0.5f, (minY + maxY) * 0.5f);
            Pan = viewportSize * 0.5f - contentCenter * Zoom;
        }
    }
}
