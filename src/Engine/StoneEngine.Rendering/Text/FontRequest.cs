using FontStashSharp;

namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// 字体重载请求：携带希望应用于字体的参数。由字体的 <see cref="IFont.FontFactory"/> 消费，
    /// 重建出新的 <see cref="IFont"/> 实例。
    /// </summary>
    /// <remarks>
    /// 当前承载字号与超采样因子。样式（粗体/斜体）等在字体管线支持后可追加字段——
    /// 控件侧通过扩展本结构并在 <c>FontFactory</c> 回调中读取即可，无需改动字体/控件 API。
    /// 只读结构：每次重载都构造一个新的请求，避免共享可变状态。
    /// </remarks>
    public readonly struct FontRequest
    {
        /// <summary>渲染字号（像素），必须 &gt; 0。</summary>
        public float Size { get; }

        /// <summary>超采样因子（&gt;=1，默认 2）。仅对新建的 FontStashSharp 字体生效。</summary>
        public float ResolutionFactor { get; }

        /// <summary>构造字体重载请求。</summary>
        /// <param name="size">渲染字号（像素）。</param>
        /// <param name="resolutionFactor">超采样因子（默认 <see cref="FontStashSharpFont.DefaultFontResolutionFactor"/>）。</param>
        public FontRequest(float size, float resolutionFactor = FontStashSharpFont.DefaultFontResolutionFactor)
        {
            Size = size;
            ResolutionFactor = resolutionFactor;
        }
    }
}
