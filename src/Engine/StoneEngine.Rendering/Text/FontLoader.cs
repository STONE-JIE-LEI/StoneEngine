using System.IO;
using FontStashSharp;

namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// 字体加载助手：提供两种字体加载路径的便捷 API。
    /// </summary>
    /// <remarks>
    /// 引擎支持两种字体来源：
    /// <list type="bullet">
    /// <item><b>MonoGame Content Pipeline</b>（.spritefont → .xnb 编译流程）：
    ///   使用 <c>EngineGame.LoadSpriteFont(name)</c> 加载，返回 <see cref="Microsoft.Xna.Framework.Graphics.SpriteFont"/>，
    ///   通过 <see cref="MonoGameSpriteFont"/> 的隐式转换可直接赋给 <see cref="Text.Font"/>。</item>
    /// <item><b>FontStashSharp 运行时 TTF/OTF 加载</b>（无需 MGCB 编译）：
    ///   使用本类的 <see cref="LoadTtfFile"/> / <see cref="LoadTtfResource"/> / <see cref="LoadBuiltinFont"/> 加载，
    ///   返回 <see cref="FontStashSharpFont"/>。</item>
    /// </list>
    /// 两种路径返回的字体都实现 <see cref="IFont"/>，可互换使用。
    /// </remarks>
    public static class FontLoader
    {
        /// <summary>
        /// 引擎内置思源黑体（Source Han Sans SC Regular）的嵌入式资源 URI。
        /// 资源已嵌入 StoneEngine.Rendering.dll，运行时无需关心磁盘路径。
        /// </summary>
        public const string BuiltinFontResourceUri =
            "res://StoneEngine.Rendering/StoneEngine.Rendering.font_sources.SourceHanSansSC-Regular.ttf";

        /// <summary>
        /// 加载引擎内置字体（思源黑体 Regular），默认 16px。
        /// 字体文件已作为嵌入式资源嵌入，运行时无需关心磁盘路径。
        /// </summary>
        /// <param name="size">渲染字号（像素），默认 16。</param>
        /// <param name="fontResolutionFactor">超采样因子（默认 <see cref="FontStashSharpFont.DefaultFontResolutionFactor"/> = 2，
        ///   用 2 倍分辨率光栅化字形以改善放大清晰度。设 1 关闭超采样）。</param>
        private static readonly System.Collections.Generic.Dictionary<int, FontStashSharpFont> SharedBuiltinFonts = new();
        private const int SharedBuiltinFontCapacity = 16;

        /// <summary>
        /// 取<b>进程级共享</b>的内置字体：同字号只建一份。
        /// <para>
        /// 为什么需要：<c>CanvasTextCommand</c> 在没有注入字体时会退化为每图元 <c>LoadBuiltinFont</c>，
        /// 而 <see cref="FontStashSharpFont"/> 内部持有独立的 <c>FontSystem</c> + GPU 图集 ——
        /// 100 个文本图元就是 100 份图集。共享后降为"每种字号一份"（上限 16 种）。
        /// </para>
        /// <para>
        /// ⚠ 共享实例的 <c>FontSize</c> <b>不可修改</b>（会被所有使用者看到）——
        /// 需要改字号的场景请自己 <see cref="LoadBuiltinFont"/> 建独立实例。
        /// </para>
        /// </summary>
        /// <param name="sizePx">字号（像素），会四舍五入到整数档。</param>
        public static FontStashSharpFont GetSharedBuiltinFont(float sizePx)
        {
            int key = System.Math.Clamp((int)System.MathF.Round(sizePx), 6, 200);

            if (SharedBuiltinFonts.TryGetValue(key, out FontStashSharpFont? cached) && cached != null)
                return cached;

            // 容量上限：超出后不再扩张（旧档继续复用，避免无界增长）
            if (SharedBuiltinFonts.Count >= SharedBuiltinFontCapacity)
            {
                foreach (var pair in SharedBuiltinFonts) return pair.Value;
            }

            var font = LoadBuiltinFont(key);
            SharedBuiltinFonts[key] = font;
            return font;
        }

        /// <summary>
        /// 引擎内置字体**原始字节**（思源黑体 Regular，TrueType 轮廓）。
        /// <para>
        /// 编辑器把这份字节直接喂给 ImGui 的字体图集（<c>AddFontFromMemoryTTF</c>），
        /// 从而"编辑器 UI / 游戏 UI / Player"三者引用<b>同一个内置字体文件</b>，
        /// 不依赖操作系统的 msyh/simhei（那些字体商用需授权）。
        /// </para>
        /// </summary>
        public static byte[] LoadBuiltinFontBytes() => ResourceHelper.LoadBytes(BuiltinFontResourceUri);
        /// <summary>
        /// UI 字体的**基准光栅倍率**（默认 = <see cref="FontStashSharpFont.DefaultFontResolutionFactor"/>）。
        /// <para>
        /// 高倍缩放（≥2×）时由 Desktop 按呈现缩放上调（2→3→4），然后重建界面树，
        /// 让字形图集的密度跟上屏幕像素。倍率越大图集内存 ∝ 倍率²（4 = 16× 基准）。
        /// </para>
        /// </summary>
        public static float UiRasterScale { get; set; } = FontStashSharpFont.DefaultFontResolutionFactor;
        public static FontStashSharpFont LoadBuiltinFont(float size = 16f, float fontResolutionFactor = FontStashSharpFont.DefaultFontResolutionFactor)
        {
            byte[] bytes = ResourceHelper.LoadBytes(BuiltinFontResourceUri);
            // UI 基准倍率(re)高时不降级：保证高倍缩放下的字形密度。
            float factor = MathF.Max(fontResolutionFactor, UiRasterScale);
            return new FontStashSharpFont(bytes, size, factor);
        }

        /// <summary>
        /// 从文件路径加载 TTF/OTF 字体（运行时无需编译）。
        /// </summary>
        /// <param name="ttfPath">.ttf 或 .otf 文件的绝对或相对路径。</param>
        /// <param name="size">渲染字号（像素）。</param>
        /// <param name="fontResolutionFactor">超采样因子（默认 2，设 1 关闭）。</param>
        public static FontStashSharpFont LoadTtfFile(string ttfPath, float size, float fontResolutionFactor = FontStashSharpFont.DefaultFontResolutionFactor)
        {
            if (string.IsNullOrWhiteSpace(ttfPath))
                throw new ArgumentException("ttfPath is null or empty.", nameof(ttfPath));
            if (!File.Exists(ttfPath))
                throw new FileNotFoundException("TTF/OTF file not found: " + ttfPath);

            byte[] bytes = File.ReadAllBytes(ttfPath);
            return new FontStashSharpFont(bytes, size, fontResolutionFactor);
        }

        /// <summary>
        /// 从嵌入式资源加载 TTF/OTF 字体（支持 res:// 协议或 res: 简写）。
        /// </summary>
        /// <param name="uri">资源标识符，如
        ///   <c>"res://StoneEngine.Rendering/StoneEngine.Rendering.font_sources.MyFont.otf"</c>
        ///   或 <c>"res:MyNamespace.MyFont.otf"</c>。</param>
        /// <param name="size">渲染字号（像素）。</param>
        /// <param name="fontResolutionFactor">超采样因子（默认 2，设 1 关闭）。</param>
        public static FontStashSharpFont LoadTtfResource(string uri, float size, float fontResolutionFactor = FontStashSharpFont.DefaultFontResolutionFactor)
        {
            byte[] bytes = ResourceHelper.LoadBytes(uri);
            return new FontStashSharpFont(bytes, size, fontResolutionFactor);
        }

        /// <summary>
        /// 从字节数组直接构造字体（适合已经持有 TTF/OTF 字节流的场景）。
        /// </summary>
        /// <param name="ttfBytes">.ttf 或 .otf 文件的字节内容。</param>
        /// <param name="size">渲染字号（像素）。</param>
        /// <param name="fontResolutionFactor">超采样因子（默认 2，设 1 关闭）。</param>
        public static FontStashSharpFont LoadTtfBytes(byte[] ttfBytes, float size, float fontResolutionFactor = FontStashSharpFont.DefaultFontResolutionFactor)
            => new FontStashSharpFont(ttfBytes, size, fontResolutionFactor);

        // ==================== 共享 FontSystem（供 GUI 控件事后改字号，避免图集泄漏） ====================

        private static byte[] _builtinTtfBytes;
        private static FontSystem _builtinFontSystem;

        /// <summary>
        /// 获取引擎内置思源黑体的<b>共享 FontSystem</b>（惰性创建并缓存于本进程）。
        /// 多字号复用同一 FontSystem/图集，避免每次按字号新建 FontSystem 造成 GPU 图集泄漏。
        /// 返回的实例由 FontLoader 持有，调用方<b>不应 Dispose</b>。
        /// </summary>
        public static FontSystem GetBuiltinFontSystem()
        {
            if (_builtinFontSystem == null)
            {
                _builtinTtfBytes = ResourceHelper.LoadBytes(BuiltinFontResourceUri);
                _builtinFontSystem = new FontSystem(
                    new FontSystemSettings { FontResolutionFactor = FontStashSharpFont.DefaultFontResolutionFactor });
                _builtinFontSystem.AddFont(_builtinTtfBytes);
            }
            return _builtinFontSystem;
        }

        /// <summary>
        /// 创建基于<b>共享内置 FontSystem</b>的字体工厂，供需要“从同一 TTF 克隆不同字号字体实例”
        /// 的场景使用（如控件挂载时克隆出独立字体）。返回的工厂以同一 FontSystem 按新字号解析并返回
        /// <see cref="FontStashSharpFont"/>——底层 TTF 与图集是同一份资源，仅字号不同，不会产生图集泄漏，
        /// 字体仍是“原来的资源”。
        /// <para>
        /// 注意：<see cref="FontStashSharpFont"/> 在构造时已自动获得一个复用自身 FontSystem 的默认工厂，
        /// 多数情况下无需调用本方法；本方法适用于希望显式复用<b>内置</b>共享 FontSystem 的自定义场景。
        /// </para>
        /// </summary>
        /// <returns>形如 <c>req =&gt; new FontStashSharpFont(共享FontSystem, req.Size)</c> 的工厂委托。</returns>
        public static Func<FontRequest, IFont> CreateBuiltinFontFactory()
        {
            var system = GetBuiltinFontSystem();
            return req => new FontStashSharpFont(system, req.Size);
        }
    }
}
