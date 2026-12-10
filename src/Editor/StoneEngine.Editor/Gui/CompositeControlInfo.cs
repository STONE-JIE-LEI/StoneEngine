namespace StoneEngine.Editor.Gui
{
    /// <summary>
    /// 编辑器组合控件目录条目：一个 <c>.comc</c> 资产的 canonical 名、磁盘路径与设计尺寸。
    /// <para>由 <c>EditorApp.RefreshCompositeControls</c> 从 <c>AssetCatalog.CompositeControls</c> 解析生成；
    /// 只读缓存，不写盘。</para>
    /// </summary>
    public sealed record CompositeControlInfo(
        string Name,
        string CatalogName,
        string Uri,
        int DesignWidth,
        int DesignHeight)
    {
        /// <summary>Toolbox/检查器显示文本。</summary>
        public string DisplayName => $"{Name}  {DesignWidth}×{DesignHeight}";
    }
}
