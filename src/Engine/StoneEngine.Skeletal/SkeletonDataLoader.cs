using System;
using StoneEngine.Core;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// <c>.skel</c> 资产加载器（<see cref="IAssetLoader{T}"/>）：读取字节 → <see cref="SkeletonJsonReader"/> 严格解析。
    /// 失败抛 <see cref="SkeletonLoadException"/>（由 ResourceManager 的加载失败路径处理）。
    /// </summary>
    public sealed class SkeletonDataLoader : IAssetLoader<SkeletonData>
    {
        /// <inheritdoc />
        public byte[] LoadBytes(ResourceContext ctx)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            return ResourceHelper.LoadBytes(ctx.Uri, ctx.BaseDirectory, ctx.ResAssembly);
        }

        /// <inheritdoc />
        public SkeletonData Construct(byte[] raw, ResourceContext ctx)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            if (raw == null || raw.Length == 0) throw new SkeletonLoadException("INVALID_JSON", ctx.Uri ?? "<memory>", "bytes", "骨骼资产为空。");
            string file = ctx.Uri ?? "<memory>";
            string assetName = GetAssetName(ctx.Uri);
            // P4 .skelb：先看魔数选择 binary / JSON（文件名仍可为 .skel）；显式 .skelb 但无 STSK 魔数 → BAD_MAGIC。
            if (SkeletalBinaryCodec.IsBinary(raw)) return SkeletalBinaryCodec.Read(raw, file, assetName);
            if (!string.IsNullOrEmpty(ctx.Uri) && ctx.Uri!.EndsWith(".skelb", StringComparison.OrdinalIgnoreCase))
                throw new SkeletonLoadException("BAD_MAGIC", file, "magic", "扩展名为 .skelb 但缺少 STSK 魔数（不是有效的 .skelb 容器）。");
            return SkeletonJsonReader.Parse(raw, file, assetName);
        }

        /// <inheritdoc />
        public void Release(SkeletonData asset)
        {
            // 纯托管不可变数据；无 GPU/非托管资源。
        }

        internal static string GetAssetName(string? uri)
        {
            if (string.IsNullOrWhiteSpace(uri)) return "skeleton";
            try
            {
                string s = uri!;
                int slash = Math.Max(s.LastIndexOf('/'), s.LastIndexOf('\\'));
                if (slash >= 0) s = s.Substring(slash + 1);
                int dot = s.LastIndexOf('.');
                if (dot > 0) s = s.Substring(0, dot);
                return string.IsNullOrWhiteSpace(s) ? "skeleton" : s;
            }
            catch { return "skeleton"; }
        }
    }
}
