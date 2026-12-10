using System.Xml.Serialization;
using Microsoft.Xna.Framework;

namespace StoneEngine.GUI
{
    /// <summary>
    /// UI 主题数据类：承载一套完整主题的全部颜色与布局常量。
    ///
    /// 用途：
    /// 1. 作为 <see cref="UITheme"/> 预设主题的实例载体（Dark / Light / MidnightBlue / WarmDark）。
    /// 2. 作为 XML 主题文件的序列化模型，用户可编辑 XML 自定义主题后一键应用。
    ///
    /// XML 格式示例：
    /// <code>
    /// &lt;?xml version="1.0" encoding="utf-8"?&gt;
    /// &lt;UITheme name="Dark" description="现代深色主题，冷调蓝灰底 + 蓝色强调"&gt;
    ///   &lt;SurfaceInput r="26" g="28" b="36" a="255" /&gt;
    ///   &lt;SurfaceWindow r="34" g="37" b="48" a="255" /&gt;
    ///   ...
    ///   &lt;BorderThickness&gt;1&lt;/BorderThickness&gt;
    /// &lt;/UITheme&gt;
    /// </code>
    /// 未出现在 XML 中的颜色保持类中定义的默认值（与 Dark 主题一致）。
    /// </summary>
    [XmlRoot("UITheme")]
    public class UIThemeData
    {
        // ── 元数据 ──

        /// <summary>主题名称（XML attribute；预设：Dark / Light / MidnightBlue / WarmDark）。</summary>
        [XmlAttribute("name")]
        public string Name { get; set; } = "Custom";

        /// <summary>主题描述（XML attribute，用于主题选择器展示）。</summary>
        [XmlAttribute("description")]
        public string Description { get; set; } = "";

        // ── 表面色（从深到浅：凹陷 → 窗体 → 默认 → 凸起 → 标题栏）──

        /// <summary>文本输入框背景（最深，凹陷感）。</summary>
        public ThemeColor SurfaceInput { get; set; } = new ThemeColor(26, 28, 36);

        /// <summary>窗体主体背景。</summary>
        public ThemeColor SurfaceWindow { get; set; } = new ThemeColor(34, 37, 48);

        /// <summary>默认控件背景（TabPage、ComboBox 等）。</summary>
        public ThemeColor Surface { get; set; } = new ThemeColor(38, 41, 52);

        /// <summary>凸起表面（Panel、Button、容器）。</summary>
        public ThemeColor SurfaceElevated { get; set; } = new ThemeColor(48, 51, 64);

        /// <summary>窗口标题栏背景。</summary>
        public ThemeColor TitleBar { get; set; } = new ThemeColor(52, 55, 70);

        // ── 边框 ──

        /// <summary>默认边框色。</summary>
        public ThemeColor Border { get; set; } = new ThemeColor(66, 70, 86);

        /// <summary>聚焦/悬停边框色（强调色）。</summary>
        public ThemeColor BorderFocused { get; set; } = new ThemeColor(86, 148, 247);

        // ── 文本 ──

        /// <summary>主要文本色。</summary>
        public ThemeColor Text { get; set; } = new ThemeColor(215, 218, 228);

        /// <summary>次要/提示文本色。</summary>
        public ThemeColor TextMuted { get; set; } = new ThemeColor(145, 150, 165);

        // ── 强调色 ──

        /// <summary>主强调色，用于选中标记、滑块、进度条、聚焦边框。</summary>
        public ThemeColor Accent { get; set; } = new ThemeColor(86, 148, 247);

        /// <summary>悬停态强调色（更亮）。</summary>
        public ThemeColor AccentHover { get; set; } = new ThemeColor(110, 165, 255);

        /// <summary>悬停/选中的微妙背景色（按钮悬停、列表选中行）。</summary>
        public ThemeColor AccentSubtle { get; set; } = new ThemeColor(56, 60, 76);

        /// <summary>更淡的选择背景色（文本框当前行高亮等）。</summary>
        public ThemeColor AccentMuted { get; set; } = new ThemeColor(46, 50, 64);

        // ── 语义色 ──

        /// <summary>危险/关闭按钮悬停色。</summary>
        public ThemeColor Danger { get; set; } = new ThemeColor(232, 93, 81);

        // ── 滚动条 ──

        /// <summary>滚动条轨道（背景）色。</summary>
        public ThemeColor ScrollTrack { get; set; } = new ThemeColor(32, 34, 44);

        /// <summary>滚动条滑块色。</summary>
        public ThemeColor ScrollThumb { get; set; } = new ThemeColor(88, 92, 106);

        /// <summary>滚动条滑块悬停色。</summary>
        public ThemeColor ScrollThumbHover { get; set; } = new ThemeColor(118, 122, 138);

        /// <summary>滚动条滑块拖拽色。</summary>
        public ThemeColor ScrollThumbDrag { get; set; } = new ThemeColor(86, 148, 247);

        // ── 布局常量 ──

        /// <summary>统一边框粗细（像素）。</summary>
        public int BorderThickness { get; set; } = 1;

        /// <summary>创建当前主题的深拷贝（防止预设主题实例被外部修改污染）。</summary>
        /// <returns>与当前主题等值的新实例。</returns>
        public UIThemeData Clone()
        {
            var copy = (UIThemeData)MemberwiseClone();
            // ThemeColor 是 class（引用类型），需逐个克隆
            copy.SurfaceInput = new ThemeColor(SurfaceInput);
            copy.SurfaceWindow = new ThemeColor(SurfaceWindow);
            copy.Surface = new ThemeColor(Surface);
            copy.SurfaceElevated = new ThemeColor(SurfaceElevated);
            copy.TitleBar = new ThemeColor(TitleBar);
            copy.Border = new ThemeColor(Border);
            copy.BorderFocused = new ThemeColor(BorderFocused);
            copy.Text = new ThemeColor(Text);
            copy.TextMuted = new ThemeColor(TextMuted);
            copy.Accent = new ThemeColor(Accent);
            copy.AccentHover = new ThemeColor(AccentHover);
            copy.AccentSubtle = new ThemeColor(AccentSubtle);
            copy.AccentMuted = new ThemeColor(AccentMuted);
            copy.Danger = new ThemeColor(Danger);
            copy.ScrollTrack = new ThemeColor(ScrollTrack);
            copy.ScrollThumb = new ThemeColor(ScrollThumb);
            copy.ScrollThumbHover = new ThemeColor(ScrollThumbHover);
            copy.ScrollThumbDrag = new ThemeColor(ScrollThumbDrag);
            return copy;
        }

        public override string ToString() => $"UITheme[{Name}]";
    }
}
