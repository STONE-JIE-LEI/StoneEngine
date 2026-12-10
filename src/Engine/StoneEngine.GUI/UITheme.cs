using System;
using System.IO;
using System.Xml.Serialization;
using Microsoft.Xna.Framework;

namespace StoneEngine.GUI
{
    /// <summary>
    /// UI 全局主题门面。所有控件通过 <c>UITheme.XxxColor</c> 读取当前激活主题的颜色，
    /// 修改主题只需调用 <see cref="Apply(UIThemeData)"/> 一键切换，无需逐控件搜索硬编码颜色。
    ///
    /// 架构：
    /// - <see cref="UIThemeData"/>：可序列化的主题数据实例（XML 模型 + 预设载体）
    /// - <see cref="ThemeColor"/>：可序列化颜色包装（XmlAttribute 形式，隐式转换 Color）
    /// - <c>UITheme</c>（本类）：静态门面，静态属性委托到 Current 实例
    ///
    /// 用法示例：
    /// <code>
    /// // 1. 应用引擎预设主题（创建 UI 之前调用）
    /// UITheme.Apply(UITheme.Light);
    ///
    /// // 2. 从 XML 加载自定义主题并一键应用
    /// UITheme.Apply(UITheme.LoadFromXml("Themes/MyTheme.xml"));
    ///
    /// // 3. 组合：加载 → 微调 → 应用
    /// var theme = UITheme.LoadFromXml("Themes/base.xml");
    /// theme.Accent = new ThemeColor(210, 160, 80);   // 换个强调色
    /// UITheme.Apply(theme);
    ///
    /// // 4. 导出当前主题为 XML 模板
    /// UITheme.SaveToXml(UITheme.Current, "Themes/export.xml");
    /// </code>
    ///
    /// 注意：控件在构造时快照主题颜色（构造函数/属性初始化器读取 UITheme 属性），
    /// 因此主题切换应在创建控件之前完成；运行时切换已创建控件的配色可订阅
    /// <see cref="ThemeChanged"/> 事件或重建 UI。
    /// </summary>
    public static class UITheme
    {
        // 注意：不能用字段初始化器赋值（_current = Dark.Clone()）——
        // 静态字段按声明顺序初始化，此时预设属性 Dark 还是 null，会触发 NRE。
        // 静态构造函数在全部静态字段初始化器之后执行，此时预设已就绪。
        private static UIThemeData _current;

        static UITheme()
        {
            _current = Dark.Clone();
        }


        // ── 当前激活主题 ──

        /// <summary>当前激活的主题实例（返回的是活引用，修改其属性即时生效）。</summary>
        public static UIThemeData Current => _current;

        // ── 代理属性（委托到当前主题，对现有代码完全向后兼容）──

        public static Color SurfaceInput => _current.SurfaceInput;
        public static Color SurfaceWindow => _current.SurfaceWindow;
        public static Color Surface => _current.Surface;
        public static Color SurfaceElevated => _current.SurfaceElevated;
        public static Color TitleBar => _current.TitleBar;

        public static Color Border => _current.Border;
        public static Color BorderFocused => _current.BorderFocused;

        public static Color Text => _current.Text;
        public static Color TextMuted => _current.TextMuted;

        public static Color Accent => _current.Accent;
        public static Color AccentHover => _current.AccentHover;
        public static Color AccentSubtle => _current.AccentSubtle;
        public static Color AccentMuted => _current.AccentMuted;

        public static Color Danger => _current.Danger;

        public static Color ScrollTrack => _current.ScrollTrack;
        public static Color ScrollThumb => _current.ScrollThumb;
        public static Color ScrollThumbHover => _current.ScrollThumbHover;
        public static Color ScrollThumbDrag => _current.ScrollThumbDrag;

        public static int BorderThickness => _current.BorderThickness;

        // ── 引擎预设主题 ──

