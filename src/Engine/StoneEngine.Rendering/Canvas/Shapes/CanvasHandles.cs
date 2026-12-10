using Microsoft.Xna.Framework;

namespace StoneEngine.Rendering.Canvas
{
    /// <summary>图元手柄种类（决定拖拽时改哪条边/哪个控制点）。</summary>
    public enum CanvasHandleKind
    {
        /// <summary>无。</summary>
        None = 0,

        /// <summary>左上角（缩放）。</summary>
        TopLeft,
        /// <summary>上边中点（改高度）。</summary>
        Top,
        /// <summary>右上角（缩放）。</summary>
        TopRight,
        /// <summary>右边中点（改宽度）。</summary>
        Right,
        /// <summary>右下角（缩放）。</summary>
        BottomRight,
        /// <summary>下边中点（改高度）。</summary>
        Bottom,
        /// <summary>左下角（缩放）。</summary>
        BottomLeft,
        /// <summary>左边中点（改宽度）。</summary>
        Left,

        /// <summary>线段起点。</summary>
        LineStart,
        /// <summary>线段终点。</summary>
        LineEnd,

        /// <summary>X 半轴（圆/椭圆左右点）。</summary>
        RadiusX,
        /// <summary>Y 半轴（圆/椭圆上下点）。</summary>
        RadiusY,

        /// <summary>顶点（折线/多边形/曲线的途经点）。</summary>
        Vertex,
        /// <summary>贝塞尔控制点。</summary>
        ControlPoint,

        /// <summary>扇形外半径（沿扫掠中线的弧点）。</summary>
        SectorRadius,
        /// <summary>扇形起始边（拖拽改 StartAngle）。</summary>
        SectorStart,
        /// <summary>扇形终止边（拖拽改 SweepAngle）。</summary>
        SectorEnd,
    }

    /// <summary>
    /// 一个手柄：局部坐标 + 种类 + 序号。
    /// <para>
    /// 序号用于区分同类手柄（如折线的第 2 个顶点、贝塞尔的第 3 个控制点）；
    /// <see cref="Kind"/> 决定 <c>ApplyHandle</c> 改哪个字段。
    /// </para>
    /// </summary>
    public readonly struct CanvasHandle
    {
        /// <summary>构造手柄。</summary>
        public CanvasHandle(Vector2 local, CanvasHandleKind kind, int index)
        {
            Local = local;
            Kind = kind;
            Index = index;
        }

        /// <summary>手柄位置（画布局部坐标）。</summary>
        public Vector2 Local { get; }

        /// <summary>手柄种类。</summary>
        public CanvasHandleKind Kind { get; }

        /// <summary>同类手柄内的序号（顶点序号 / 控制点序号）。</summary>
        public int Index { get; }
    }
}
