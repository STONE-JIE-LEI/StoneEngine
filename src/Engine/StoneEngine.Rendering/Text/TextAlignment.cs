namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// 文本水平对齐方式。
    /// 决定文本绘制时 origin 在文本水平方向上的位置（相对于 MeasureString 的宽度）。
    /// </summary>
    public enum TextHorizontalAlignment
    {
        /// <summary>左对齐：Pivot.X = 0，WorldPosition 落在文本左边缘。</summary>
        Left,
        /// <summary>水平居中：Pivot.X = 0.5，WorldPosition 落在文本水平中心。</summary>
        Center,
        /// <summary>右对齐：Pivot.X = 1，WorldPosition 落在文本右边缘。</summary>
        Right
    }

    /// <summary>
    /// 文本垂直对齐方式。
    /// 决定文本绘制时 origin 在文本垂直方向上的位置（相对于 MeasureString 的高度）。
    /// </summary>
    public enum TextVerticalAlignment
    {
        /// <summary>顶对齐：Pivot.Y = 0，WorldPosition 落在文本顶部。</summary>
        Top,
        /// <summary>垂直居中：Pivot.Y = 0.5，WorldPosition 落在文本垂直中心。</summary>
        Center,
        /// <summary>底对齐：Pivot.Y = 1，WorldPosition 落在文本底部。</summary>
        Bottom
    }
}