        /// <summary>现代深色主题（默认）：冷调蓝灰底 + 蓝色强调。</summary>
        public static UIThemeData Dark { get; } = new UIThemeData
        {
            Name = "Dark",
            Description = "现代深色主题，冷调蓝灰底 + 蓝色强调",
            SurfaceInput = new ThemeColor(26, 28, 36),
            SurfaceWindow = new ThemeColor(34, 37, 48),
            Surface = new ThemeColor(38, 41, 52),
            SurfaceElevated = new ThemeColor(48, 51, 64),
            TitleBar = new ThemeColor(52, 55, 70),
            Border = new ThemeColor(66, 70, 86),
            BorderFocused = new ThemeColor(86, 148, 247),
            Text = new ThemeColor(215, 218, 228),
            TextMuted = new ThemeColor(145, 150, 165),
            Accent = new ThemeColor(86, 148, 247),
            AccentHover = new ThemeColor(110, 165, 255),
            AccentSubtle = new ThemeColor(56, 60, 76),
            AccentMuted = new ThemeColor(46, 50, 64),
            Danger = new ThemeColor(232, 93, 81),
            ScrollTrack = new ThemeColor(32, 34, 44),
            ScrollThumb = new ThemeColor(88, 92, 106),
            ScrollThumbHover = new ThemeColor(118, 122, 138),
            ScrollThumbDrag = new ThemeColor(86, 148, 247),
            BorderThickness = 1,
        };

        /// <summary>亮色主题：白灰底 + 深色文本 + 蓝色强调。</summary>
        public static UIThemeData Light { get; } = new UIThemeData
        {
            Name = "Light",
            Description = "亮色主题，白灰底 + 深色文本 + 蓝色强调",
            SurfaceInput = new ThemeColor(255, 255, 255),
            SurfaceWindow = new ThemeColor(245, 246, 250),
            Surface = new ThemeColor(240, 241, 246),
            SurfaceElevated = new ThemeColor(252, 253, 255),
            TitleBar = new ThemeColor(228, 231, 238),
            Border = new ThemeColor(203, 207, 216),
            BorderFocused = new ThemeColor(56, 120, 220),
            Text = new ThemeColor(35, 38, 48),
            TextMuted = new ThemeColor(128, 133, 146),
            Accent = new ThemeColor(56, 120, 220),
            AccentHover = new ThemeColor(40, 100, 200),
            AccentSubtle = new ThemeColor(224, 236, 254),
            AccentMuted = new ThemeColor(236, 242, 254),
            Danger = new ThemeColor(210, 72, 62),
            ScrollTrack = new ThemeColor(234, 236, 242),
            ScrollThumb = new ThemeColor(176, 180, 190),
            ScrollThumbHover = new ThemeColor(148, 152, 164),
            ScrollThumbDrag = new ThemeColor(56, 120, 220),
            BorderThickness = 1,
        };

        /// <summary>午夜蓝主题：更深的蓝黑底 + 亮蓝强调。</summary>
        public static UIThemeData MidnightBlue { get; } = new UIThemeData
        {
            Name = "MidnightBlue",
            Description = "午夜蓝主题，更深的蓝黑底 + 亮蓝强调",
            SurfaceInput = new ThemeColor(10, 14, 28),
            SurfaceWindow = new ThemeColor(14, 20, 38),
            Surface = new ThemeColor(18, 24, 44),
            SurfaceElevated = new ThemeColor(24, 32, 54),
            TitleBar = new ThemeColor(28, 36, 62),
            Border = new ThemeColor(40, 50, 76),
            BorderFocused = new ThemeColor(100, 160, 255),
            Text = new ThemeColor(200, 210, 235),
            TextMuted = new ThemeColor(130, 140, 168),
            Accent = new ThemeColor(100, 160, 255),
            AccentHover = new ThemeColor(130, 185, 255),
            AccentSubtle = new ThemeColor(30, 40, 64),
            AccentMuted = new ThemeColor(22, 30, 50),
            Danger = new ThemeColor(240, 100, 90),
            ScrollTrack = new ThemeColor(12, 16, 32),
            ScrollThumb = new ThemeColor(60, 70, 96),
            ScrollThumbHover = new ThemeColor(80, 90, 120),
            ScrollThumbDrag = new ThemeColor(100, 160, 255),
            BorderThickness = 1,
        };

