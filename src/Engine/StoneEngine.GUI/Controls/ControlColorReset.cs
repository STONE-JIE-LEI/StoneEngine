using Microsoft.Xna.Framework;

namespace StoneEngine.GUI.Controls
{
    // 颜色槽位还原：属性框「使用默认」= 删资产键 + 把控件里的 Color? 槽位置 null（回主题色）。
    // ★ 为什么单独一个 partial 文件：这些方法只做「置空 + 通知」，散落到各控件里会淹没真正逻辑；
    //   放一处便于对照 GuiPropertySchema.ColorResets 的映射表逐条核对。

    /// <summary>按钮的颜色还原。</summary>
    public partial class Button
    {
        /// <summary>前景色回主题默认。</summary>
        public void ClearForegroundColor() => ClearColorSlot(ref _foregroundColor, nameof(ForegroundColor));

        /// <summary>悬停背景色回主题默认。</summary>
        public void ClearMouseHoverBackgroundColor()
            => ClearColorSlot(ref _mouseHoverBackgroundColor, nameof(MouseHoverBackgroundColor));

        /// <summary>悬停前景色回主题默认。</summary>
        public void ClearMouseHoverForegroundColor()
            => ClearColorSlot(ref _mouseHoverForegroundColor, nameof(MouseHoverForegroundColor));
    }

    /// <summary>复选框的颜色还原（文本色直接写 TextRenderable，无空槽位，不在此列）。</summary>
    public partial class CheckBox
    {
        /// <summary>勾选边框色回主题默认。</summary>
        public void ClearCheckEnableColor()
            => ClearColorSlot(ref _checkEnableColor, nameof(CheckEnableColor));

        /// <summary>勾选填充色回主题默认。</summary>
        public void ClearCheckBoundsColor()
            => ClearColorSlot(ref _checkBoundsColor, nameof(CheckBoundsColor));
    }

    /// <summary>下拉框的颜色还原。</summary>
    public partial class ComboBox
    {
        /// <summary>前景色回主题默认。</summary>
        public void ClearForegroundColor() => ClearColorSlot(ref _foregroundColor, nameof(ForegroundColor));

        /// <summary>选中项背景色回主题默认。</summary>
        public void ClearSelectedItemBackgroundColor()
            => ClearColorSlot(ref _selectedItemBackgroundColor, nameof(SelectedItemBackgroundColor));

        /// <summary>下拉项悬停背景色回主题默认。</summary>
        public void ClearItemHoverBackgroundColor()
            => ClearColorSlot(ref _itemHoverBackgroundColor, nameof(ItemHoverBackgroundColor));

        /// <summary>下拉按钮悬停色回主题默认。</summary>
        public void ClearDropButtonHoverColor()
            => ClearColorSlot(ref _hoverDropColor, nameof(DropButtonHoverColor));
    }

    /// <summary>分组框的颜色还原。</summary>
    public partial class GroupBox
    {
        /// <summary>标题色回主题默认。</summary>
        public void ClearTitleColor() => ClearColorSlot(ref _titleColor, nameof(TitleColor));
    }

    /// <summary>进度条的颜色还原。</summary>
    public partial class HorizontalProgressBar
    {
        /// <summary>填充色回主题默认。</summary>
        public void ClearProgressBarColor()
            => ClearColorSlot(ref _progressBarColor, nameof(ProgressBarColor));
    }

    /// <summary>单行输入框的颜色还原。</summary>
    public partial class InputBox
    {
        /// <summary>前景色回主题默认。</summary>
        public void ClearForegroundColor() => ClearColorSlot(ref _foregroundColor, nameof(ForegroundColor));

        /// <summary>聚焦边框色回主题默认。</summary>
        public void ClearEnterColor() => ClearColorSlot(ref _enterColor, nameof(EnterColor));

        /// <summary>高亮线色回主题默认。</summary>
        public void ClearHightlightLineColor()
            => ClearColorSlot(ref _hightlightLineColor, nameof(HightlightLineColor));

        /// <summary>聚焦高亮线色回主题默认。</summary>
        public void ClearEnterHightlightLineColor()
            => ClearColorSlot(ref _enterHightlightLineColor, nameof(EnterHightlightLineColor));
    }

    /// <summary>标签的颜色还原。</summary>
    public partial class Label
    {
        /// <summary>前景色回主题默认。</summary>
        public void ClearForegroundColor() => ClearColorSlot(ref _foregroundColor, nameof(ForegroundColor));
    }

    /// <summary>列表框的颜色还原。</summary>
    public partial class ListBox
    {
        /// <summary>前景色回主题默认。</summary>
        public void ClearForegroundColor() => ClearColorSlot(ref _foregroundColor, nameof(ForegroundColor));

        /// <summary>选中前景色回主题默认。</summary>
        public void ClearSelectedForegroundColor()
            => ClearColorSlot(ref _selectedForegroundColor, nameof(SelectedForegroundColor));

        /// <summary>选中项背景色回主题默认。</summary>
        public void ClearSelectedItemBackgroundColor()
            => ClearColorSlot(ref _selectedItemBackgroundColor, nameof(SelectedItemBackgroundColor));

