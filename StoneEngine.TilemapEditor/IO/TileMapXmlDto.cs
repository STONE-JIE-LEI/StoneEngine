using System.Globalization;
using System.Xml;
using System.Xml.Schema;
using System.Xml.Serialization;

namespace StoneEngine.TilemapEditor.IO;

#region Root / Layer / Tileset / Tile DTOs

/// <summary>
///  序列化 DTO：&lt;TileMap&gt; 根节点。镜像引擎 <c>EditorXmlMapSchema.TileMapXml</c>，
///  确保输出与 <c>XmlMapLoader</c> 反序列化的契约字节级一致。
/// </summary>
[XmlRoot("TileMap")]
public sealed class TileMapXmlDto
{
    [XmlAttribute("center_reference")]
    public string CenterReference { get; set; } = "LayerGrid";

    [XmlAttribute("center_scope")]
    public string CenterScope { get; set; } = "PerLayer";

    [XmlElement("Layer")]
    public List<LayerXmlDto> Layers { get; set; } = new();
}

/// <summary>序列化 DTO：&lt;Layer&gt; 节点。</summary>
public sealed class LayerXmlDto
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
    public TilesetXmlDto Tileset { get; set; } = new();

    [XmlElement("Data")]
    public DataXmlDto Data { get; set; } = new();
}

/// <summary>序列化 DTO：&lt;Tileset&gt; 节点（当前层的 Tile 集合）。</summary>
public sealed class TilesetXmlDto
{
    [XmlElement("Tile")]
    public List<TileXmlDto> Tiles { get; set; } = new();
}

/// <summary>序列化 DTO：&lt;Frame tileid="N" duration="ms"/&gt; 动画帧节点。</summary>
public sealed class AnimationFrameXmlDto
{
    [XmlAttribute("tileid")] public int TileId { get; set; }
    [XmlAttribute("duration")] public int DurationMs { get; set; } = 200;
}

/// <summary>序列化 DTO：&lt;Animation&gt; 动画子节点（内含多个 Frame）。</summary>
public sealed class AnimationXmlDto
{
    [XmlElement("Frame")] public List<AnimationFrameXmlDto> Frames { get; set; } = new();
}

/// <summary>序列化 DTO：&lt;Tile&gt; 节点（单个瓦片定义）。</summary>
public sealed class TileXmlDto
{
    [XmlAttribute("id")]
    public int Id { get; set; }

    [XmlAttribute("name")]
    public string Name { get; set; } = "";

    [XmlAttribute("tile_type")]
    public string TileType { get; set; } = "StaticTile";

    [XmlAttribute("texture")]
    public string TexturePath { get; set; } = "";

    
    [XmlAttribute("atlas")]            public bool    IsAtlasBased     { get; set; }
    [XmlAttribute("atlas_src")]        public string? AtlasSourcePath   { get; set; }
    [XmlAttribute("atlas_tile_w")]     public int     AtlasTileWidth    { get; set; } = 16;
    [XmlAttribute("atlas_tile_h")]     public int     AtlasTileHeight   { get; set; } = 16;
    [XmlAttribute("atlas_spacing")]    public int     AtlasSpacing      { get; set; } = 0;
    [XmlAttribute("atlas_interval")]   public int     AtlasIntervalMs   { get; set; } = 200;
/// <summary>可选动画定义；null/空 Frames 表示静态瓦片，不写 XML 节点。</summary>
    [XmlElement("Animation")]
    public AnimationXmlDto? Animation { get; set; }
}

#endregion

/// <summary>
///  序列化 DTO：&lt;Data&gt; 节点，实现 <see cref="IXmlSerializable"/> 以匹配引擎
///  <c>EditorXmlMapSchema.DataXml</c> 的"cols/rows 属性 + 空格分隔文本"格式。
///  <para>空瓦片值为 -1（与引擎约定一致）。</para>
/// </summary>
public sealed class DataXmlDto : IXmlSerializable
{
    private int[,]? _grid;

    [XmlIgnore]
    public int Cols { get; private set; }

    [XmlIgnore]
    public int Rows { get; private set; }

    [XmlIgnore]
    public int[,] Grid => _grid ?? new int[0, 0];

    [XmlIgnore]
    public string Content { get; private set; } = "";

    /// <summary>用网格数据初始化（写 XML 时用）。</summary>
    public void SetGrid(int[,] grid, int cols, int rows)
    {
        Cols = cols;
        Rows = rows;
        _grid = grid;
        Content = BuildContent(grid, cols, rows);
    }

    private static string BuildContent(int[,] grid, int cols, int rows)
    {
        var sb = new System.Text.StringBuilder(cols * rows * 4);
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                sb.Append(grid[x, y].ToString(CultureInfo.InvariantCulture));
                sb.Append(' ');
            }
            sb.Append(' ');
        }
        return sb.ToString();
    }

    public XmlSchema? GetSchema() => null;

    public void ReadXml(XmlReader reader)
    {
        int cols = int.TryParse(reader.GetAttribute("cols"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) ? c : 0;
        int rows = int.TryParse(reader.GetAttribute("rows"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ? r : 0;
        Content = reader.ReadElementContentAsString() ?? "";


        // 关键：<Data> 内容是"行优先 + 空格分隔"的扁平 token 流（无论换行分隔与否），
        // 与引擎 StoneEngine.Tilemap.XmlParsing.EditorXmlMapSchema.DataXml 读取规则一致。
        // 绝对不要按 \r\n Split() → lines 再按行号映射 → XML Indent 后 <Data> 文本常常是一整行。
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
        // 默认值 = -1（空瓦片），避免未赋值格残留 C# int[*,*] 的默认 0 与真实 id=0 混淆
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < cols; x++)
            Grid[x, y] = -1;

        // 行优先扁平顺序填充：i = y * cols + x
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
