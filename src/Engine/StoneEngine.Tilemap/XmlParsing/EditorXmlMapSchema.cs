using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using System.Xml.Schema;
using System.Xml.Serialization;

namespace StoneEngine.Tilemap.XmlParsing
{
    /// <summary>
    /// 内部 DTO：瓦片地图编辑器导出的 XML（<c>&lt;TileMap&gt;</c> 根节点）。
    /// <para>仅用于 XmlSerializer 反序列化；不对外暴露。镜像 TilemapEditor 项目中的 <c>TileMapData</c> 结构，
    /// 但不直接引用该程序集（避免引擎模块依赖 WinForms/MonoGame.Forms）。</para>
    /// </summary>
    [XmlRoot("TileMap")]
    public sealed class TileMapXml
    {
        // 注：原 camera_offset / camera_zoom 属性已废弃移除。
        // 引擎默认锚点为 (0.5,0.5) 即屏幕中心，图层载入时由渲染层自动将
        // 各层有效矩形边界中心对齐世界原点 (0,0)；逐层偏移改用 Layer 的 origin 属性
        // （解析为 TileLayerData.OffsetX/OffsetY，语义见 TileLayerData.Offset）。

        /// <summary>居中参考矩形：LayerGrid=整块网格中心 / NonEmptyBounds=非空瓦片包围盒中心。</summary>
        [XmlAttribute("center_reference")]
        public string CenterReference { get; set; } = "LayerGrid";

        /// <summary>居中作用范围：PerLayer=逐层独立居中 / WholeMap=整图统一居中。</summary>
        [XmlAttribute("center_scope")]
        public string CenterScope { get; set; } = "PerLayer";

        /// <summary>
        /// 地图朝向（可选）：<c>Orthogonal</c> / <c>Isometric</c> / <c>Staggered</c>（枚举名，大小写不敏感）。
        /// <para>★ 老 XML 没有该属性 ⇒ 缺省 <c>Orthogonal</c>（零迁移）。有它，编辑器 XML 链路才能承载
        /// 非正交地图（否则导出/导入一次就把朝向抹成正交）。</para>
        /// </summary>
        [XmlAttribute("orientation")]
        public string Orientation { get; set; } = "";

        [XmlElement("Layer")]
        public List<LayerXml> Layers { get; set; } = new();
    }

    /// <summary>内部 DTO：XML <c>&lt;Layer&gt;</c> 节点。</summary>
    public sealed class LayerXml
    {
        [XmlAttribute("depth")]
        public int Depth { get; set; }

        [XmlAttribute("origin")]
        public string Origin { get; set; } = "";

        [XmlAttribute("offset_unit")]
        public string OffsetUnit { get; set; } = "Pixels";

        [XmlAttribute("name")]
        public string Name { get; set; } = "";

        [XmlAttribute("mask")]
        public string Mask { get; set; } = "";

        [XmlAttribute("tag")]
        public string Tag { get; set; } = "";

        [XmlAttribute("grid_width")]
        public int GridWidth { get; set; }

        [XmlAttribute("grid_height")]
        public int GridHeight { get; set; }

        [XmlElement("Tileset")]
        public TilesetXml Tileset { get; set; } = new();

        [XmlElement("Data")]
        public DataXml Data { get; set; } = new();
    }

    /// <summary>内部 DTO：XML <c>&lt;Tileset&gt;</c> 节点（当前层的 Tile 集合）。</summary>
    public sealed class TilesetXml
    {
        [XmlElement("Tile")]
        public List<TileXml> Tiles { get; set; } = new();
    }

    /// <summary>内部 DTO：XML &lt;Frame tileid="N" duration="ms"/&gt; 动画帧节点。</summary>
    public sealed class AnimationFrameXml
    {
        [XmlAttribute("tileid")] public int TileId { get; set; }
        [XmlAttribute("duration")] public int DurationMs { get; set; } = 200;
    }

    /// <summary>内部 DTO：XML &lt;Animation&gt; 子节点（内含多个 &lt;Frame&gt;）。</summary>
    public sealed class AnimationXml
    {
        [XmlElement("Frame")] public List<AnimationFrameXml> Frames { get; set; } = new();
    }

