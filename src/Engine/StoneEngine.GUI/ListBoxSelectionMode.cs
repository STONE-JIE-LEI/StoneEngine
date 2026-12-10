namespace StoneEngine.GUI
{
    /// <summary>ListBox 的选择模式。v1 仅支持单选。</summary>
    public enum ListBoxSelectionMode
    {
        /// <summary>单选：点击选中一项，再点其他项切换选择。</summary>
        Single,
        /// <summary>不可选择（仅展示列表）。</summary>
        None,
    }
}