        /// <summary>悬停项背景色回主题默认。</summary>
        public void ClearHoverBackgroundColor()
            => ClearColorSlot(ref _hoverBackgroundColor, nameof(HoverBackgroundColor));

        /// <summary>选中标记色回主题默认。</summary>
        public void ClearSelectedMarkColor()
            => ClearColorSlot(ref _selectedMarkColor, nameof(SelectedMarkColor));
    }

    /// <summary>图片框的颜色还原（TintColor 默认是白色，没有主题回退）。</summary>
    public partial class PictureBox
    {
        /// <summary>着色回默认白色（原色）。</summary>
        public void ClearTintColor()
        {
            if (TintColor == Color.White) return;
            TintColor = Color.White;
        }
    }

    /// <summary>富文本框的颜色还原。</summary>
    public partial class RichTextBox
    {
        /// <summary>前景色回主题默认。</summary>
        public void ClearForegroundColor() => ClearColorSlot(ref _foregroundColor, nameof(ForegroundColor));

        /// <summary>聚焦边框色回主题默认。</summary>
        public void ClearBorderColorFocused()
            => ClearColorSlot(ref _borderColorFocused, nameof(BorderColorFocused));

        /// <summary>光标色回主题默认。</summary>
        public void ClearCaretColor() => ClearColorSlot(ref _caretColor, nameof(CaretColor));

        /// <summary>选区高亮色回主题默认。</summary>
        public void ClearSelectionBackgroundColor()
            => ClearColorSlot(ref _selectionBackgroundColor, nameof(SelectionBackgroundColor));

        /// <summary>未闭合标签底色回「自动补色」。</summary>
        public void ClearTagLiteralBackgroundColor() => TagLiteralBackgroundColor = null;

        /// <summary>未闭合标签文字色回「自动补色」。</summary>
        public void ClearTagLiteralTextColor() => TagLiteralTextColor = null;
    }

    /// <summary>选项页（TabPage）的颜色还原。</summary>
    public partial class TabPage
    {
        /// <summary>标签前景色回主题默认。</summary>
        public void ClearForegroundColor() => ClearColorSlot(ref _foregroundColor, nameof(ForegroundColor));

        /// <summary>选中标签背景色回主题默认。</summary>
        public void ClearSelectedBackgroundColor()
            => ClearColorSlot(ref _selectedBackgroundColor, nameof(SelectedBackgroundColor));

        /// <summary>选中标记色回主题默认。</summary>
        public void ClearSelectedMarkColor()
            => ClearColorSlot(ref _selectedMarkColor, nameof(SelectedMarkColor));

        /// <summary>选中标签前景色回主题默认。</summary>
        public void ClearSelectedForegroundColor()
            => ClearColorSlot(ref _selectedForegroundColor, nameof(SelectedForegroundColor));
    }

    /// <summary>多行文本域的颜色还原。</summary>
    public partial class TextArea
    {
        /// <summary>前景色回主题默认。</summary>
        public void ClearForegroundColor() => ClearColorSlot(ref _foregroundColor, nameof(ForegroundColor));
    }

    /// <summary>多行文本框的颜色还原。</summary>
    public partial class TextBox
    {
        /// <summary>前景色回主题默认。</summary>
        public void ClearForegroundColor() => ClearColorSlot(ref _foregroundColor, nameof(ForegroundColor));

        /// <summary>聚焦边框色回主题默认。</summary>
        public void ClearEnterColor() => ClearColorSlot(ref _enterColor, nameof(EnterColor));

        /// <summary>选中行背景色回主题默认。</summary>
        public void ClearSelectLineBackgroundColor()
            => ClearColorSlot(ref _selectLineBackgroundColor, nameof(SelectLineBackgroundColor));

        /// <summary>选中行边框色回主题默认。</summary>
        public void ClearSelectLineBorderColor()
            => ClearColorSlot(ref _selectLineBorderColor, nameof(SelectLineBorderColor));
    }

    /// <summary>提示层的颜色还原。</summary>
    public partial class ToolTip
    {
        /// <summary>文本色回主题默认。</summary>
        public void ClearForegroundColor() => ClearColorSlot(ref _foregroundColor, nameof(ForegroundColor));
    }

    /// <summary>滑条的颜色还原。</summary>
    public partial class TrackBar
    {
        /// <summary>轨道色回主题默认。</summary>
        public void ClearForegroundColor() => ClearColorSlot(ref _foregroundColor, nameof(ForegroundColor));

        /// <summary>滑块色回主题默认。</summary>
        public void ClearSliderColor() => ClearColorSlot(ref _sliderColor, nameof(SliderColor));
    }
}

namespace StoneEngine.GUI
{
    /// <summary>窗体（GameForm）的颜色还原（GameForm 在 StoneEngine.GUI，不在 .Controls）。</summary>
    public partial class GameForm
    {
        /// <summary>标题前景色回主题默认。</summary>
        public void ClearForegroundColor() => ClearColorSlot(ref _foregroundColor, nameof(ForegroundColor));

        /// <summary>标题栏背景色回主题默认。</summary>
        public void ClearTitleBackgroundColor()
            => ClearColorSlot(ref _titleBackgroundColor, nameof(TitleBackgroundColor));
    }
}
