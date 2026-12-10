using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;

namespace StoneEngine.Resources
{
    /// <summary>加载 AtlasGenerationTool 产出的 atlas.png + atlas.json（帧区域索引）。</summary>
    public sealed class AtlasLoader : IAssetLoader<Atlas>
    {
        /// <summary>后台 IO：读取 atlas.json 原始字节。</summary>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>JSON 字节。</returns>
        public byte[] LoadBytes(ResourceContext ctx) =>
            ResourceHelper.LoadBytes(ctx.Uri, ctx.BaseDirectory, ctx.ResAssembly);

        /// <summary>
        /// 主线程构造：解析 atlas.json → 按同目录 atlas.png 加载大纹理 → 生成 <see cref="Atlas"/> 帧区域索引。
        /// </summary>
        /// <param name="raw">atlas.json 字节。</param>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>图集。</returns>
        public Atlas Construct(byte[] raw, ResourceContext ctx)
        {
            var data = JsonSerializer.Deserialize<AtlasData>(raw);
            if (data?.frames == null) throw new InvalidDataException("atlas.json 缺少 frames。");

            // 图集 png 路径：相对 json uri 所在目录
            string jsonDir = "";
            if (!string.IsNullOrEmpty(ctx.Uri) && !ctx.Uri.StartsWith("res"))
            {
                var dir = Path.GetDirectoryName(ctx.Uri)?.Replace('\\', '/');
                if (!string.IsNullOrEmpty(dir)) jsonDir = dir + "/";
            }
            string pngUri = jsonDir + data.imageFile;
            var pngRaw = ResourceHelper.LoadBytes(pngUri, ctx.BaseDirectory, ctx.ResAssembly);
            using var ms = new MemoryStream(pngRaw);
            var tex = Texture2D.FromStream(ctx.GraphicsDevice, ms);

            var regions = data.frames.Select(f => new AtlasRegion
            {
                Name = f.name,
                X = f.x,
                Y = f.y,
                Width = f.width,
                Height = f.height,
                Index = f.index
            }).ToList();
            return new Atlas(tex, regions);
        }

        /// <summary>释放图集大纹理（GPU 资源）。</summary>
        /// <param name="asset">图集。</param>
        public void Release(Atlas asset) => asset.Texture.Dispose();
    }
}
