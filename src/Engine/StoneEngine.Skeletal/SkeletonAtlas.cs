using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// .skatlas 解析后的图集区域（不可变）。P1 仅未旋转/未裁剪（rotate=false、orig==size、offset=0,0、index=-1），
    /// 字段保留供 P2 扩展。区域名跨页全局唯一。
    /// </summary>
    public sealed class AtlasRegion
    {
        public string Name { get; }
        /// <summary>页内左上角像素坐标。</summary>
        public int X { get; }
        public int Y { get; }
        /// <summary>页内打包尺寸（px）。</summary>
        public int Width { get; }
        public int Height { get; }
        public int PageIndex { get; }
        /// <summary>所属页（多页渲染分段用）。</summary>
        public AtlasPage? Page { get; internal set; }
        public int OriginalWidth { get; }
        public int OriginalHeight { get; }
        public float OffsetX { get; }
        public float OffsetY { get; }
        public int Index { get; }
        /// <summary>P1 恒为 false（rotate:true 在解析期报 UNSUPPORTED_ROTATE）。</summary>
        public bool Rotate { get; }

        internal AtlasRegion(string name, int x, int y, int width, int height, int pageIndex,
            int originalWidth, int originalHeight, float offsetX, float offsetY, int index, bool rotate)
        {
            Name = name; X = x; Y = y; Width = width; Height = height; PageIndex = pageIndex;
            OriginalWidth = originalWidth; OriginalHeight = originalHeight;
            OffsetX = offsetX; OffsetY = offsetY; Index = index; Rotate = rotate;
        }

        public override string ToString() => Name;
    }

    /// <summary>图集页（有序；页序=文件序）。Name = 纹理资源名（Content 相对去扩展名），不持有 Texture2D。</summary>
    public sealed class AtlasPage
    {
        private readonly List<AtlasRegion> _regions;

        public int Index { get; }
        public string Name { get; }
        public int Width { get; }
        public int Height { get; }
        public Point Size => new Point(Width, Height);
        /// <summary>页级过滤：Inherit=页上省略 filter（引擎默认采样器）；Point=Nearest；Linear=Linear。</summary>
        public SkeletalFilter Filter { get; }
        /// <summary>2026-12-21：pma:true（页纹理预乘 alpha；加载纹理后由 SkeletalTexturePma 反预乘为直通）。</summary>
        public bool Pma { get; }
        public IReadOnlyList<AtlasRegion> Regions => _regions;

        internal AtlasPage(int index, string name, int width, int height, SkeletalFilter filter, List<AtlasRegion> regions, bool pma = false)
        {
            Index = index; Name = name; Width = width; Height = height; Filter = filter; _regions = regions; Pma = pma;
            for (int i = 0; i < regions.Count; i++) regions[i].Page = this;
        }

        public override string ToString() => Name;
    }

    /// <summary>.skatlas 解析结果：有序页 + 跨页全局 Region 索引（Name→AtlasRegion）。纯 CPU 数据，不持纹理。</summary>
    public sealed class SkeletonAtlas
    {
        public string Name { get; internal set; } = string.Empty;
        public IReadOnlyList<AtlasPage> Pages { get; }
        public int RegionCount => _regions.Count;

        private readonly Dictionary<string, AtlasRegion> _regions;

        internal SkeletonAtlas(List<AtlasPage> pages, Dictionary<string, AtlasRegion> regions)
        {
            Pages = pages;
            _regions = regions;
        }

        /// <summary>按区域名查（跨页全局唯一）。找不到返回 false。</summary>
        public bool TryGetRegion(string name, [NotNullWhen(true)] out AtlasRegion? region)
        {
            if (name != null && _regions.TryGetValue(name, out region)) return true;
            region = null;
            return false;
        }

        public bool HasRegion(string name) => name != null && _regions.ContainsKey(name);

        public override string ToString() => Pages.Count + " page(s), " + _regions.Count + " region(s)";
    }
}
