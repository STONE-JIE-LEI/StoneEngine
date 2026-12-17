using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Text;

namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// 引擎内统一的字体抽象。Text 组件、TextRenderContext 只依赖此接口，
    /// 不直接持有具体字体类型，从而同时支持多种字体加载方式：
    /// <list type="bullet">
    /// <item><see cref="MonoGameSpriteFont"/>：包装 MonoGame Content Pipeline 编译的 .xnb SpriteFont。</item>
    /// <item><see cref="FontStashSharpFont"/>：包装 FontStashSharp 的 FontSystem，运行时从 .ttf/.otf 加载。</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// 设计动机：FontStashSharp 的 <c>SpriteFontBase</c> 与 MonoGame 的 <c>SpriteFont</c>
    /// 是不兼容的具体类型——<c>SpriteBatch.DrawString</c> 对二者是不同的方法重载
    /// （MonoGame 的实例方法 vs FontStashSharp 的扩展方法）。引入本接口后，
    /// 文本模块只面对一个抽象，由适配器内部决定调用哪个重载。
    /// </remarks>
    public interface IFont
    {
        /// <summary>标准行高（像素）。多行文本（'\n' 分行）渲染时行间距以此为准。</summary>
        /// <remarks>
        /// MonoGame SpriteFont 对应 <c>LineSpacing</c>；FontStashSharp 对应 <c>LineHeight</c>。
        /// </remarks>
                /// <summary>
        /// 该字体实例背后图集的**光栅化倍率**（1 = 按字号 1:1；2 = 2 倍超采样）。
        /// 动态超采样据此换算"请求字号"，避免重复放大导致图集浪费。
        /// </summary>
        float RasterScale => 1f;
float LineSpacing { get; }

        /// <summary>
        /// 字体度量版本号。当字体实例本身不变但度量可能变化时（如 <see cref="FontStashSharpFont.FontResolutionFactor"/>
        /// 运行时修改）递增，供上层（Text 布局缓存）检测并失效。度量恒定的字体恒返回 0。
        /// </summary>
        int FontMetricsVersion { get; }

        /// <summary>测量字符串渲染尺寸（像素）。</summary>
                /// <summary>
        /// 文本墨迹顶部相对绘制原点的垂直偏移（设计像素，可为负）。
        /// MSDF 用它把基线对齐到位图字体；默认退化为 0（返回 null 表示不支持精确度量）。
        /// </summary>
        float? MeasureInkTop(string text) => null;
Vector2 MeasureString(string text);

        /// <summary>测量 StringBuilder 字符串渲染尺寸（像素）。</summary>
        Vector2 MeasureString(StringBuilder text);

        /// <summary>
        /// 通过指定 SpriteBatch 绘制字符串。实现内部调用 SpriteBatch.DrawString 的正确重载
        /// （MonoGame 实例方法或 FontStashSharp 扩展方法）。
        /// </summary>
        void DrawString(SpriteBatch spriteBatch, string text, Vector2 position, Color color,
            float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth);

        /// <summary>DrawString 的 StringBuilder 版本。</summary>
        void DrawString(SpriteBatch spriteBatch, StringBuilder text, Vector2 position, Color color,
            float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth);

        /// <summary>
        /// 字体重载工厂：给定 <see cref="FontRequest"/>（字号等参数）返回一个新的 <see cref="IFont"/> 实例。
        /// 字体在构造时通常由 FontLoader 自动赋予一个默认工厂（复用字体自身的 FontSystem/图集），
        /// 因此无需手动注册即可在运行期按新参数重新解析字体。控件在挂载时若需要独立的字体实例
        /// （避免共享同一资源导致“一处改字号影响多处”），可调用本工厂克隆出新的实例。
        /// </summary>
        Func<FontRequest, IFont> FontFactory { get; set; }

        /// <summary>
        /// 当前渲染字号（像素）。写操作会就地按新字号重载字体（复用同一 FontSystem/图集，不产生新的 GPU 图集），
        /// 并触发 <see cref="FontChanged"/>，使持有该字体的控件立即按新字体重排。
        /// 字体仍是“原来的资源”，只是内部按新参数重新解析，符合“重载属性而非替换资源”的语义。
        /// </summary>
        float FontSize { get; set; }

        /// <summary>
        /// 字体就地按新参数重载（如 <see cref="FontSize"/> 改变）后触发，供持有该字体的控件重建布局。
        /// </summary>
        event Action FontChanged;
    }
}
