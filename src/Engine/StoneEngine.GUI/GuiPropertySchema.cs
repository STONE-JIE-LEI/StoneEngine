using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.GUI.Controls;
using StoneEngine.Rendering;

namespace StoneEngine.GUI
{
    /// <summary>控件专属属性的取值类型（决定编辑器画什么控件、怎么解析）。</summary>
    public enum GuiPropertyKind
    {
        /// <summary>布尔（Checkbox）。</summary>
        Bool,
        /// <summary>整数（DragInt）。</summary>
        Int,
        /// <summary>浮点（DragFloat）。</summary>
        Float,
        /// <summary>单行文本。</summary>
        Text,
        /// <summary>颜色 <c>#RRGGBB</c> / <c>#RRGGBBAA</c>。</summary>
        Color,
        /// <summary>枚举（下拉，候选取 <see cref="GuiPropertyDef.Options"/>）。</summary>
        Enum,
        /// <summary>资源名（纹理等，经 <see cref="GuiTextureResolver"/> 解析）。</summary>
        Asset,
        /// <summary>组合控件名（.comc 资产名；由 GuiTreeBuilder 解析，schema 只负责存值/UI）。</summary>
        Template,
        /// <summary>多行文本（列表项：每行一项）。</summary>
        MultiLine,
    }

    /// <summary>把 <c>.gui</c> 里的资源名解析为运行时纹理（由 UIDesktop 提供，编辑器可为 null）。</summary>
    public delegate Texture2D? GuiTextureResolver(string assetName);

    /// <summary>
    /// 一条类型专属属性描述。
    /// <para>
    /// ★ 设计意图：**保存/加载/UI 三处共用同一张描述表**，不要在面板里继续堆 <c>if (type == "Button")</c>。
    /// 取值统一存在 <see cref="GuiNodeData.Properties"/>（键 = <see cref="Key"/>，值 = 不变文化字符串），
    /// 空/缺键 = 未设置（用控件/主题默认值，绝不把默认值写进资产）。
    /// </para>
    /// </summary>
    public sealed class GuiPropertyDef
    {
        /// <summary>属性键（资产 JSON 里的键名）。</summary>
        public string Key { get; }

        /// <summary>中文标签（编辑器显示）。</summary>
        public string Label { get; }

        /// <summary>取值类型。</summary>
        public GuiPropertyKind Kind { get; }

        /// <summary>默认值（仅用于 UI 显示与缺键回退，不写入资产）。</summary>
        public string DefaultValue { get; }

        /// <summary>枚举候选（仅 <see cref="GuiPropertyKind.Enum"/>）。</summary>
        public IReadOnlyList<string> Options { get; }

        /// <summary>数值下限（仅 Int/Float，0/0 = 不限）。</summary>
        public float Min { get; }

        /// <summary>数值上限（仅 Int/Float）。</summary>
        public float Max { get; }

        /// <summary>写进运行时控件的动作（第三参数是纹理解析器，可空）。</summary>
        public Action<Control, string, GuiTextureResolver?> Apply { get; }

        /// <summary>读取运行时控件的当前颜色（编辑器显示“默认=主题色”与切换时的起始色，可空）。</summary>
        public Func<Control, Color>? ReadColor { get; }

        /// <summary>
        /// 像素型属性（边框/内边距/间距/基准字号）：组合控件实例缩放时按等比比例同步缩放。
        /// <para>★ 只对「像素长度」语义的键开启；布尔/枚举/颜色/资源一律 false。
        /// 缩放发生在构建期克隆烘焙里（<c>GuiTreeBuilder.BakeCompositeClone</c>），不写回资产。</para>
        /// </summary>
        public bool ScalesWithDesign { get; }

        /// <summary>
        /// 取值等于 <see cref="DefaultValue"/> 时不写入资产（删除键 = 回到控件/主题默认）。
        /// <para>用于「默认值不该进资产」的枚举，如组合实例的 <c>scalePolicy</c>。</para>
        /// </summary>
        public bool OmitWhenDefault { get; }

        /// <summary>
        /// 「清空 = 还原」动作（可空）：颜色这类槽位为 <c>null</c> 才算跟随主题，
        /// 只删资产键不足以让**活控件**回到主题色 ⇒ 由这里提供显式还原入口。
        /// </summary>
        public Action<Control>? Reset { get; }

        /// <summary>
        /// 该类型**不可写**：控件不按此属性绘制/只读 override（如 <c>CheckBox.BorderStyle</c>）。
        /// <para>编辑器显示只读说明，<see cref="SetValueAndApply"/> 直接返回**且不写资产** ——
        /// 避免「改了没反应，资产里还留一个永远不生效的键」。</para>
        /// </summary>
        public bool NotWritable { get; }

        /// <summary>属性分组标题（空 = 不分组；编辑器在组变化处画一行小标题）。</summary>
        public string Group { get; }

        /// <summary>条件显示：依赖的属性键（空 = 始终显示）。</summary>
        public string VisibleWhenKey { get; }

        /// <summary>条件显示：依赖属性的目标值（OrdinalIgnoreCase）。</summary>
        public string VisibleWhenValue { get; }

        /// <summary>创建属性描述。</summary>
        public GuiPropertyDef(string key, string label, GuiPropertyKind kind, string defaultValue = "",
            IReadOnlyList<string>? options = null, float min = 0f, float max = 0f,
            Action<Control, string, GuiTextureResolver?>? apply = null,
            Func<Control, Color>? readColor = null, bool scalesWithDesign = false,
            bool omitWhenDefault = false,
            Action<Control>? reset = null, bool notWritable = false, string group = "",
            string visibleWhenKey = "", string visibleWhenValue = "")
        {
            Key = key;
            Label = label;
            Kind = kind;
            DefaultValue = defaultValue;
            Options = options ?? Array.Empty<string>();
            Min = min;
            Max = max;
            Apply = apply ?? ((_, _, _) => { });
            ReadColor = readColor;
            ScalesWithDesign = scalesWithDesign;
            OmitWhenDefault = omitWhenDefault;
            Reset = reset;
            NotWritable = notWritable;
            Group = group;
            VisibleWhenKey = visibleWhenKey;
            VisibleWhenValue = visibleWhenValue;
        }

        /// <summary>复制一份并替换 <see cref="Reset"/>（按类型补「清空 = 还原」动作用）。</summary>
        internal GuiPropertyDef(GuiPropertyDef source, Action<Control> reset)
            : this(source.Key, source.Label, source.Kind, source.DefaultValue, source.Options,
                source.Min, source.Max, source.Apply, source.ReadColor, source.ScalesWithDesign,
                source.OmitWhenDefault, reset, source.NotWritable, source.Group)
        {
        }
    }

    /// <summary>
    /// 控件白名单 + 类型专属属性 schema（<c>.gui</c> 资产 v2）。
    /// <para>未列出的类型没有专属属性（只用 <see cref="GuiNodeData"/> 的公共字段）。</para>
    /// </summary>
    public static class GuiPropertySchema
    {
        private static readonly Dictionary<string, GuiPropertyDef[]> Table =
            new(StringComparer.OrdinalIgnoreCase);

        private static readonly GuiPropertyDef[] Empty = Array.Empty<GuiPropertyDef>();

        /// <summary>可编辑属性的全部控件类型（= SupportedTypes ∪ {TabPage}；TabPage 不在白名单但派生自 Panel）。</summary>
        private static readonly string[] KnownTypes =
        {
            "Panel", "GroupBox", "Button", "Label", "CheckBox", "TextBox", "InputBox", "TextArea",
            "NumericUpDown", "TrackBar", "ComboBox", "ListBox", "PictureBox", "HorizontalProgressBar",
            "TabControl", "TabPage", "RichTextBox", "ToolTip", "GameForm", "Composite",
        };

        /// <summary>Panel 派生类型：共享 <c>autoScroll</c>（各自默认值不同）。</summary>
        private static readonly string[] PanelDerived =
            { "Panel", "GroupBox", "TabPage", "GameForm", "Composite" };

        /// <summary>合并后的属性表（通用 → 共享 → 类型专属）；<see cref="For"/> 是唯一出口。</summary>
        private static readonly Dictionary<string, GuiPropertyDef[]> Merged =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 各类型 <c>BorderStyle</c> 的**构造期真实默认值**。
        /// ★ 必须按类型给，不能用一个 def 统一：<see cref="SetValueAndApply"/> 清空时写的是
        /// <c>def.DefaultValue</c>，统一成 "None" 会让 Button/GameForm 等（构造期 Normal）回错值。
        /// </summary>
        private static readonly HashSet<string> BorderStyleNormalByDefault = new(StringComparer.OrdinalIgnoreCase)
        {
            "Button", "TextBox", "TextArea", "TrackBar", "HorizontalProgressBar", "PictureBox",
            "TabControl", "TabPage", "GameForm", "ListBox", "GroupBox", "RichTextBox",
        };

