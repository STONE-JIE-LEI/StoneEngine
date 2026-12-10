using Microsoft.Xna.Framework;
using StoneEngine.Rendering.Canvas;
using System;

namespace StoneEngine.Editor.CanvasEdit
{
    /// <summary>
    /// 图元工厂：检查器「添加图元」下拉与右键菜单「添加图元」<b>共用</b>这一处，
    /// 保证两个入口造出来的默认尺寸/颜色完全一致（否则同一功能两套默认值，迟早分叉）。
    /// <para>
    /// 所有默认几何都以<b>局部原点为中心</b>：需要放到鼠标位置时直接 <c>Translate(center)</c> 即可。
    /// </para>
    /// </summary>
    public static class CanvasShapeFactory
    {
        /// <summary>可添加的图元种类（顺序 = 下拉顺序）。</summary>
        public static readonly string[] Labels =
        {
            "矩形", "圆角矩形", "圆", "椭圆", "线段", "折线", "曲线",
            "圆弧", "贝塞尔", "多边形", "文本", "纹理", "扇形",
        };

        /// <summary>默认描边色（半透明白，压在深色背景上也看得见）。</summary>
        private static readonly Microsoft.Xna.Framework.Color StrokeColor = new(255, 255, 255, 200);

        /// <summary>默认文字色（不透明白）。</summary>
        private static readonly Microsoft.Xna.Framework.Color TextColor = new(255, 255, 255, 255);

        /// <summary>
        /// 创建指定种类的图元（几何以原点为中心）。索引越界返回 null。
        /// </summary>
        /// <param name="kind">种类索引（见 <see cref="Labels"/>）。</param>
        /// <param name="center">目标中心（画布局部坐标；传 Zero = 画布中心）。</param>
        public static CanvasShape? Create(int kind, Vector2 center)
        {
            CanvasShape? shape = kind switch
            {
                0 => new CanvasRectangleCommand(new StoneEngine.Core.RectangleF(-32f, -24f, 64f, 48f), StrokeColor, filled: false, thickness: 2f),
                1 => new CanvasRoundedRectangleCommand(new StoneEngine.Core.RectangleF(-32f, -24f, 64f, 48f), 10f, StrokeColor, filled: false, thickness: 2f),
                2 => new CanvasCircleCommand(Vector2.Zero, 24f, StrokeColor, filled: false, thickness: 2f),
                3 => new CanvasEllipseCommand
                {
                    Center = Vector2.Zero, RadiusX = 32f, RadiusY = 20f,
                    Color = StrokeColor, Thickness = 2f,
                },
                4 => new CanvasLineCommand(new Vector2(-32f, 0f), new Vector2(32f, 0f), StrokeColor, 2f),
                5 => new CanvasPolylineCommand
                {
                    Points = new[] { new Vector2(-32f, 0f), new Vector2(0f, -24f), new Vector2(32f, 0f) },
                    Color = StrokeColor, Thickness = 2f,
                },
                6 => new CanvasCurveCommand(
                    new[] { new Vector2(-32f, 16f), new Vector2(0f, -16f), new Vector2(32f, 16f) },
                    StrokeColor, 0.5f, 2f),
                7 => new CanvasArcCommand(Vector2.Zero, new Vector2(32f, 32f), 0f, 120f, StrokeColor, 3f),
                8 => new CanvasBezierCommand(
                    new[] { new Vector2(-32f, 16f), new Vector2(-12f, -24f), new Vector2(12f, -24f), new Vector2(32f, 16f) },
                    StrokeColor, 2f),
                9 => new CanvasPolygonCommand
                {
                    Points = new[] { new Vector2(0f, -24f), new Vector2(28f, 16f), new Vector2(-28f, 16f) },
                    Color = StrokeColor, Thickness = 2f,
                },
                10 => new CanvasTextCommand
                {
                    Text = "Text", Position = new Vector2(-20f, -10f), FontSize = 20f, Color = TextColor,
                },
                11 => new CanvasImageCommand(null, new StoneEngine.Core.RectangleF(-32f, -32f, 64f, 64f),
                    Microsoft.Xna.Framework.Color.White)
                {
                    // 默认按 1/3 切（64 → 21）：与切分面板的「重置为默认 1/3」一致
                    NineSlice = StoneEngine.Rendering.NineSliceBorder.Uniform(21),
                },
                12 => new CanvasSectorCommand(Vector2.Zero, 40f, -90f, 90f, StrokeColor, filled: true),
                _ => null,
            };

            if (shape == null) return null;

            // 统一按**包围盒中心**对齐到目标点：文本的默认 Position 是左上角锚点，
            // 不归一化的话"添加到鼠标位置"会偏半个字宽（实测偏移 20px）。
            StoneEngine.Core.RectangleF b = shape.GetLocalBounds();
            shape.Translate(new Vector2(
                center.X - (b.X + b.Width * 0.5f),
                center.Y - (b.Y + b.Height * 0.5f)));
            return shape;
        }
    }
}