        /// <summary>暖色深色主题：棕褐底 + 琥珀金强调。</summary>
        public static UIThemeData WarmDark { get; } = new UIThemeData
        {
            Name = "WarmDark",
            Description = "暖色深色主题，棕褐底 + 琥珀金强调",
            SurfaceInput = new ThemeColor(28, 24, 20),
            SurfaceWindow = new ThemeColor(36, 32, 28),
            Surface = new ThemeColor(42, 37, 32),
            SurfaceElevated = new ThemeColor(52, 46, 40),
            TitleBar = new ThemeColor(58, 51, 44),
            Border = new ThemeColor(74, 66, 56),
            BorderFocused = new ThemeColor(210, 160, 80),
            Text = new ThemeColor(225, 215, 200),
            TextMuted = new ThemeColor(155, 145, 130),
            Accent = new ThemeColor(210, 160, 80),
            AccentHover = new ThemeColor(230, 180, 100),
            AccentSubtle = new ThemeColor(56, 48, 38),
            AccentMuted = new ThemeColor(46, 40, 32),
            Danger = new ThemeColor(220, 90, 70),
            ScrollTrack = new ThemeColor(32, 28, 24),
            ScrollThumb = new ThemeColor(90, 82, 70),
            ScrollThumbHover = new ThemeColor(116, 106, 92),
            ScrollThumbDrag = new ThemeColor(210, 160, 80),
            BorderThickness = 1,
        };

        // ── 主题切换 ──

        /// <summary>主题切换后触发。参数为新激活的主题实例。</summary>
        public static event Action<UIThemeData> ThemeChanged;

        /// <summary>
        /// 一键应用主题：替换当前主题实例并触发 <see cref="ThemeChanged"/>。
        /// 建议在创建 UI 控件之前调用；传入 null 将被忽略并保持当前主题不变。
        /// </summary>
        public static void Apply(UIThemeData theme)
        {
            if (theme == null) return;
            _current = theme;
            ThemeChanged?.Invoke(_current);
        }

        /// <summary>将当前主题重置为引擎默认的 Dark 预设。</summary>
        public static void Reset() => Apply(Dark.Clone());

        // ── XML 读写 ──

        /// <summary>
        /// 从 XML 文件加载主题。XML 中未出现的颜色保持默认值（与 Dark 一致），
        /// 因此最小化主题文件只需覆盖想改的少量颜色。
        /// </summary>
        /// <exception cref="FileNotFoundException">文件不存在。</exception>
        /// <exception cref="InvalidOperationException">XML 格式非法（XmlSerializer 内部异常）。</exception>
        public static UIThemeData LoadFromXml(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException($"主题文件不存在: {path}", path);

            using (var stream = File.OpenRead(path))
            {
                return LoadFromXml(stream);
            }
        }

        /// <summary>从流加载主题（支持嵌入资源、网络流等）。</summary>
        public static UIThemeData LoadFromXml(Stream stream)
        {
            var serializer = new XmlSerializer(typeof(UIThemeData));
            var theme = (UIThemeData)serializer.Deserialize(stream);
            if (theme == null)
                throw new InvalidOperationException("主题 XML 反序列化失败：返回 null");
            return theme;
        }

        /// <summary>加载 XML 主题并立即应用（最常用的一键换肤入口）。</summary>
        public static UIThemeData LoadAndApply(string path)
        {
            var theme = LoadFromXml(path);
            Apply(theme);
            return theme;
        }

        /// <summary>将主题序列化保存为 XML 文件（可作自定义主题的起点模板）。</summary>
        public static void SaveToXml(UIThemeData theme, string path)
        {
            if (theme == null) throw new ArgumentNullException(nameof(theme));

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            using (var stream = File.Create(path))
            {
                SaveToXml(theme, stream);
            }
        }

        /// <summary>将主题序列化写入流。</summary>
        public static void SaveToXml(UIThemeData theme, Stream stream)
        {
            if (theme == null) throw new ArgumentNullException(nameof(theme));

            var serializer = new XmlSerializer(typeof(UIThemeData));
            var emptyNs = new XmlSerializerNamespaces();
            emptyNs.Add(string.Empty, string.Empty);    // 去掉 xsi/xsd 命名空间声明

            serializer.Serialize(stream, theme, emptyNs);
        }

        /// <summary>将当前激活的主题导出为 XML 文件（便捷重载）。</summary>
        public static void ExportCurrent(string path) => SaveToXml(_current, path);
    }
}