        /// <summary>
        /// 不按 <c>BorderStyle</c> 绘制 / 只读 override 的类型 ⇒ 标 <c>NotWritable</c>（UI 只读、不写资产）。
        /// <list type="bullet">
        /// <item>CheckBox：<c>BorderStyle</c> 是只读 override 恒 None；</item>
        /// <item>Label：纯文本渲染，不画边框；</item>
        /// <item>ToolTip：边框无条件绘制，不受该字段控制；</item>
        /// <item>InputBox：高亮线/圆角矩形自绘，不判 BorderStyle；</item>
        /// <item>NumericUpDown：无自绘边框（内部 TextBox 承载）。</item>
        /// </list>
        /// </summary>
        /// <summary>
        /// 各类型 <c>DefaultCursor</c> 的构造期真实默认值（Button=Hand、文本类=IBeam，其余 Arrow）。
        /// ★ 同 <see cref="BorderStyleNormalByDefault"/>：不能用一个 def 统一，否则默认值检查与「清空」都会写错。
        /// </summary>
        private static readonly Dictionary<string, string> CursorByDefault = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Button"] = "Hand",
            ["TextBox"] = "IBeam",
            ["InputBox"] = "IBeam",
            ["RichTextBox"] = "IBeam",
        };

        private static readonly HashSet<string> BorderStyleUnwritable = new(StringComparer.OrdinalIgnoreCase)
        {
            "CheckBox", "Label", "ToolTip", "InputBox", "NumericUpDown",
        };

