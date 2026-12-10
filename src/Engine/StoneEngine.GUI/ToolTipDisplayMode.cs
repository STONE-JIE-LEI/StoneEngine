namespace StoneEngine.GUI
{
    /// <summary>
    /// ToolTip 提示窗口的显示层级模式。
    /// 两种模式下提示窗口都是顶层控件，不会被任何容器裁剪。
    /// </summary>
    public enum ToolTipDisplayMode
    {
        /// <summary>
        /// 悬停在所有控件的最顶层：提示绘制在所有控件（含模态对话框）之后，
        /// 任何窗口/控件都不会覆盖它。
        /// </summary>
        TopMost,

        /// <summary>
        /// 只悬停在当前宿主控件的父容器的最顶层：提示紧随宿主所在窗口（顶层祖先）
        /// 之后绘制——覆盖该窗口的内容，但会被更高层的窗口覆盖。
        /// 提示仍为顶层控件，不进入容器，因此不会被任何容器裁剪。
        /// </summary>
        OwnerContainerTop,
    }
}
