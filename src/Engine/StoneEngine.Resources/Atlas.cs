using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Resources
{
    /// <summary>图集单帧区域：名称 + 在大纹理中的矩形区域 + 帧索引。</summary>
    public sealed class AtlasRegion
    {
        /// <summary>区域名称（帧名，用于按名检索）。</summary>
        public string Name { get; set; }

        /// <summary>区域左上角 X。</summary>
        public int X { get; set; }

        /// <summary>区域左上角 Y。</summary>
        public int Y { get; set; }

        /// <summary>区域宽。</summary>
        public int Width { get; set; }

        /// <summary>区域高。</summary>
        public int Height { get; set; }

        /// <summary>帧索引（同区域多帧时的序号）。</summary>
        public int Index { get; set; }
    }

    /// <summary>运行期图集：一张大纹理 + 帧区域索引（由 <see cref="AtlasLoader"/> 解析 atlas.json + atlas.png 生成）。</summary>
    public sealed class Atlas
    {
        /// <summary>构造图集。</summary>
        /// <param name="texture">大纹理。</param>
        /// <param name="regions">帧区域列表。</param>
        public Atlas(Texture2D texture, IReadOnlyList<AtlasRegion> regions)
        {
            Texture = texture;
            Regions = regions;
        }

        /// <summary>图集大纹理。</summary>
        public Texture2D Texture { get; }

        /// <summary>全部帧区域（只读）。</summary>
        public IReadOnlyList<AtlasRegion> Regions { get; }

        /// <summary>按区域名称取区域；未找到返回 null。</summary>
        /// <param name="name">区域名。</param>
        /// <returns>区域或 null。</returns>
        public AtlasRegion this[string name] => Regions.FirstOrDefault(r => r.Name == name);
    }

    // 仅供 AtlasLoader 反序列化 atlas.json 使用
    internal sealed class AtlasData
    {
        public string imageFile { get; set; }
        public int width { get; set; }
        public int height { get; set; }
        public int spriteCount { get; set; }
        public int padding { get; set; }
        public List<AtlasFrame> frames { get; set; }
    }

    internal sealed class AtlasFrame
    {
        public int x { get; set; }
        public int y { get; set; }
        public int width { get; set; }
        public int height { get; set; }
        public int index { get; set; }
        public string name { get; set; }
    }
}