        static GuiPropertySchema()
        {
            // autoScroll 由 Shared 层统一提供（Panel 派生 5 型都能改），这里不再重复定义。
            Table["Panel"] = Array.Empty<GuiPropertyDef>();

            Table["GroupBox"] = new[]
            {
                ColorDef("titleColor", "标题颜色", (c, v) => { if (c is GroupBox g) g.TitleColor = v; },
                    c => c is GroupBox g ? g.TitleColor : Color.White),
            };

            Table["Button"] = new[]
            {
                ColorDef("foreground", "前景色", (c, v) => { if (c is Button b) b.ForegroundColor = v; },
                    c => c is Button b ? b.ForegroundColor : Color.White),
                ColorDef("hoverBackground", "悬停背景色", (c, v) => { if (c is Button b) b.MouseHoverBackgroundColor = v; },
                    c => c is Button b ? b.MouseHoverBackgroundColor : Color.White),
                ColorDef("hoverForeground", "悬停前景色", (c, v) => { if (c is Button b) b.MouseHoverForegroundColor = v; },
                    c => c is Button b ? b.MouseHoverForegroundColor : Color.White),
                IntDef("borderThickness", "边框粗细", 0, 16,
                    (c, v) => { if (c is Button b) b.BorderThickness = v; }, defaultValue: 1,
                    scalesWithDesign: true),
                // ★ Button 构造函数把 TextAlign 设为 Center —— 表里的默认值必须跟着它，
                //   否则属性框会显示 Left（假值），让人以为当前是左对齐。
                EnumDef("textAlign", "文本对齐", nameof(TextAlign.Center), (c, v) =>
                {
                    if (c is Button b && TryEnum(v, out TextAlign align)) b.TextAlign = align;
                }, nameof(TextAlign.Left), nameof(TextAlign.Center), nameof(TextAlign.Right)),
            };

            Table["CheckBox"] = new[]
            {
                BoolDef("checked", "初始勾选", (c, v) => { if (c is CheckBox cb) cb.Checked = v; }),
                ColorDef("foreground", "前景色", (c, v) => { if (c is CheckBox cb) cb.ForegroundColor = v; },
                    c => c is CheckBox cb ? cb.ForegroundColor : Color.White),
                ColorDef("checkColor", "勾选标记色", (c, v) => { if (c is CheckBox cb) cb.CheckEnableColor = v; },
                    c => c is CheckBox cb ? cb.CheckEnableColor : Color.White),
                ColorDef("checkBoundsColor", "勾选填充色", (c, v) => { if (c is CheckBox cb) cb.CheckBoundsColor = v; },
                    c => c is CheckBox cb ? cb.CheckBoundsColor : Color.White),
            };

            Table["Label"] = new[]
            {
                ColorDef("foreground", "前景色", (c, v) => { if (c is Label l) l.ForegroundColor = v; },
                    c => c is Label l ? l.ForegroundColor : Color.White),
            };

            Table["TextBox"] = new[]
            {
                ColorDef("foreground", "前景色", (c, v) => { if (c is TextBox t) t.ForegroundColor = v; },
                    c => c is TextBox t ? t.ForegroundColor : Color.White),
                ColorDef("enterColor", "聚焦边框色", (c, v) => { if (c is TextBox t) t.EnterColor = v; },
                    c => c is TextBox t ? t.EnterColor : Color.White),
                ColorDef("selectLineBackground", "选中行背景色",
                    (c, v) => { if (c is TextBox t) t.SelectLineBackgroundColor = v; },
                    c => c is TextBox t ? t.SelectLineBackgroundColor : Color.White),
                ColorDef("selectLineBorder", "选中行边框色",
                    (c, v) => { if (c is TextBox t) t.SelectLineBorderColor = v; },
                    c => c is TextBox t ? t.SelectLineBorderColor : Color.White),
                BoolDef("readOnly", "只读", (c, v) => { if (c is TextBox t) t.IsReadOnly = v; }),
                IntDef("maxLength", "最大字符数", 1, 32767,
                    (c, v) => { if (c is TextBox t) t.MaximumLength = v; }, defaultValue: 32767),
            };

            Table["InputBox"] = new[]
            {
                ColorDef("foreground", "前景色", (c, v) => { if (c is InputBox t) t.ForegroundColor = v; },
                    c => c is InputBox t ? t.ForegroundColor : Color.White),
                ColorDef("enterColor", "聚焦边框色", (c, v) => { if (c is InputBox t) t.EnterColor = v; },
                    c => c is InputBox t ? t.EnterColor : Color.White),
                ColorDef("highlightLineColor", "高亮线色",
                    (c, v) => { if (c is InputBox t) t.HightlightLineColor = v; },
                    c => c is InputBox t ? t.HightlightLineColor : Color.White),
                ColorDef("enterHighlightLineColor", "聚焦高亮线色",
                    (c, v) => { if (c is InputBox t) t.EnterHightlightLineColor = v; },
                    c => c is InputBox t ? t.EnterHightlightLineColor : Color.White),
                BoolDef("readOnly", "只读", (c, v) => { if (c is InputBox t) t.IsReadOnly = v; }),
                IntDef("maxLength", "最大字符数", 1, 32767,
                    (c, v) => { if (c is InputBox t) t.MaximumLength = v; }, defaultValue: 16),
                BoolDef("highlightLine", "高亮横线", (c, v) => { if (c is InputBox t) t.IsVisibleHighlightLine = v; }),
                EnumDef("textAlign", "文本对齐", nameof(TextAlign.Left), (c, v) =>
                {
                    if (c is InputBox t && TryEnum(v, out TextAlign align)) t.TextAlign = align;
                }, nameof(TextAlign.Left), nameof(TextAlign.Center), nameof(TextAlign.Right)),
            };

            Table["TextArea"] = new[]
            {
                ColorDef("foreground", "前景色", (c, v) => { if (c is TextArea t) t.ForegroundColor = v; },
                    c => c is TextArea t ? t.ForegroundColor : Color.White),
                EnumDef("textAlign", "文本对齐", nameof(TextAlign.Left), (c, v) =>
                {
                    if (c is TextArea t && TryEnum(v, out TextAlign align)) t.TextAlign = align;
                }, nameof(TextAlign.Left), nameof(TextAlign.Center), nameof(TextAlign.Right)),
            };

            Table["NumericUpDown"] = new[]
            {
                FloatDef("minimum", "最小值", (c, v) => { if (c is NumericUpDown n) n.Minimum = (decimal)v; }),
                FloatDef("maximum", "最大值", (c, v) => { if (c is NumericUpDown n) n.Maximum = (decimal)v; },
                    defaultValue: 100f),
                IntDef("decimalPlaces", "小数位", 0, 8, (c, v) => { if (c is NumericUpDown n) n.DecimalPlaces = v; }),
                FloatDef("increment", "步进", (c, v) => { if (c is NumericUpDown n) n.Increment = (decimal)v; },
                    defaultValue: 1f),
                FloatDef("value", "初始值", (c, v) => { if (c is NumericUpDown n) n.Value = (decimal)v; }),
            };

            Table["TrackBar"] = new[]
            {
                IntDef("maximum", "最大值", 0, 1000000,
                    (c, v) => { if (c is TrackBar t) t.Maximum = v; }, defaultValue: 100),
                IntDef("minimum", "最小值", 0, 1000000,
                    (c, v) => { if (c is TrackBar t) t.Minimum = v; }),
                IntDef("tickFrequency", "刻度步长（0=平滑）", 0, 100000,
                    (c, v) => { if (c is TrackBar t) t.TickFrequency = v; }, defaultValue: 1),
                IntDef("value", "初始值", 0, 1000000,
                    (c, v) => { if (c is TrackBar t) t.Value = v; }),
                EnumDef("orientation", "方向", nameof(TabOrientation.Horizontal), (c, v) =>
                {
                    if (c is TrackBar t && TryEnum(v, out TabOrientation orientation)) t.Orientation = orientation;
                }, nameof(TabOrientation.Horizontal), nameof(TabOrientation.Vertical)),
                ColorDef("foreground", "轨道颜色", (c, v) => { if (c is TrackBar t) t.ForegroundColor = v; },
                    c => c is TrackBar t ? t.ForegroundColor : Color.White),
                ColorDef("sliderColor", "滑块颜色", (c, v) => { if (c is TrackBar t) t.SliderColor = v; },
                    c => c is TrackBar t ? t.SliderColor : Color.White),
            };

            Table["HorizontalProgressBar"] = new[]
            {
                FloatDef("maxValue", "最大值", (c, v) => { if (c is HorizontalProgressBar p) p.MaxValue = v; }),
                FloatDef("value", "当前值", (c, v) => { if (c is HorizontalProgressBar p) p.Value = v; }),
                ColorDef("progressColor", "填充颜色",
                    (c, v) => { if (c is HorizontalProgressBar p) p.ProgressBarColor = v; },
                    c => c is HorizontalProgressBar p ? p.ProgressBarColor : Color.White),
                IntDef("spacing", "内边距", 0, 64,
                    (c, v) => { if (c is HorizontalProgressBar p) p.Spacing = v; }, defaultValue: 5,
                    scalesWithDesign: true),
                IntDef("borderThickness", "边框粗细", 0, 16,
                    (c, v) => { if (c is HorizontalProgressBar p) p.BorderThickness = v; }, defaultValue: 1,
                    scalesWithDesign: true),
            };

            Table["ToolTip"] = new[]
            {
                EnumDef("displayMode", "显示层级", nameof(ToolTipDisplayMode.TopMost), (c, v) =>
                {
                    if (c is ToolTip t && TryEnum(v, out ToolTipDisplayMode mode)) t.DisplayMode = mode;
                }, nameof(ToolTipDisplayMode.TopMost), nameof(ToolTipDisplayMode.OwnerContainerTop)),
                FloatDef("initialDelay", "首次延迟（ms）",
                    (c, v) => { if (c is ToolTip t) t.InitialDelay = TimeSpan.FromMilliseconds(Math.Max(0f, v)); },
                    defaultValue: 500f),
                FloatDef("reshowDelay", "切换延迟（ms）",
                    (c, v) => { if (c is ToolTip t) t.ReshowDelay = TimeSpan.FromMilliseconds(Math.Max(0f, v)); },
                    defaultValue: 120f),
                FloatDef("autoPopDelay", "显示时长（ms）",
                    (c, v) => { if (c is ToolTip t) t.AutoPopDelay = TimeSpan.FromMilliseconds(Math.Max(0f, v)); },
                    defaultValue: 5000f),
                FloatDef("maxWidth", "最大宽度", (c, v) => { if (c is ToolTip t) t.MaxWidth = Math.Max(40f, v); },
                    defaultValue: 420f),
                BoolDef("bubbleUp", "向祖先冒泡", (c, v) => { if (c is ToolTip t) t.BubbleUp = v; },
                    defaultValue: true),
                BoolDef("followCursor", "跟随光标", (c, v) => { if (c is ToolTip t) t.FollowCursor = v; }),
                IntDef("cursorOffsetX", "光标偏移 X", -512, 512,
                    (c, v) => { if (c is ToolTip t) t.CursorOffset = new Point(v, t.CursorOffset.Y); },
                    defaultValue: 18),
                IntDef("cursorOffsetY", "光标偏移 Y", -512, 512,
                    (c, v) => { if (c is ToolTip t) t.CursorOffset = new Point(t.CursorOffset.X, v); },
                    defaultValue: 20),
                ColorDef("foreground", "文本颜色", (c, v) => { if (c is ToolTip t) t.ForegroundColor = v; },
                    c => c is ToolTip t ? t.ForegroundColor : Color.White),
            };

            Table["ComboBox"] = new[]
            {
                MultiLineDef("items", "列表项（每行一项）", (c, v) =>
                {
                    if (c is not ComboBox cb) return;
                    cb.ClearItems();
                    foreach (string line in SplitLines(v)) cb.AddItem(line, null);
                }),
                IntDef("selectedIndex", "选中索引（-1=无）", -1, 4096,
                    (c, v) => { if (c is ComboBox cb) cb.SelectedIndex = v; }, defaultValue: -1),
                ColorDef("foreground", "前景色", (c, v) => { if (c is ComboBox cb) cb.ForegroundColor = v; },
                    c => c is ComboBox cb ? cb.ForegroundColor : Color.White),
                ColorDef("selectedItemBackground", "选中项背景色",
                    (c, v) => { if (c is ComboBox cb) cb.SelectedItemBackgroundColor = v; },
                    c => c is ComboBox cb ? cb.SelectedItemBackgroundColor : Color.White),
                ColorDef("itemHoverBackground", "悬停项背景色",
                    (c, v) => { if (c is ComboBox cb) cb.ItemHoverBackgroundColor = v; },
                    c => c is ComboBox cb ? cb.ItemHoverBackgroundColor : Color.White),
                ColorDef("dropButtonHover", "下拉按钮悬停色",
                    (c, v) => { if (c is ComboBox cb) cb.DropButtonHoverColor = v; },
                    c => c is ComboBox cb ? cb.DropButtonHoverColor : Color.White),
            };

            Table["ListBox"] = new[]
            {
                MultiLineDef("items", "列表项（每行一项）", (c, v) =>
                {
                    if (c is not ListBox lb) return;
                    lb.Clear();
                    foreach (string line in SplitLines(v)) lb.AddItem(line);
                }),
                IntDef("selectedIndex", "选中索引（-1=无）", -1, 4096,
                    (c, v) => { if (c is ListBox lb) lb.SelectedIndex = v; }, defaultValue: -1),
                EnumDef("selectionMode", "选择模式", nameof(ListBoxSelectionMode.Single), (c, v) =>
                {
                    if (c is ListBox lb && TryEnum(v, out ListBoxSelectionMode mode)) lb.SelectionMode = mode;
                }, nameof(ListBoxSelectionMode.Single), nameof(ListBoxSelectionMode.None)),
                ColorDef("foreground", "前景色", (c, v) => { if (c is ListBox lb) lb.ForegroundColor = v; },
                    c => c is ListBox lb ? lb.ForegroundColor : Color.White),
                ColorDef("selectedForeground", "选中前景色",
                    (c, v) => { if (c is ListBox lb) lb.SelectedForegroundColor = v; },
                    c => c is ListBox lb ? lb.SelectedForegroundColor : Color.White),
                ColorDef("selectedItemBackground", "选中项背景色",
                    (c, v) => { if (c is ListBox lb) lb.SelectedItemBackgroundColor = v; },
                    c => c is ListBox lb ? lb.SelectedItemBackgroundColor : Color.White),
                ColorDef("hoverBackground", "悬停项背景色",
                    (c, v) => { if (c is ListBox lb) lb.HoverBackgroundColor = v; },
                    c => c is ListBox lb ? lb.HoverBackgroundColor : Color.White),
                ColorDef("selectedMark", "选中标记色",
                    (c, v) => { if (c is ListBox lb) lb.SelectedMarkColor = v; },
                    c => c is ListBox lb ? lb.SelectedMarkColor : Color.White),
            };

            Table["PictureBox"] = new[]
            {
                AssetDef("image", "图片资产", (c, v, resolver) =>
                {
                    if (c is not PictureBox p || resolver == null) return;
                    Texture2D? texture = resolver(v);
                    if (texture != null) p.Image = texture;
                }),
                EnumDef("sizeMode", "缩放模式", nameof(PictureBoxSizeMode.Normal), (c, v) =>
                {
                    if (c is PictureBox p && TryEnum(v, out PictureBoxSizeMode mode)) p.SizeMode = mode;
                }, nameof(PictureBoxSizeMode.Normal), nameof(PictureBoxSizeMode.StretchImage),
                    nameof(PictureBoxSizeMode.Zoom), nameof(PictureBoxSizeMode.CenterImage),
                    nameof(PictureBoxSizeMode.AutoSize)),
                ColorDef("tint", "着色", (c, v) => { if (c is PictureBox p) p.TintColor = v; },
                    c => c is PictureBox p ? p.TintColor : Color.White),
                EnumDef("flip", "翻转", nameof(SpriteEffects.None), (c, v) =>
                {
                    if (c is PictureBox p && TryEnum(v, out SpriteEffects flip)) p.Flip = flip;
                }, nameof(SpriteEffects.None), nameof(SpriteEffects.FlipHorizontally),
                    nameof(SpriteEffects.FlipVertically)),
                IntDef("padding", "内边距", 0, 512,
                    (c, v) => { if (c is PictureBox p) p.Padding = v; }, scalesWithDesign: true),
                IntDef("borderThickness", "边框粗细", 0, 16,
                    (c, v) => { if (c is PictureBox p) p.BorderThickness = v; }, defaultValue: 1,
                    scalesWithDesign: true),
                // 精灵子区域（图集切片）：宽/高 <= 0 = 整张图（null）。
                IntDef("sourceX", "源区域 X", 0, 16384,
                    (c, v) => ApplySourceRect(c, x: v), defaultValue: 0),
                IntDef("sourceY", "源区域 Y", 0, 16384,
                    (c, v) => ApplySourceRect(c, y: v), defaultValue: 0),
                IntDef("sourceW", "源区域 宽（0=整张）", 0, 16384,
                    (c, v) => ApplySourceRect(c, w: v), defaultValue: 0),
                IntDef("sourceH", "源区域 高（0=整张）", 0, 16384,
                    (c, v) => ApplySourceRect(c, h: v), defaultValue: 0),
            };

            Table["TabControl"] = new[]
            {
                IntDef("selectedIndex", "选中页索引", -1, 64, (c, v) =>
                {
                    if (c is TabControl tc && v >= 0 && v < tc.TabPageCollection.Count()) tc.SelectedIndex = v;
                }, defaultValue: -1),
                BoolDef("pageBorder", "页边框", (c, v) => { if (c is TabControl tc) tc.PageBorder = v; }),
                EnumDef("orientation", "页条方向", nameof(TabOrientation.Horizontal), (c, v) =>
                {
                    if (c is TabControl tc && TryEnum(v, out TabOrientation orientation)) tc.Orientation = orientation;
                }, nameof(TabOrientation.Horizontal), nameof(TabOrientation.Vertical)),
                IntDef("maximumPageWidth", "页最大宽度", 32, 4096,
                    (c, v) => { if (c is TabControl tc) tc.MaximumPageWidth = v; }, defaultValue: 280),
            };

            Table["TabPage"] = new[]
            {
                ColorDef("foreground", "标签前景色", (c, v) => { if (c is TabPage p) p.ForegroundColor = v; },
                    c => c is TabPage p ? p.ForegroundColor : Color.White),
                ColorDef("selectedForeground", "选中标签前景色", (c, v) => { if (c is TabPage p) p.SelectedForegroundColor = v; },
                    c => c is TabPage p ? p.SelectedForegroundColor : Color.White),
                ColorDef("selectedBackground", "选中标签背景色", (c, v) => { if (c is TabPage p) p.SelectedBackgroundColor = v; },
                    c => c is TabPage p ? p.SelectedBackgroundColor : Color.White),
                ColorDef("selectedMark", "选中标记色", (c, v) => { if (c is TabPage p) p.SelectedMarkColor = v; },
                    c => c is TabPage p ? p.SelectedMarkColor : Color.White),
            };

            Table["RichTextBox"] = new[]
            {
                FloatDef("baseFontSize", "基准字号",
                    (c, v) => { if (c is RichTextBox r) r.BaseFontSize = Math.Max(1f, v); },
                    defaultValue: 16f, scalesWithDesign: true),
                FloatDef("padding", "内边距",
                    (c, v) => { if (c is RichTextBox r) r.Padding = Math.Max(0f, v); },
                    defaultValue: 6f, scalesWithDesign: true),
                BoolDef("readOnly", "只读", (c, v) => { if (c is RichTextBox r) r.IsReadOnly = v; }),
                EnumDef("textAlign", "文本对齐", nameof(TextAlign.Left), (c, v) =>
                {
                    if (c is RichTextBox r && TryEnum(v, out TextAlign align)) r.TextAlign = align;
                }, nameof(TextAlign.Left), nameof(TextAlign.Center), nameof(TextAlign.Right)),
                ColorDef("foreground", "前景色", (c, v) => { if (c is RichTextBox r) r.ForegroundColor = v; },
                    c => c is RichTextBox r ? r.ForegroundColor : Color.White),
                ColorDef("focusedBorder", "聚焦边框色",
                    (c, v) => { if (c is RichTextBox r) r.BorderColorFocused = v; },
                    c => c is RichTextBox r ? r.BorderColorFocused : Color.White),
                ColorDef("caretColor", "光标颜色",
                    (c, v) => { if (c is RichTextBox r) r.CaretColor = v; },
                    c => c is RichTextBox r ? r.CaretColor : Color.White),
                ColorDef("selectionBackground", "选区高亮色",
                    (c, v) => { if (c is RichTextBox r) r.SelectionBackgroundColor = v; },
                    c => c is RichTextBox r ? r.SelectionBackgroundColor : Color.White),
                ColorDef("tagLiteralBackground", "未闭合标签底色",
                    (c, v) => { if (c is RichTextBox r) r.TagLiteralBackgroundColor = v; },
                    c => c is RichTextBox r ? r.TagLiteralBackgroundColor ?? Color.White : Color.White),
                ColorDef("tagLiteralText", "未闭合标签文字色",
                    (c, v) => { if (c is RichTextBox r) r.TagLiteralTextColor = v; },
                    c => c is RichTextBox r ? r.TagLiteralTextColor ?? Color.White : Color.White),
                FloatDef("lineSpacing", "行距",
                    (c, v) => { if (c is RichTextBox r) r.LineSpacing = Math.Max(0.5f, v); },
                    defaultValue: 1.1f),
            };

            // 窗口控件（GameForm）：标题走公共「文本」字段（ITextControl），这里只放窗口行为开关。
            Table["GameForm"] = new[]
            {
                BoolDef("draggable", "可拖动标题栏", (c, v) => { if (c is GameForm f) f.IsDraggable = v; },
                    defaultValue: true),
                BoolDef("escapeClose", "ESC 关闭", (c, v) => { if (c is GameForm f) f.IsAllowUseEscapeKeyClose = v; },
                    defaultValue: true),
                ColorDef("titleForeground", "标题文字色",
                    (c, v) => { if (c is GameForm f) f.ForegroundColor = v; },
                    c => c is GameForm f ? f.ForegroundColor : Color.White),
                ColorDef("titleBackground", "标题栏背景色",
                    (c, v) => { if (c is GameForm f) f.TitleBackgroundColor = v; },
                    c => c is GameForm f ? f.TitleBackgroundColor : Color.White),
                EnumDef("textAlign", "标题对齐", nameof(TextAlign.Left), (c, v) =>
                {
                    if (c is GameForm f && TryEnum(v, out TextAlign align)) f.TextAlign = align;
                }, nameof(TextAlign.Left), nameof(TextAlign.Center), nameof(TextAlign.Right)),
            };

            // 组合控件实例：.comc 名由 GuiTreeBuilder 解析并展开；schema 只负责存值/显示。
            Table["Composite"] = new[]
            {
                new GuiPropertyDef(GuiComposite.TemplateProperty, "组合控件", GuiPropertyKind.Template,
                    string.Empty, null, 0f, 0f, (c, v, _) =>
                    {
                        if (c is GuiCompositeInstance instance) instance.TemplateName = v;
                    }),
                // 实例缩放策略：缺键 = Stretch（第二十轮行为）；Fit 保宽高比居中；None = 1:1 贴左上。
                // ★ OmitWhenDefault：选回 Stretch 时删键，默认值不落盘。
                new GuiPropertyDef(GuiComposite.ScalePolicyProperty, "实例缩放", GuiPropertyKind.Enum,
                    GuiComposite.DefaultScalePolicy, GuiComposite.ScalePolicies, 0f, 0f,
                    (c, v, _) =>
                    {
                        if (c is GuiCompositeInstance instance) instance.ScalePolicy = v;
                    },
                    readColor: null, omitWhenDefault: true),
                // 外观自持：Inherit（默认，跟随宿主） / Own（.comc 资产级 theme/font 在实例内生效）。
                new GuiPropertyDef(GuiComposite.AppearanceProperty, "外观", GuiPropertyKind.Enum,
                    GuiComposite.DefaultAppearance, GuiComposite.Appearances, 0f, 0f,
                    (c, v, _) =>
                    {
                        if (c is GuiCompositeInstance instance) instance.Appearance = v;
                    },
                    readColor: null, omitWhenDefault: true),
            };

            BuildMerged();
            // ★ 必须放在构造函数体末尾：LiveReaders 字段初始化器在构造函数体之前执行完毕。
            RegisterLiveReaders();
        }