    /// <summary>内部 DTO：XML <c>&lt;Tile&gt;</c> 节点（单个瓦片定义）。</summary>
    public sealed class TileXml
    {
        [XmlAttribute("id")]
        public int Id { get; set; }

        [XmlAttribute("name")]
        public string Name { get; set; } = "";

        [XmlAttribute("tile_type")]
        public string TileType { get; set; } = "StaticTile";

        [XmlAttribute("texture")]
        public string TexturePath { get; set; } = "";

        [XmlAttribute("atlas")]
        public bool IsAtlas { get; set; }

        [XmlAttribute("atlas_tile_w")]
        public int AtlasTileW { get; set; }

        [XmlAttribute("atlas_tile_h")]
        public int AtlasTileH { get; set; }

        [XmlAttribute("atlas_spacing")]
        public int AtlasSpacing { get; set; }

        [XmlAttribute("atlas_interval")]
        public int AtlasIntervalMs { get; set; }

        [XmlAttribute("atlas_src")]
        public string AtlasSrc { get; set; } = "";

        /// <summary>可选动画定义；null/空 Frames → 静态瓦片，XmlSerializer 不输出节点。</summary>
        [XmlElement("Animation")]
        public AnimationXml? Animation { get; set; }
    }

    /// <summary>
    /// 内部 DTO：XML <c>&lt;Data&gt;</c> 节点，实现 <see cref="IXmlSerializable"/> 以匹配
    /// 编辑器"cols/rows 属性 + 空格分隔数字文本内容"的序列化格式。
    /// <para>空瓦片值为 -1（与编辑器约定一致）；翻译为 TileMapData 时转成 0。</para>
    /// </summary>
    public sealed class DataXml : IXmlSerializable
    {
        int[,]? _grid;

        [XmlIgnore]
        public int Cols { get; private set; }

        [XmlIgnore]
        public int Rows { get; private set; }

        [XmlIgnore]
        public int[,] Grid => _grid ?? new int[0, 0];

        [XmlIgnore]
        public string Content { get; private set; } = "";

        public XmlSchema? GetSchema() => null;

        public void ReadXml(XmlReader reader)
        {
            int cols = int.TryParse(reader.GetAttribute("cols"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) ? c : 0;
            int rows = int.TryParse(reader.GetAttribute("rows"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ? r : 0;
            Content = reader.ReadElementContentAsString() ?? "";


            // 与编辑器 TileMapXmlDto.ReadXml 完全一致的 flat-token 策略，
            // 避免 <Data> 文本是一整行时 Split("\n") 导致只读取 row 0，其余 rows 残留默认值 0
            // （引擎空瓦片语义：-1 表示空，在 XmlMapLoader.Construct 中翻译为 TileMapData 的 id=0 空格）
            var tokens = Content.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (cols == 0 && rows == 0)
            {
                cols = tokens.Length > 0 ? (int)Math.Ceiling(Math.Sqrt(tokens.Length)) : 12;
                rows = tokens.Length > 0 ? (tokens.Length + cols - 1) / cols : 12;
            }
            else if (cols == 0)
            {
                cols = rows > 0 && tokens.Length > 0 ? (tokens.Length + rows - 1) / rows : 12;
            }
            else if (rows == 0)
            {
                rows = cols > 0 && tokens.Length > 0 ? (tokens.Length + cols - 1) / cols : 12;
            }
            cols = Math.Max(1, cols);
            rows = Math.Max(1, rows);
            Cols = cols;
            Rows = rows;
            _grid = new int[cols, rows];
            // 默认值 -1（空瓦片），避免残留 new int[,] 默认 0 与 XmlMapLoader 中 id=0 语义冲突
            for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
                Grid[x, y] = -1;

            int total = Math.Min(tokens.Length, cols * rows);
            for (int i = 0; i < total; i++)
            {
                int y = i / cols;
                int x = i % cols;
                Grid[x, y] = int.TryParse(tokens[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : -1;
            }

        }
        public void WriteXml(XmlWriter writer)
        {
            writer.WriteAttributeString("cols", Cols.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("rows", Rows.ToString(CultureInfo.InvariantCulture));
            writer.WriteString(Content);
        }
    }
}
