using StoneEngine.Core;

namespace StoneEngine.Resources
{
    /// <summary>把资源原样作为 <see cref="byte[]"/> 返回（不构造任何对象）。</summary>
    public sealed class ByteArrayLoader : IAssetLoader<byte[]>
    {
        /// <summary>后台 IO：按上下文读取原始字节（文件相对/绝对路径或嵌入资源）。</summary>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>原始字节。</returns>
        public byte[] LoadBytes(ResourceContext ctx) =>
            ResourceHelper.LoadBytes(ctx.Uri, ctx.BaseDirectory, ctx.ResAssembly);

        /// <summary>原样返回字节（无构造）。</summary>
        /// <param name="raw">原始字节。</param>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>同一字节数组。</returns>
        public byte[] Construct(byte[] raw, ResourceContext ctx) => raw;

        /// <summary>字节数组无 GPU/托管资源需释放。</summary>
        /// <param name="asset">资产。</param>
        public void Release(byte[] asset) { }
    }
}
