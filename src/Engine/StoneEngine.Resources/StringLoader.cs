using System.Text;
using StoneEngine.Core;

namespace StoneEngine.Resources
{
    /// <summary>把资源作为 UTF-8 文本返回（着色器源码、配置文本等）。</summary>
    public sealed class StringLoader : IAssetLoader<string>
    {
        /// <summary>后台 IO：读取原始字节。</summary>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>文本字节。</returns>
        public byte[] LoadBytes(ResourceContext ctx) =>
            ResourceHelper.LoadBytes(ctx.Uri, ctx.BaseDirectory, ctx.ResAssembly);

        /// <summary>
        /// 主线程构造：UTF-8 解码为字符串。
        /// <para>★ 去掉可能存在的 UTF-8 BOM：Windows 上的编辑器/脚本常常带 BOM 保存，
        /// 带 BOM 的 JSON 文本交给 System.Text.Json 会报 “0xEF is an invalid start of a value”。</para>
        /// </summary>
        /// <param name="raw">文本字节。</param>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>文本。</returns>
        public string Construct(byte[] raw, ResourceContext ctx)
            => Encoding.UTF8.GetString(raw).TrimStart('\uFEFF');

        /// <summary>字符串无资源需释放。</summary>
        /// <param name="asset">资产。</param>
        public void Release(string asset) { }
    }
}