        // ------------------------------------------------------------------
        // 分层：通用（所有控件）+ 共享（Panel 派生）+ 类型专属
        // ------------------------------------------------------------------

        /// <summary>通用层：所有控件都有的边框属性。</summary>
        private static GuiPropertyDef[] CommonDefs(string type) => new[]
        {
            new GuiPropertyDef("borderStyle", "边框样式", GuiPropertyKind.Enum,
                BorderStyleNormalByDefault.Contains(type) ? nameof(BorderStyle.Normal) : nameof(BorderStyle.None),
                new[] { nameof(BorderStyle.None), nameof(BorderStyle.Normal) }, 0f, 0f,
                (c, v, _) =>
                {
                    if (c != null && TryEnum(v, out BorderStyle style)) c.BorderStyle = style;
                },
                readColor: null, scalesWithDesign: false, omitWhenDefault: true,
                notWritable: BorderStyleUnwritable.Contains(type), group: "边框"),
            new GuiPropertyDef("borderColor", "边框颜色", GuiPropertyKind.Color, string.Empty, null, 0f, 0f,
                (c, v, _) =>
                {
                    if (c != null && GuiColors.TryParse(v, out Color color)) c.BorderColor = color;
                },
                readColor: c => c.BorderColor, scalesWithDesign: false, omitWhenDefault: false,
                reset: c => c.ClearBorderColor(), notWritable: false, group: "边框"),
            new GuiPropertyDef("appearanceEffect", "外观效果", GuiPropertyKind.Enum,
                nameof(GuiAppearanceEffectKind.None),
                new[] { nameof(GuiAppearanceEffectKind.None), nameof(GuiAppearanceEffectKind.RoundedCorners) },
                0f, 0f,
                (c, v, _) =>
                {
                    if (c == null) return;
                    c.AppearanceEffect.Kind = TryEnum(v, out GuiAppearanceEffectKind kind)
                        ? kind
                        : GuiAppearanceEffectKind.None;
                },
                readColor: null, scalesWithDesign: false, omitWhenDefault: true,
                reset: c => c.AppearanceEffect.Kind = GuiAppearanceEffectKind.None,
                notWritable: false, group: "外观效果"),
            new GuiPropertyDef("cornerRadius", "圆角半径", GuiPropertyKind.Int,
                "8", null, 0f, 256f,
                (c, v, _) => { if (c != null) c.CornerRadius = Math.Clamp(ParseInt(v), 0, 256); },
                readColor: null, scalesWithDesign: true, omitWhenDefault: false,
                reset: c => c.CornerRadius = 8, notWritable: false, group: "外观效果",
                visibleWhenKey: "appearanceEffect",
                visibleWhenValue: nameof(GuiAppearanceEffectKind.RoundedCorners)),
            new GuiPropertyDef("backgroundImage", "背景图片", GuiPropertyKind.Asset, string.Empty, null, 0f, 0f,
                (c, v, resolver) =>
                {
                    if (c == null) return;
                    // 空串 = 移除背景图；解析器为空（headless）时保持 null，不抛。
                    c.BackgroundImage = string.IsNullOrWhiteSpace(v) ? null : resolver?.Invoke(v);
                },
                readColor: null, scalesWithDesign: false, omitWhenDefault: false,
                reset: c => c.BackgroundImage = null, notWritable: false, group: "外观"),
            new GuiPropertyDef("backgroundLayout", "背景布局", GuiPropertyKind.Enum,
                nameof(BackgroundImageLayout.Stretch),
                Enum.GetNames<BackgroundImageLayout>(), 0f, 0f,
                (c, v, _) =>
                {
                    if (c != null && TryEnum(v, out BackgroundImageLayout layout)) c.BackgroundImageLayout = layout;
                },
                readColor: null, scalesWithDesign: false, omitWhenDefault: true,
                reset: null, notWritable: false, group: "外观"),
            // ★ 九宫格四边（仅「背景布局 = NineSlice」时可见）：源纹理像素，0 = 不启用（自动退化为拉伸）。
            //   四个独立整数而不是一个 "l,t,r,b" 字符串：窄栏里四个数字框比手写字符串可靠，
            //   也让「组合控件按设计等比缩放」的 ScalesWithDesign 能逐边生效。
            new GuiPropertyDef("backgroundBorderLeft", "九宫格左边", GuiPropertyKind.Int, "0", null, 0f, 512f,
                (c, v, _) => { if (c != null) c.BackgroundImageBorder = WithBorder(c.BackgroundImageBorder, ParseInt(v), null, null, null); },
                readColor: null, scalesWithDesign: true, omitWhenDefault: true,
                reset: null, notWritable: false, group: "外观",
                visibleWhenKey: "backgroundLayout", visibleWhenValue: nameof(BackgroundImageLayout.NineSlice)),
            new GuiPropertyDef("backgroundBorderTop", "九宫格上边", GuiPropertyKind.Int, "0", null, 0f, 512f,
                (c, v, _) => { if (c != null) c.BackgroundImageBorder = WithBorder(c.BackgroundImageBorder, null, ParseInt(v), null, null); },
                readColor: null, scalesWithDesign: true, omitWhenDefault: true,
                reset: null, notWritable: false, group: "外观",
                visibleWhenKey: "backgroundLayout", visibleWhenValue: nameof(BackgroundImageLayout.NineSlice)),
            new GuiPropertyDef("backgroundBorderRight", "九宫格右边", GuiPropertyKind.Int, "0", null, 0f, 512f,
                (c, v, _) => { if (c != null) c.BackgroundImageBorder = WithBorder(c.BackgroundImageBorder, null, null, ParseInt(v), null); },
                readColor: null, scalesWithDesign: true, omitWhenDefault: true,
                reset: null, notWritable: false, group: "外观",
                visibleWhenKey: "backgroundLayout", visibleWhenValue: nameof(BackgroundImageLayout.NineSlice)),
            new GuiPropertyDef("backgroundBorderBottom", "九宫格下边", GuiPropertyKind.Int, "0", null, 0f, 512f,
                (c, v, _) => { if (c != null) c.BackgroundImageBorder = WithBorder(c.BackgroundImageBorder, null, null, null, ParseInt(v)); },
                readColor: null, scalesWithDesign: true, omitWhenDefault: true,
                reset: null, notWritable: false, group: "外观",
                visibleWhenKey: "backgroundLayout", visibleWhenValue: nameof(BackgroundImageLayout.NineSlice)),
            new GuiPropertyDef("backgroundCenterMode", "九宫格中央", GuiPropertyKind.Enum,
                nameof(NineSliceCenterMode.Stretch), Enum.GetNames<NineSliceCenterMode>(), 0f, 0f,
                (c, v, _) =>
                {
                    if (c != null)
                        c.BackgroundImageCenterMode = TryEnum(v, out NineSliceCenterMode mode)
                            ? mode : NineSliceCenterMode.Stretch;
                },
                readColor: null, scalesWithDesign: false, omitWhenDefault: true,
                reset: null, notWritable: false, group: "外观",
                visibleWhenKey: "backgroundLayout", visibleWhenValue: nameof(BackgroundImageLayout.NineSlice)),
            new GuiPropertyDef("defaultCursor", "鼠标光标", GuiPropertyKind.Enum, CursorDefaultFor(type),
                GuiCursors.Names,
                0f, 0f,
                (c, v, _) =>
                {
                    if (c != null) c.DefaultCursor = GuiCursors.Resolve(v);
                },
                readColor: null, scalesWithDesign: false, omitWhenDefault: true,
                reset: null, notWritable: false, group: "外观"),
        };

