using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using StoneEngine.Rendering.Text;

namespace StoneEngine.GUI
{
    /// <summary>
    /// GUI 字体资产解析：把 <c>.gui</c> 里写的字体资产名（Content 下的 .ttf/.otf）变成 <see cref="IFont"/>。
    /// <para>
    /// ★ 字节读取由宿主注入（<see cref="FontBytesProvider"/>：运行时 = <c>IResourceManager.Load&lt;byte[]&gt;</c>，
    /// 编辑器同源）；模块本身不依赖 Resources/Core，便于 ConsoleVerify 无图形设备地断言解析逻辑。
    /// </para>
    /// <para>
    /// ★ 缓存：基字体按 (资产, 字号) 缓存；每个控件用 <see cref="IFont.FontFactory"/> 克隆独立实例，
    /// 避免"一处改字号影响多处"（与 <see cref="Control"/> 挂载时的字体回退策略一致）。
    /// </para>
    /// </summary>
    public static class GuiFonts
    {
        /// <summary>字体资产字节提供者（按资产名）。null = 未接线（只允许内置字体）。</summary>
        public static Func<string, byte[]?>? FontBytesProvider { get; set; }

        private static readonly Dictionary<string, IFont?> BaseCache = new(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<int, IFont> BuiltinCache = new();

        private static readonly ConditionalWeakTable<Control, FontState> ControlFonts = new();

        private sealed class FontState
        {
            public string Key = string.Empty;
            public IFont? Font;
        }

        /// <summary>内置字体（按字号缓存；无图形设备时调用会抛，仅在有设备时使用）。</summary>
        /// <summary>
        /// 全局 MSDF 字体（opt-in）：设置后所有 GUI 文本改走距离场路径（任意缩放锐利）。
        /// null = 位图字体（默认，行为不变）。由宿主在设备就绪后加载。
        /// </summary>
        /// <summary>按资产名加载 .msdf 字体（宿主注入；null = 不支持 .msdf 字体资产）。</summary>
        public static Func<string, StoneEngine.Rendering.Text.MsdfFont?>? MsdfProvider { get; set; }

        private static readonly Dictionary<IFont, StoneEngine.Rendering.Text.MsdfFont> MsdfByFont =
            new(ReferenceEqualityComparer.Instance);

        /// <summary>查询"某个字体实例对应的 MSDF 字体"（控件显式指定 .msdf 资产时由 ResolveFor 登记）。</summary>
        public static StoneEngine.Rendering.Text.MsdfFont? MsdfForFont(IFont? font)
            => font != null && MsdfByFont.TryGetValue(font, out var msdf) ? msdf : null;
        public static StoneEngine.Rendering.Text.MsdfFont? MsdfFont { get; set; }
        public static IFont Builtin(float size)
        {
            int key = Math.Max(1, (int)MathF.Round(size <= 0f ? 16f : size));
            if (!BuiltinCache.TryGetValue(key, out IFont? font))
            {
                font = FontLoader.LoadBuiltinFont(key);
                BuiltinCache[key] = font;
            }
            return font;
        }

        /// <summary>按资产名 + 字号解析基字体；资产缺失/未接线返回 null（调用方回退继承/内置）。</summary>
        public static IFont? ResolveBase(string? assetName, float size)
        {
            if (string.IsNullOrWhiteSpace(assetName)) return null;
            size = size <= 0f ? 16f : size;
            string key = assetName!.Trim().ToLowerInvariant() + "|" + size.ToString("0.##",
                System.Globalization.CultureInfo.InvariantCulture);
            if (BaseCache.TryGetValue(key, out IFont? cached)) return cached;

            IFont? font = null;
            try
            {
                byte[]? bytes = FontBytesProvider?.Invoke(assetName!);
                if (bytes != null && bytes.Length > 0)
                    font = FontLoader.LoadTtfBytes(bytes, size);
            }
            catch (Exception ex)
            {
                StoneEngine.Core.DebugLog.Warn($"[GUI] 字体资产《{assetName}》解析失败：{ex.GetType().Name}: {ex.Message}");
                font = null;
            }
            BaseCache[key] = font;
            return font;
        }

        /// <summary>
        /// 给控件解析独立字体实例：同一控件同一 (资产, 字号) 复用；变化时用 FontFactory 克隆。
        /// 解析不到返回 null（调用方保持继承字体）。
        /// </summary>
        public static IFont? ResolveFor(Control control, string? assetName, float size)
        {
            if (control == null || string.IsNullOrWhiteSpace(assetName)) return null;
            float px = size <= 0f ? 16f : size;
            string key = assetName!.Trim().ToLowerInvariant() + "|" + px.ToString("0.##",
                System.Globalization.CultureInfo.InvariantCulture);
            FontState state = ControlFonts.GetOrCreateValue(control);
            if (string.Equals(state.Key, key, StringComparison.Ordinal) && state.Font != null) return state.Font;

            // ★ .msdf 字体资产：产出一个位图字体实例作为"回退字体"（缺字/旋转等场景），
            //   同时登记 实例→MsdfFont，TextRenderer 会优先走距离场路径。
            if (assetName!.EndsWith(".msdf", StringComparison.OrdinalIgnoreCase))
            {
                string assetKey = assetName;
                IFont fallback = Builtin(px);        // 回退：内置思源黑体（图集缺字时保证不空白）
                StoneEngine.Rendering.Text.MsdfFont? msdf = null;
                try { msdf = MsdfProvider?.Invoke(assetKey); } catch { msdf = null; }
                if (msdf == null) return fallback;   // 解析失败：退化为普通字体（不报错）
                MsdfByFont[fallback] = msdf;
                var msdfState = ControlFonts.GetOrCreateValue(control);
                msdfState.Key = key;
                msdfState.Font = fallback;
                return fallback;
            }

            IFont? baseFont = ResolveBase(assetName, px);
            if (baseFont == null) return null;
            IFont font = baseFont.FontFactory != null
                ? baseFont.FontFactory(new FontRequest(px))
                : baseFont;
            state.Key = key;
            state.Font = font;
            return font;
        }

        /// <summary>清空缓存（自检/切换工程用；已创建的控件字体不受影响）。</summary>
        public static void ResetCache()
        {
            BaseCache.Clear();
            BuiltinCache.Clear();
        }
    }
}
