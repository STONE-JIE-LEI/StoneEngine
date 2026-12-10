namespace StoneEngine.Editor.CanvasEdit
{
    /// <summary>画布烘焙的两种用途（决定底色与输出位置，其余绘制逻辑完全相同）。</summary>
    public enum CanvasBakeMode
    {
        /// <summary>编辑器预览：实底（资产背景色）→ 临时目录 → 打开纹理查看器。</summary>
        Preview,

        /// <summary>导出纹理：<b>透明底</b> → <c>Content/Exports/</c> → 刷新资产目录（可被 Sprite/GUI 按名引用）。</summary>
        Export,
    }

    /// <summary>
    /// 画布 PNG 导出结果（面板状态行 / 自检断言 / 控制台日志共用同一份事实）。
    /// <para>
    /// <b>为什么要有这个类型</b>：导出的价值不在于"写出一个 png"，而在于"这张 png 变成可用资产名"。
    /// 所以结果里必须能区分三段：文件写成功（<see cref="Path"/>）、资产目录收录成功
    /// （<see cref="Registered"/>）、尺寸（<see cref="Width"/>×<see cref="Height"/>，用来核对"烤的是不是内容区域"）——
    /// 只回报"成功/失败"会把"文件在但没注册"这种半成功状态藏起来，那正是构建预检报假 error 的成因。
    /// </para>
    /// </summary>
    /// <param name="Path">PNG 绝对路径（失败时为 null）。</param>
    /// <param name="AssetName">资产名（<c>Exports/&lt;名&gt;_bake</c>；失败/预览时为 null）。</param>
    /// <param name="Registered">资产目录是否已收录该资产名（导出即注册的判据；预览恒 false）。</param>
    /// <param name="Width">产出图片宽度（像素）。</param>
    /// <param name="Height">产出图片高度（像素）。</param>
    /// <param name="Error">失败原因（成功为 null）。</param>
    public readonly record struct CanvasExportResult(
        string? Path,
        string? AssetName,
        bool Registered,
        int Width,
        int Height,
        string? Error)
    {
        /// <summary>是否无错误。</summary>
        public bool Ok => Error == null;

        /// <summary>尺寸文本（日志/状态行用）。</summary>
        public string SizeText => Width > 0 && Height > 0 ? $"{Width}×{Height}" : "-";
    }
}