        /// <summary>
        /// 写 PictureBox 的源区域：四个键各自只改一个分量，其余分量取当前值；
        /// 宽或高 &lt;= 0 时整体视为「整张图」（<c>null</c>）。
        /// </summary>
        private static void ApplySourceRect(Control? control, int? x = null, int? y = null,
            int? w = null, int? h = null)
        {
            if (control is not PictureBox box) return;
            Rectangle current = box.SourceRectangle ?? new Rectangle(0, 0, 0, 0);
            int nextX = x ?? current.X;
            int nextY = y ?? current.Y;
            int nextW = w ?? current.Width;
            int nextH = h ?? current.Height;
            // ★ 只设一边时，另一边用「图片原始尺寸」补齐（无图片则退化成同值）：
            //   否则先设宽时高还是 0，会被判成「整张图」而清空，宽永远设不上。
            // ★ 只在「**写入正数**」时补另一边；清空（写 0）必须能真正回到「整张图」。
            if ((w is > 0) || (h is > 0))
            {
                if (nextW <= 0) nextW = box.Image?.Width ?? (nextH > 0 ? nextH : 1);
                if (nextH <= 0) nextH = box.Image?.Height ?? nextW;
            }
            box.SourceRectangle = nextW <= 0 || nextH <= 0
                ? null
                : new Rectangle(nextX, nextY, nextW, nextH);
        }

        private static string CursorDefaultFor(string type)
            => CursorByDefault.TryGetValue(type, out string value) ? value : "Arrow";

        /// <summary>共享层：Panel 派生的滚动开关（默认值按类型：GroupBox/Composite 关，其余开）。</summary>
        private static GuiPropertyDef[] SharedDefs(string type)
        {
            if (Array.IndexOf(PanelDerived, type) < 0) return Array.Empty<GuiPropertyDef>();
            bool defaultOn = !string.Equals(type, "GroupBox", StringComparison.OrdinalIgnoreCase)
                             && !string.Equals(type, "Composite", StringComparison.OrdinalIgnoreCase);
            return new[]
            {
                new GuiPropertyDef("autoScroll", "自动滚动", GuiPropertyKind.Bool,
                    defaultOn ? "true" : "false", null, 0f, 0f,
                    (c, v, _) =>
                    {
                        if (c is Panel panel) panel.AutoScroll = ParseBool(v);
                    }),
            };
        }

        private static void BuildMerged()
        {
            foreach (string type in KnownTypes)
            {
                GuiPropertyDef[] specific = Table.TryGetValue(type, out GuiPropertyDef[] list)
                    ? list
                    : Array.Empty<GuiPropertyDef>();
                GuiPropertyDef[] common = CommonDefs(type);
                GuiPropertyDef[] shared = SharedDefs(type);
                var all = new GuiPropertyDef[common.Length + shared.Length + specific.Length];
                common.CopyTo(all, 0);
                shared.CopyTo(all, common.Length);
                specific.CopyTo(all, common.Length + shared.Length);
                // 颜色键：按 (类型, 键) 补「清空 = 还原」动作（表里是手写 ColorDef，不便逐个加 reset 参数）。
                for (int i = 0; i < all.Length; i++)
                {
                    GuiPropertyDef def = all[i];
                    if (def.Kind != GuiPropertyKind.Color || def.Reset != null) continue;
                    if (ColorResets.TryGetValue(LiveKey(type, def.Key), out Action<Control> reset))
                        all[i] = new GuiPropertyDef(def, reset);
                }
                Merged[type] = all;
            }
        }

