using System;
using StoneEngine.Core;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// <c>.skatlas</c> 资产加载器（<see cref="IAssetLoader{T}"/>）：读取字节 → <see cref="SkeletonAtlasParser"/> 严格解析。
    /// </summary>
    public sealed class SkeletonAtlasLoader : IAssetLoader<SkeletonAtlas>
    {
        /// <inheritdoc />
        public byte[] LoadBytes(ResourceContext ctx)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            return ResourceHelper.LoadBytes(ctx.Uri, ctx.BaseDirectory, ctx.ResAssembly);
        }

        /// <inheritdoc />
        public SkeletonAtlas Construct(byte[] raw, ResourceContext ctx)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            if (raw == null || raw.Length == 0) throw new SkeletonLoadException("ATLAS_SYNTAX", ctx.Uri ?? "<memory>", "bytes", "图集资产为空。");
            SkeletonAtlas atlas = SkeletonAtlasParser.Parse(raw, ctx.Uri ?? "<memory>");
            atlas.Name = SkeletonDataLoader.GetAssetName(ctx.Uri);
            return atlas;
        }

        /// <inheritdoc />
        public void Release(SkeletonAtlas asset)
        {
            // 纯托管不可变数据；纹理页由 SkeletonRenderer 单独持有。
        }
    }
}
