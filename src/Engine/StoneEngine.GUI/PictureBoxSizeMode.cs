namespace StoneEngine.GUI
{
    /// <summary>
    /// PictureBox 图片显示模式，与 WinForms PictureBox.SizeMode 对齐。
    /// </summary>
    public enum PictureBoxSizeMode
    {
        /// <summary>图片以原始尺寸放置在控件左上角，超出部分裁剪。</summary>
        Normal,

        /// <summary>图片拉伸填满控件区域，不保持宽高比（可能变形）。</summary>
        StretchImage,

        /// <summary>控件尺寸自动跟随图片原始尺寸（设置 Image 后 Size 被覆盖）。</summary>
        AutoSize,

        /// <summary>图片以原始尺寸居中显示，超出部分裁剪。</summary>
        CenterImage,

        /// <summary>图片保持宽高比缩放至完全包含在控件内（contain），不足方向居中。</summary>
        Zoom
    }
}