        /// <summary>
        /// (类型, 颜色键) → 清空时的还原动作。★ 没有空槽位的键（如 <c>CheckBox.foreground</c> 直接写
        /// TextRenderable）不在此表 —— 由审计的豁免清单显式列出理由。
        /// </summary>
        private static readonly Dictionary<string, Action<Control>> ColorResets =
            new(StringComparer.OrdinalIgnoreCase)
            {
                [LiveKey("GroupBox", "titleColor")] = c => { if (c is GroupBox x) x.ClearTitleColor(); },
                [LiveKey("Button", "foreground")] = c => { if (c is Button x) x.ClearForegroundColor(); },
                [LiveKey("Button", "hoverBackground")] = c => { if (c is Button x) x.ClearMouseHoverBackgroundColor(); },
                [LiveKey("Button", "hoverForeground")] = c => { if (c is Button x) x.ClearMouseHoverForegroundColor(); },
                [LiveKey("CheckBox", "checkColor")] = c => { if (c is CheckBox x) x.ClearCheckEnableColor(); },
                [LiveKey("CheckBox", "checkBoundsColor")] = c => { if (c is CheckBox x) x.ClearCheckBoundsColor(); },
                [LiveKey("Label", "foreground")] = c => { if (c is Label x) x.ClearForegroundColor(); },
                [LiveKey("TextBox", "foreground")] = c => { if (c is TextBox x) x.ClearForegroundColor(); },
                [LiveKey("TextBox", "enterColor")] = c => { if (c is TextBox x) x.ClearEnterColor(); },
                [LiveKey("TextBox", "selectLineBackground")] =
                    c => { if (c is TextBox x) x.ClearSelectLineBackgroundColor(); },
                [LiveKey("TextBox", "selectLineBorder")] =
                    c => { if (c is TextBox x) x.ClearSelectLineBorderColor(); },
                [LiveKey("InputBox", "foreground")] = c => { if (c is InputBox x) x.ClearForegroundColor(); },
                [LiveKey("InputBox", "enterColor")] = c => { if (c is InputBox x) x.ClearEnterColor(); },
                [LiveKey("InputBox", "highlightLineColor")] =
                    c => { if (c is InputBox x) x.ClearHightlightLineColor(); },
                [LiveKey("InputBox", "enterHighlightLineColor")] =
                    c => { if (c is InputBox x) x.ClearEnterHightlightLineColor(); },
                [LiveKey("TextArea", "foreground")] = c => { if (c is TextArea x) x.ClearForegroundColor(); },
                [LiveKey("TrackBar", "foreground")] = c => { if (c is TrackBar x) x.ClearForegroundColor(); },
                [LiveKey("TrackBar", "sliderColor")] = c => { if (c is TrackBar x) x.ClearSliderColor(); },
                [LiveKey("HorizontalProgressBar", "progressColor")] =
                    c => { if (c is HorizontalProgressBar x) x.ClearProgressBarColor(); },
                [LiveKey("ToolTip", "foreground")] = c => { if (c is ToolTip x) x.ClearForegroundColor(); },
                [LiveKey("ComboBox", "foreground")] = c => { if (c is ComboBox x) x.ClearForegroundColor(); },
                [LiveKey("ComboBox", "selectedItemBackground")] =
                    c => { if (c is ComboBox x) x.ClearSelectedItemBackgroundColor(); },
                [LiveKey("ComboBox", "itemHoverBackground")] =
                    c => { if (c is ComboBox x) x.ClearItemHoverBackgroundColor(); },
                [LiveKey("ComboBox", "dropButtonHover")] =
                    c => { if (c is ComboBox x) x.ClearDropButtonHoverColor(); },
                [LiveKey("ListBox", "foreground")] = c => { if (c is ListBox x) x.ClearForegroundColor(); },
                [LiveKey("ListBox", "selectedForeground")] =
                    c => { if (c is ListBox x) x.ClearSelectedForegroundColor(); },
                [LiveKey("ListBox", "selectedItemBackground")] =
                    c => { if (c is ListBox x) x.ClearSelectedItemBackgroundColor(); },
                [LiveKey("ListBox", "hoverBackground")] =
                    c => { if (c is ListBox x) x.ClearHoverBackgroundColor(); },
                [LiveKey("ListBox", "selectedMark")] = c => { if (c is ListBox x) x.ClearSelectedMarkColor(); },
                [LiveKey("PictureBox", "tint")] = c => { if (c is PictureBox x) x.ClearTintColor(); },
                [LiveKey("TabPage", "foreground")] = c => { if (c is TabPage x) x.ClearForegroundColor(); },
                [LiveKey("TabPage", "selectedForeground")] =
                    c => { if (c is TabPage x) x.ClearSelectedForegroundColor(); },
                [LiveKey("TabPage", "selectedBackground")] =
                    c => { if (c is TabPage x) x.ClearSelectedBackgroundColor(); },
                [LiveKey("TabPage", "selectedMark")] = c => { if (c is TabPage x) x.ClearSelectedMarkColor(); },
                [LiveKey("RichTextBox", "foreground")] = c => { if (c is RichTextBox x) x.ClearForegroundColor(); },
                [LiveKey("RichTextBox", "focusedBorder")] = c => { if (c is RichTextBox x) x.ClearBorderColorFocused(); },
                [LiveKey("RichTextBox", "caretColor")] = c => { if (c is RichTextBox x) x.ClearCaretColor(); },
                [LiveKey("RichTextBox", "selectionBackground")] =
                    c => { if (c is RichTextBox x) x.ClearSelectionBackgroundColor(); },
                [LiveKey("RichTextBox", "tagLiteralBackground")] =
                    c => { if (c is RichTextBox x) x.ClearTagLiteralBackgroundColor(); },
                [LiveKey("RichTextBox", "tagLiteralText")] =
                    c => { if (c is RichTextBox x) x.ClearTagLiteralTextColor(); },
                [LiveKey("GameForm", "titleForeground")] = c => { if (c is GameForm x) x.ClearForegroundColor(); },
                [LiveKey("GameForm", "titleBackground")] =
                    c => { if (c is GameForm x) x.ClearTitleBackgroundColor(); },
            };

        /// <summary>
        /// 给新增的非颜色属性补「活控件读回器」。
        /// ★ 默认值审计只检查 <see cref="HasLiveReader"/> 的键 —— 漏注册等于这条键不被审计。
        /// </summary>
        private static void RegisterLiveReaders()
        {
            foreach (string type in KnownTypes)
            {
                LiveReaders[LiveKey(type, "borderStyle")] = c => FmtEnum(c.BorderStyle);
                LiveReaders[LiveKey(type, "backgroundLayout")] = c => FmtEnum(c.BackgroundImageLayout);
                LiveReaders[LiveKey(type, "backgroundBorderLeft")] = c => Fmt(c.BackgroundImageBorder.Left);
                LiveReaders[LiveKey(type, "backgroundBorderTop")] = c => Fmt(c.BackgroundImageBorder.Top);
                LiveReaders[LiveKey(type, "backgroundBorderRight")] = c => Fmt(c.BackgroundImageBorder.Right);
                LiveReaders[LiveKey(type, "backgroundBorderBottom")] = c => Fmt(c.BackgroundImageBorder.Bottom);
                LiveReaders[LiveKey(type, "backgroundCenterMode")] = c => FmtEnum(c.BackgroundImageCenterMode);
                LiveReaders[LiveKey(type, "defaultCursor")] = c => GuiCursors.NameOf(c.DefaultCursor);
            }
            foreach (string type in PanelDerived)
                LiveReaders[LiveKey(type, "autoScroll")] = c => c is Panel panel ? Fmt(panel.AutoScroll) : null;
        }

        /// <summary>取某控件类型可编辑的全部属性（通用 → 共享 → 类型专属）。</summary>
        public static IReadOnlyList<GuiPropertyDef> For(string? type)
            => type != null && Merged.TryGetValue(type, out GuiPropertyDef[] defs) ? defs : Empty;

        /// <summary>按 key 找属性描述。</summary>
        public static GuiPropertyDef? Find(string? type, string key)
        {
            foreach (GuiPropertyDef def in For(type))
            {
                if (string.Equals(def.Key, key, StringComparison.OrdinalIgnoreCase)) return def;
            }
            return null;
        }

        /// <summary>
        /// 读属性值（属性框显示用）：① 资产里的显式值 → ② **活控件当前真实值** → ③ 描述里的默认值。
        /// <para>★ 为什么要有第 ② 步：表里的 <see cref="GuiPropertyDef.DefaultValue"/> 是手写的，
        /// 一旦和控件构造函数里的初值漂移（如 <c>Button.TextAlign</c> 构造为 Center、表里写 Left），
        /// 属性框就会显示一个假的「默认值」，用户以为当前是 Left 而实际是 Center。
        /// 传 <paramref name="live"/> 时优先读控件，从根上消除这类漂移。</para>
        /// </summary>
        public static string GetValue(GuiNodeData node, GuiPropertyDef def, Control? live = null)
        {
            if (node.Properties != null && node.Properties.TryGetValue(def.Key, out string? value) && value != null)
                return value;
            if (live != null && LiveReaders.TryGetValue(LiveKey(node.Type, def.Key), out var reader))
            {
                string? current = reader(live);
                if (!string.IsNullOrEmpty(current)) return current!;
            }
            return def.DefaultValue;
        }

