using System.Text.Json;
using StoneEngine.Core;

namespace StoneEngine.Resources
{
    /// <summary>把资源作为 JSON 反序列化为指定模型类型 <typeparamref name="T"/>（如配置、关卡数据）。</summary>
    /// <typeparam name="T">目标模型类型。</typeparam>
    public sealed class JsonLoader<T> : IAssetLoader<T>
    {
        /// <summary>后台 IO：读取 JSON 原始字节。</summary>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>JSON 字节。</returns>
        public byte[] LoadBytes(ResourceContext ctx) =>
            ResourceHelper.LoadBytes(ctx.Uri, ctx.BaseDirectory, ctx.ResAssembly);

        /// <summary>
        /// 主线程构造：JSON 反序列化为 <typeparamref name="T"/>。
        /// <para>★ 跳过 UTF-8 BOM：`JsonSerializer.Deserialize(byte[])` 不认 BOM（会报 0xEF 非法起始），
        /// 而 Windows 工具常带 BOM 保存 JSON。</para>
        /// </summary>
        /// <param name="raw">JSON 字节。</param>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>反序列化对象。</returns>
        public T Construct(byte[] raw, ResourceContext ctx)
        {
            ReadOnlySpan<byte> span = raw;
            if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF) span = span[3..];
            return JsonSerializer.Deserialize<T>(span)!;
        }

        /// <summary>托管对象无资源需释放。</summary>
        /// <param name="asset">资产。</param>
        public void Release(T asset) { }
    }
}
