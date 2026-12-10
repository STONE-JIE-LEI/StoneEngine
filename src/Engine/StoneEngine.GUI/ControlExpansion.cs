using Microsoft.Xna.Framework;

namespace StoneEngine.GUI
{
    /// <summary>
    /// <see cref="Control"/> 布局便捷扩展方法。
    /// </summary>
    public static class ControlExpansion
    {
        /// <summary>
        /// 将控件设置在父容器中心，若控件无父容器则设置在桌面中心。
        /// </summary>
        /// <param name="control">要居中的控件。</param>
        public static void AlignCenter(this Control control)
        {
            control.Location = control.Parent != null ?
                control.Parent.RelativeBounds.Center - new Point(control.Width / 2, control.Height / 2) :
                control.Desktop.Bounds.Center - new Point(control.Width / 2, control.Height / 2);
        }
    }
}