        /// <summary>写属性值；空值 = 清除（回退默认）。清空后把属性表置 null，避免资产里出现空对象。</summary>
        public static void SetValue(GuiNodeData node, GuiPropertyDef def, string? value)
        {
            // 默认值不写盘（OmitWhenDefault）：与「空/缺键 = 未设置」的资产约定一致。
            if (string.IsNullOrEmpty(value)
                || (def.OmitWhenDefault && string.Equals(value, def.DefaultValue,
                    StringComparison.OrdinalIgnoreCase)))
            {
                node.Properties?.Remove(def.Key);
                if (node.Properties != null && node.Properties.Count == 0) node.Properties = null;
                return;
            }
            node.Properties ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            node.Properties[def.Key] = value!;
        }

        /// <summary>
        /// 写入属性并**立即**把生效值写回活控件。
        /// <para>
        /// ★ 为什么不能只靠 <see cref="SetValue"/> + 预览 <c>ApplyAll</c>：<c>ApplyAll</c> 只遍历**存在**的键，
        /// 而「清空 = 未设置」会把键删掉 ⇒ 控件保留旧值（表现为「取消勾选没反应 / 勾选又弹回」）。
        /// 尤其对**默认值为 true 的布尔**（如 <c>Panel.AutoScroll</c>）：取消勾选必须显式写 false 才能生效。
        /// </para>
        /// </summary>
        /// <param name="node">节点。</param>
        /// <param name="def">属性描述。</param>
        /// <param name="value">要写入的值（空 = 回默认，键会从资产里删除）。</param>
        /// <param name="live">当前运行时控件（null = 只写资产）。</param>
        /// <param name="textures">纹理解析器（只有资源类属性用得到）。</param>
        public static void SetValueAndApply(GuiNodeData node, GuiPropertyDef def, string? value, Control? live,
            GuiTextureResolver? textures = null)
        {
            // 不可写属性：不落资产、不动控件（避免留下永远不生效的键）。
            if (def.NotWritable) return;
            SetValue(node, def, value);
            if (live == null) return;
            if (string.IsNullOrEmpty(value))
            {
                // 清空：优先走显式还原（颜色槽位需要把 null 写回控件），否则回落到 DefaultValue。
                if (def.Reset != null)
                {
                    def.Reset(live);
                    return;
                }
            }
            string effective = string.IsNullOrEmpty(value) ? def.DefaultValue : value!;
            if (string.IsNullOrEmpty(effective))
            {
                // ★ 默认值本身为空串（文本/多行/资源/模板）：清空也必须写回控件，
                //   否则「清空列表项 / 清空文本 / 移除图片」这些操作等于没执行（key 删了、控件保留旧内容）。
                if (def.Kind is GuiPropertyKind.Text or GuiPropertyKind.MultiLine
                    or GuiPropertyKind.Asset or GuiPropertyKind.Template)
                {
                    def.Apply(live, string.Empty, textures);
                }
                return;
            }
            def.Apply(live, effective, textures);
        }

        // ------------------------------------------------------------------
        // 活控件读回表：属性框在「资产里没写这个键」时显示控件当前真实值
        // ------------------------------------------------------------------

        private static string LiveKey(string type, string key) => type + "\u0001" + key;

        private static string Fmt(bool value) => value ? "true" : "false";

