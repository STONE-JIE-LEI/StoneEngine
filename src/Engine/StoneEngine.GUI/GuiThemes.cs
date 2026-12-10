using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace StoneEngine.GUI
{
    /// <summary>
    /// <c>.gui</c> 资产级主题解析：内置主题名（Dark/Light/MidnightBlue/WarmDark）或
    /// <b>主题 XML 资产</b>（<c>.uith</c>，内容 = <see cref="UIThemeData"/> 的 XmlSerializer 格式）。
    /// <para>空 = 跟随全局（<see cref="UITheme.Current"/>）；未知名称按跟随全局处理。</para>
    /// </summary>
    public static class GuiThemes
    {
        /// <summary>可选内置主题（Name = 写进资产的文本，空串 = 跟随全局）。</summary>
        public static readonly (string Name, string Label)[] Builtins =
        {
            (string.Empty, "（跟随全局）"),
            ("Dark", "Dark（暗色）"),
            ("Light", "Light（亮色）"),
            ("MidnightBlue", "MidnightBlue（深蓝）"),
            ("WarmDark", "WarmDark（暖暗）"),
        };

        /// <summary>
        /// 主题 XML 文本提供者（按资产名返回 <c>.uith</c> 文本）。
        /// <para>★ 宿主注入：运行时 <c>UIDesktop</c> / 编辑器 <c>EditorApp</c> 都走
        /// <c>IResourceManager.Load&lt;string&gt;</c>；GUI 模块本身不依赖 Resources。</para>
        /// </summary>
        public static Func<string, string?>? ThemeTextProvider { get; set; }

        private static readonly Dictionary<string, UIThemeData?> AssetCache = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>解析主题名（内置名大小写不敏感；资产名走 XML 提供者）；空/未知返回 null。</summary>
        public static UIThemeData? Resolve(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string key = name.Trim();
            switch (key.ToLowerInvariant())
            {
                case "dark": return UITheme.Dark;
                case "light": return UITheme.Light;
                case "midnightblue": return UITheme.MidnightBlue;
                case "warmdark": return UITheme.WarmDark;
            }

            if (AssetCache.TryGetValue(key, out UIThemeData? cached)) return cached;
            UIThemeData? theme = null;
            string? xml = null;
            try
            {
                xml = ThemeTextProvider?.Invoke(key);
                if (!string.IsNullOrWhiteSpace(xml))
                {
                    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml!));
                    theme = UITheme.LoadFromXml(stream);
                }
            }
            catch (Exception ex)
            {
                StoneEngine.Core.DebugLog.Warn(
                    $"[GUI] 主题资产《{key}》解析失败：{ex.GetType().Name}: {ex.Message}");
                theme = null;
            }
            AssetCache[key] = theme;
            return theme;
        }

        /// <summary>是否已知主题名（内置名，或已能通过提供者解析的资产名）。</summary>
        public static bool IsKnown(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            return Resolve(name) != null;
        }

        /// <summary>下拉显示名（内置名 → 中文标签；资产名原样显示）。</summary>
        public static string Label(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return Builtins[0].Label;
            foreach ((string value, string label) in Builtins)
            {
                if (string.Equals(value, name, StringComparison.OrdinalIgnoreCase)) return label;
            }
            return name!;
        }

        /// <summary>清空资产主题缓存（切换工程/主题资产热重载后调用）。</summary>
        public static void ResetCache() => AssetCache.Clear();
    }
}