        private static string Fmt(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Fmt(float value) => FormatFloat(value);

        private static string Fmt(decimal value)
            => ((float)value).ToString("0.###", CultureInfo.InvariantCulture);

        private static string? FmtEnum<T>(T value) where T : struct, Enum => value.ToString();

        private static string? FmtMs(TimeSpan value) => FormatFloat((float)value.TotalMilliseconds);

        /// <summary>
        /// (控件类型, 属性键) → 从活控件读当前值的文本。★ 覆盖**所有**非颜色属性
        /// （颜色走 <see cref="GuiPropertyDef.ReadColor"/>，它本来就从控件读主题解析后的颜色）。
        /// </summary>
        private static readonly Dictionary<string, Func<Control, string?>> LiveReaders =
            new(StringComparer.OrdinalIgnoreCase)
            {
                [LiveKey("Panel", "autoScroll")] = c => c is Panel p ? Fmt(p.AutoScroll) : null,
                [LiveKey("GameForm", "draggable")] = c => c is GameForm f ? Fmt(f.IsDraggable) : null,
                [LiveKey("GameForm", "escapeClose")] = c => c is GameForm f ? Fmt(f.IsAllowUseEscapeKeyClose) : null,
                [LiveKey("Button", "borderThickness")] = c => c is Button b ? Fmt(b.BorderThickness) : null,
                [LiveKey("Button", "textAlign")] = c => c is Button b ? FmtEnum(b.TextAlign) : null,
                [LiveKey("CheckBox", "checked")] = c => c is CheckBox cb ? Fmt(cb.Checked) : null,
                [LiveKey("TextBox", "readOnly")] = c => c is TextBox t ? Fmt(t.IsReadOnly) : null,
                [LiveKey("TextBox", "maxLength")] = c => c is TextBox t ? Fmt(t.MaximumLength) : null,
                [LiveKey("InputBox", "readOnly")] = c => c is InputBox t ? Fmt(t.IsReadOnly) : null,
                [LiveKey("InputBox", "maxLength")] = c => c is InputBox t ? Fmt(t.MaximumLength) : null,
                [LiveKey("InputBox", "highlightLine")] = c => c is InputBox t ? Fmt(t.IsVisibleHighlightLine) : null,
                [LiveKey("InputBox", "textAlign")] = c => c is InputBox t ? FmtEnum(t.TextAlign) : null,
                [LiveKey("TextArea", "textAlign")] = c => c is TextArea t ? FmtEnum(t.TextAlign) : null,
                [LiveKey("NumericUpDown", "minimum")] = c => c is NumericUpDown n ? Fmt(n.Minimum) : null,
                [LiveKey("NumericUpDown", "maximum")] = c => c is NumericUpDown n ? Fmt(n.Maximum) : null,
                [LiveKey("NumericUpDown", "decimalPlaces")] = c => c is NumericUpDown n ? Fmt(n.DecimalPlaces) : null,
                [LiveKey("NumericUpDown", "increment")] = c => c is NumericUpDown n ? Fmt(n.Increment) : null,
                [LiveKey("NumericUpDown", "value")] = c => c is NumericUpDown n ? Fmt(n.Value) : null,
                [LiveKey("TrackBar", "maximum")] = c => c is TrackBar t ? Fmt(t.Maximum) : null,
                [LiveKey("TrackBar", "minimum")] = c => c is TrackBar t ? Fmt(t.Minimum) : null,
                [LiveKey("TrackBar", "tickFrequency")] = c => c is TrackBar t ? Fmt(t.TickFrequency) : null,
                [LiveKey("TrackBar", "value")] = c => c is TrackBar t ? Fmt(t.Value) : null,
                [LiveKey("TrackBar", "orientation")] = c => c is TrackBar t ? FmtEnum(t.Orientation) : null,
                [LiveKey("HorizontalProgressBar", "maxValue")] =
                    c => c is HorizontalProgressBar p ? Fmt(p.MaxValue) : null,
                [LiveKey("HorizontalProgressBar", "value")] =
                    c => c is HorizontalProgressBar p ? Fmt(p.Value) : null,
                [LiveKey("HorizontalProgressBar", "spacing")] =
                    c => c is HorizontalProgressBar p ? Fmt(p.Spacing) : null,
                [LiveKey("HorizontalProgressBar", "borderThickness")] =
                    c => c is HorizontalProgressBar p ? Fmt(p.BorderThickness) : null,
                [LiveKey("ToolTip", "displayMode")] = c => c is ToolTip t ? FmtEnum(t.DisplayMode) : null,
                [LiveKey("ToolTip", "initialDelay")] = c => c is ToolTip t ? FmtMs(t.InitialDelay) : null,
                [LiveKey("ToolTip", "reshowDelay")] = c => c is ToolTip t ? FmtMs(t.ReshowDelay) : null,
                [LiveKey("ToolTip", "autoPopDelay")] = c => c is ToolTip t ? FmtMs(t.AutoPopDelay) : null,
                [LiveKey("ToolTip", "maxWidth")] = c => c is ToolTip t ? Fmt(t.MaxWidth) : null,
                [LiveKey("ToolTip", "bubbleUp")] = c => c is ToolTip t ? Fmt(t.BubbleUp) : null,
                [LiveKey("ToolTip", "followCursor")] = c => c is ToolTip t ? Fmt(t.FollowCursor) : null,
                [LiveKey("ToolTip", "cursorOffsetX")] = c => c is ToolTip t ? Fmt(t.CursorOffset.X) : null,
                [LiveKey("ToolTip", "cursorOffsetY")] = c => c is ToolTip t ? Fmt(t.CursorOffset.Y) : null,
                [LiveKey("ComboBox", "selectedIndex")] = c => c is ComboBox b ? Fmt(b.SelectedIndex) : null,
                [LiveKey("ListBox", "selectedIndex")] = c => c is ListBox l ? Fmt(l.SelectedIndex) : null,
                [LiveKey("ListBox", "selectionMode")] = c => c is ListBox l ? FmtEnum(l.SelectionMode) : null,
                [LiveKey("PictureBox", "sizeMode")] = c => c is PictureBox p ? FmtEnum(p.SizeMode) : null,
                [LiveKey("PictureBox", "flip")] = c => c is PictureBox p ? FmtEnum(p.Flip) : null,
                [LiveKey("PictureBox", "padding")] = c => c is PictureBox p ? Fmt(p.Padding) : null,
                [LiveKey("PictureBox", "sourceX")] = c => c is PictureBox p ? Fmt(p.SourceRectangle?.X ?? 0) : null,
                [LiveKey("PictureBox", "sourceY")] = c => c is PictureBox p ? Fmt(p.SourceRectangle?.Y ?? 0) : null,
                [LiveKey("PictureBox", "sourceW")] = c => c is PictureBox p ? Fmt(p.SourceRectangle?.Width ?? 0) : null,
                [LiveKey("PictureBox", "sourceH")] = c => c is PictureBox p ? Fmt(p.SourceRectangle?.Height ?? 0) : null,
                [LiveKey("PictureBox", "borderThickness")] = c => c is PictureBox p ? Fmt(p.BorderThickness) : null,
                [LiveKey("TabControl", "selectedIndex")] = c => c is TabControl t ? Fmt(t.SelectedIndex) : null,
                [LiveKey("TabControl", "pageBorder")] = c => c is TabControl t ? Fmt(t.PageBorder) : null,
                [LiveKey("TabControl", "orientation")] = c => c is TabControl t ? FmtEnum(t.Orientation) : null,
                [LiveKey("TabControl", "maximumPageWidth")] =
                    c => c is TabControl t ? Fmt(t.MaximumPageWidth) : null,
                [LiveKey("RichTextBox", "baseFontSize")] = c => c is RichTextBox r ? Fmt(r.BaseFontSize) : null,
                [LiveKey("RichTextBox", "padding")] = c => c is RichTextBox r ? Fmt(r.Padding) : null,
                [LiveKey("RichTextBox", "readOnly")] = c => c is RichTextBox r ? Fmt(r.IsReadOnly) : null,
                [LiveKey("RichTextBox", "textAlign")] = c => c is RichTextBox r ? FmtEnum(r.TextAlign) : null,
                [LiveKey("RichTextBox", "lineSpacing")] = c => c is RichTextBox r ? Fmt(r.LineSpacing) : null,
                [LiveKey("GameForm", "textAlign")] = c => c is GameForm f ? FmtEnum(f.TextAlign) : null,
            };

        /// <summary>该 (类型, 属性键) 是否有活控件读回器（自检审计用）。</summary>
        public static bool HasLiveReader(string? type, string key)
            => type != null && LiveReaders.ContainsKey(LiveKey(type, key));

        /// <summary>把节点上已显式设置的专属属性全部应用到运行时控件。</summary>
        public static void ApplyAll(Control control, GuiNodeData data, GuiTextureResolver? textureResolver = null)
        {
            if (control == null || data?.Properties == null) return;
            foreach (GuiPropertyDef def in For(data.Type))
            {
                if (!data.Properties.TryGetValue(def.Key, out string? value) || string.IsNullOrEmpty(value)) continue;
                // 该键被数据绑定接管：资产值让位（否则每次 Apply 都会把绑定值冲掉）。
                if (GuiBindings.IsTargetBound(data, def.Key)
                    || TwoWayDataBindingEngine.IsTargetBound(data, def.Key)) continue;
                try
                {
                    def.Apply(control, value!, textureResolver);
                }
                catch (Exception)
                {
                    // 单个属性应用失败不能让整棵树构建失败（坏值按未设置处理）。
                }
            }
        }

        /// <summary>该节点是否有任何显式设置的专属属性（编辑器折叠区标题用）。</summary>
        public static int CountSet(GuiNodeData node)
            => node.Properties?.Count ?? 0;

        private static GuiPropertyDef BoolDef(string key, string label, Action<Control, bool> apply,
            bool defaultValue = false)
            => new(key, label, GuiPropertyKind.Bool, defaultValue ? "true" : "false", null, 0f, 0f,
                (c, v, _) => apply(c, ParseBool(v)));

        private static GuiPropertyDef IntDef(string key, string label, int min, int max,
            Action<Control, int> apply, int defaultValue = 0, bool scalesWithDesign = false)
            => new(key, label, GuiPropertyKind.Int, FormatInt(defaultValue), null, min, max,
                (c, v, _) => apply(c, ParseInt(v)), readColor: null, scalesWithDesign: scalesWithDesign);

        private static GuiPropertyDef FloatDef(string key, string label, Action<Control, float> apply,
            float defaultValue = 0f, bool scalesWithDesign = false)
            => new(key, label, GuiPropertyKind.Float, FormatFloat(defaultValue), null, 0f, 0f,
                (c, v, _) => apply(c, ParseFloat(v)), readColor: null, scalesWithDesign: scalesWithDesign);

        private static GuiPropertyDef ColorDef(string key, string label, Action<Control, Color> apply,
            Func<Control, Color>? read = null)
            => new(key, label, GuiPropertyKind.Color, string.Empty, null, 0f, 0f,
                (c, v, _) => { if (GuiColors.TryParse(v, out Color color)) apply(c, color); }, read);

        private static GuiPropertyDef EnumDef(string key, string label, string defaultValue,
            Action<Control, string> apply, params string[] options)
            => new(key, label, GuiPropertyKind.Enum, defaultValue, options, 0f, 0f,
                (c, v, _) => apply(c, v));

        private static GuiPropertyDef AssetDef(string key, string label, Action<Control, string, GuiTextureResolver?> apply)
            => new(key, label, GuiPropertyKind.Asset, string.Empty, null, 0f, 0f, apply);

        private static GuiPropertyDef MultiLineDef(string key, string label, Action<Control, string> apply)
            => new(key, label, GuiPropertyKind.MultiLine, string.Empty, null, 0f, 0f,
                (c, v, _) => apply(c, v));

        /// <summary>解析布尔（"1"/"true" = true）。</summary>
        public static bool ParseBool(string? value)
            => !string.IsNullOrEmpty(value)
               && (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1");

        /// <summary>解析整数（不变文化；失败 0）。</summary>
        /// <summary>按分量改写九宫格边宽（null = 保留原值；负值由 <see cref="NineSliceBorder"/> 构造钳到 0）。</summary>
        private static NineSliceBorder WithBorder(NineSliceBorder current, int? left, int? top, int? right, int? bottom)
            => new(left ?? current.Left, top ?? current.Top, right ?? current.Right, bottom ?? current.Bottom);

        public static int ParseInt(string? value)
            => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : 0;

        /// <summary>解析浮点（不变文化；失败 0）。</summary>
        public static float ParseFloat(string? value)
            => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float result) ? result : 0f;

        /// <summary>按不变文化格式化浮点（避免逗号小数点污染资产）。</summary>
        public static string FormatFloat(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>按不变文化格式化整数。</summary>
        public static string FormatInt(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static bool TryEnum<T>(string value, out T result) where T : struct, Enum
            => Enum.TryParse(value, ignoreCase: true, out result) && Enum.IsDefined(typeof(T), result);

        /// <summary>把多行文本拆成非空行（去首尾空白；保留空行会得到空项，故跳过空行）。</summary>
        public static IEnumerable<string> SplitLines(string? value)
        {
            if (string.IsNullOrEmpty(value)) yield break;
            foreach (string raw in value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length > 0) yield return line;
            }
        }
    }

    /// <summary>
    /// GUI 颜色文本读写（<c>#RRGGBB</c> / <c>#RRGGBBAA</c> / <c>transparent</c>）。
    /// 构建器与属性 schema 共用同一份解析，避免"编辑器能存、运行时不认"。
    /// </summary>
    public static class GuiColors
    {
        /// <summary>解析颜色文本；失败返回 false。</summary>
        public static bool TryParse(string? text, out Color color)
        {
            color = Color.Transparent;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string value = text.Trim();
            if (value.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return true;
            if (value.StartsWith('#')) value = value[1..];
            if (value.Length == 3)
            {
                value = string.Concat(value[0], value[0], value[1], value[1], value[2], value[2]);
            }
            if (value.Length != 6 && value.Length != 8) return false;
            if (!uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgba))
                return false;
            byte r, g, b, a;
            if (value.Length == 6)
            {
                r = (byte)((rgba >> 16) & 0xFF);
                g = (byte)((rgba >> 8) & 0xFF);
                b = (byte)(rgba & 0xFF);
                a = 255;
            }
            else
            {
                r = (byte)((rgba >> 24) & 0xFF);
                g = (byte)((rgba >> 16) & 0xFF);
                b = (byte)((rgba >> 8) & 0xFF);
                a = (byte)(rgba & 0xFF);
            }
            color = new Color(r, g, b, a);
            return true;
        }

        /// <summary>格式化为 <c>#RRGGBB</c>（A=255）或 <c>#RRGGBBAA</c>。</summary>
        public static string Format(Color color)
            => color.A == 255
                ? $"#{color.R:X2}{color.G:X2}{color.B:X2}"
                : $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}";
    }
}
