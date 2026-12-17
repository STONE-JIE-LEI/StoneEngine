using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using StoneEngine.Tilemap;
using StoneEngine.TilemapEditor.Models;

namespace StoneEngine.TilemapEditor.IO;

/// <summary>
///  读写 .xml 瓦片地图源文件。
///  <para>输出格式与引擎 <c>StoneEngine.Tilemap.XmlParsing.XmlMapLoader</c> 反序列化的契约一致。</para>
///  <para>EditorTileMap（域模型） ↔ TileMapXmlDto（序列化 DTO）双向转换。</para>
/// </summary>
public static class TileMapXmlSerializer
{
    private static readonly XmlSerializer Serializer = new(typeof(TileMapXmlDto));
    private static readonly XmlSerializerNamespaces DefaultNamespaces = BuildNamespaces();

    private static XmlSerializerNamespaces BuildNamespaces()
    {
        var ns = new XmlSerializerNamespaces();
        // 显式声明 xsi/xsd 前缀，匹配示例 XML 输出
        ns.Add("xsi", "http://www.w3.org/2001/XMLSchema-instance");
        ns.Add("xsd", "http://www.w3.org/2001/XMLSchema");
        return ns;
    }

    /// <summary>域模型 → DTO。</summary>
    public static TileMapXmlDto ToDto(EditorTileMap map)
    {
        var dto = new TileMapXmlDto
        {
            CenterReference = map.CenterReference.ToString(),
            CenterScope = map.CenterScope.ToString(),
            Layers = new List<LayerXmlDto>(),
        };
        foreach (var layer in map.GetLayersOrderedByDepth())
        {
            var layerDto = new LayerXmlDto
            {
                Depth = layer.Depth,
                Origin = layer.Origin ?? "",
                OffsetUnit = layer.OffsetUnit.ToString(),
                Name = layer.Name ?? "",
                // 掩码写入独立的 mask 属性（逗号分隔枚举名）；UserTag 写入独立的 Tag 属性（原样往返）。
                // 两者互不影响：编辑掩码不会污染 UserTag，反之亦然。
                Mask = EditorLayer.MaskToTag(layer.Mask),
                Tag = layer.Tag ?? "",
                GridWidth = layer.GridWidth,
                GridHeight = layer.GridHeight,
                Tileset = new TilesetXmlDto
                {
                    Tiles = layer.Tiles.Select(t =>
                    {
                        var tDto = new TileXmlDto
                        {
                            Id = t.Id,
                            Name = t.Name ?? "",
                            // tile_type 自动：动画主控瓦片 AnimatedTile；其余 StaticTile / 用户指定
                            TileType = t.IsAnimated
                                ? "AnimatedTile"
                                : (string.IsNullOrEmpty(t.TileType) ? "StaticTile" : t.TileType),
                            TexturePath = t.TexturePath ?? "",
                        // 图集属性（全部非默认才写；bool 默认 false XmlSerializer 默认省略也没事）
                        IsAtlasBased    = t.IsAtlasBased,
                        AtlasSourcePath = t.AtlasSourcePath,
                        AtlasTileWidth  = t.AtlasTileWidth,
                        AtlasTileHeight = t.AtlasTileHeight,
                        AtlasSpacing    = t.AtlasSpacing,
                        AtlasIntervalMs = t.AtlasIntervalMs,
                        };
                        // 仅动画主控瓦片（Frames 非空）序列化 <Animation>，避免写空节点
                        if (t.IsAnimated && t.Animation != null)
                        {
                            tDto.Animation = new AnimationXmlDto();
                            foreach (var f in t.Animation.Frames)
                                tDto.Animation.Frames.Add(new AnimationFrameXmlDto
                                {
                                    TileId = f.TileId,
                                    DurationMs = Math.Max(1, f.DurationMs),
                                });
                        }
                        return tDto;
                    }).ToList(),
                },
                Data = new DataXmlDto(),
            };
            // 用网格数据填充 Data 内容
            var grid = layer.Grid;
            layerDto.Data.SetGrid(grid.Data, grid.Cols, grid.Rows);
            dto.Layers.Add(layerDto);
        }
        return dto;
    }

    /// <summary>DTO → 域模型（含缩略图加载）。</summary>
    public static EditorTileMap FromDto(TileMapXmlDto dto)
    {
        var map = new EditorTileMap
        {
            CenterReference = ParseEnum(dto.CenterReference, TileMapCenterReference.LayerGrid),
            CenterScope = ParseEnum(dto.CenterScope, TileMapCenterScope.PerLayer),
        };
        // 取第一个非零 grid_width/grid_height 作为 map 级
        var first = dto.Layers.FirstOrDefault(l => l.GridWidth > 0);
        if (first != null)
        {
            map.GridWidth = first.GridWidth;
            map.GridHeight = first.GridHeight;
        }

        foreach (var layerDto in dto.Layers.OrderBy(l => l.Depth))
        {
            // 优先用独立的 mask 属性；旧文件可能仍把掩码写在 Tag 中，需拆分兼容：
            // 有效枚举名 → 掩码，其余 token → UserTag。
            (TileLayerMask loadMask, string loadTag) = string.IsNullOrWhiteSpace(layerDto.Mask)
                ? SplitLegacyTag(layerDto.Tag)
                : (EditorLayer.ParseMask(layerDto.Mask), layerDto.Tag ?? "");

            var layer = new EditorLayer
            {
                Name = string.IsNullOrEmpty(layerDto.Name) ? "Tile Layer" : layerDto.Name,
                Depth = layerDto.Depth,
                Origin = string.IsNullOrEmpty(layerDto.Origin) ? "(0,0)" : layerDto.Origin,
                OffsetUnit = ParseEnum(layerDto.OffsetUnit, TileLayerOffsetUnit.Pixels),
                GridWidth = layerDto.GridWidth > 0 ? layerDto.GridWidth : map.GridWidth,
                GridHeight = layerDto.GridHeight > 0 ? layerDto.GridHeight : map.GridHeight,
                Tag = loadTag,
                Mask = loadMask,
            };

            // 瓦片定义 + 缩略图加载
            foreach (var t in layerDto.Tileset.Tiles)
            {
                var tile = new EditorTile
                {
                    Id = t.Id,
                    Name = t.Name ?? "",
                    TileType = string.IsNullOrEmpty(t.TileType) ? "StaticTile" : t.TileType,
                    TexturePath = t.TexturePath ?? "",
                    IsAtlasBased    = t.IsAtlasBased,
                    AtlasSourcePath = t.AtlasSourcePath,
                    AtlasTileWidth  = t.AtlasTileWidth,
                    AtlasTileHeight = t.AtlasTileHeight,
                    AtlasSpacing    = t.AtlasSpacing,
                    AtlasIntervalMs = t.AtlasIntervalMs,
                };
                // DTO Animation -> EditorTileAnimation：Frames 非空才还原
                if (t.Animation != null && t.Animation.Frames.Count > 0)
                {
                    var anim = new EditorTileAnimation();
                    foreach (var f in t.Animation.Frames)
                        anim.Frames.Add(new EditorTileAnimationFrame
                        {
                            TileId = f.TileId,
                            DurationMs = Math.Max(1, f.DurationMs),  // 0 或负数兜底 1ms，防除零
                        });
                    tile.Animation = anim;
                }
                tile.EnsureThumbnailLoaded();
                layer.Tiles.Add(tile);
            }

            // 数据网格
            int cols = layerDto.Data.Cols > 0 ? layerDto.Data.Cols : 12;
            int rows = layerDto.Data.Rows > 0 ? layerDto.Data.Rows : 12;
            var grid = new EditorTileGrid(cols, rows);
            for (int x = 0; x < Math.Min(cols, layerDto.Data.Grid.GetLength(0)); x++)
            for (int y = 0; y < Math.Min(rows, layerDto.Data.Grid.GetLength(1)); y++)
                grid[x, y] = layerDto.Data.Grid[x, y];
            layer.Grid = grid;

            map.Layers.Add(layer);
        }

        map.ActiveLayer = map.Layers.FirstOrDefault();
        map.IsDirty = false;
        return map;
    }

    /// <summary>保存为 .xml 文件（UTF-8 BOM，缩进格式化）。</summary>
    public static void Save(EditorTileMap map, string path)
    {
        var dto = ToDto(map);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var sw = new StreamWriter(fs, new UTF8Encoding(true));
        using var xw = XmlWriter.Create(sw, new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "  ",
            Encoding = new UTF8Encoding(true),
            OmitXmlDeclaration = false,
        });
        Serializer.Serialize(xw, dto, DefaultNamespaces);
    }

    /// <summary>序列化为字节数组（.setmx 导出用）。</summary>
    public static byte[] ToBytes(EditorTileMap map)
    {
        var dto = ToDto(map);
        using var ms = new MemoryStream();
        using var xw = XmlWriter.Create(ms, new XmlWriterSettings
        {
            Indent = false,
            OmitXmlDeclaration = false,
            Encoding = new UTF8Encoding(false),
        });
        Serializer.Serialize(xw, dto, DefaultNamespaces);
        return ms.ToArray();
    }

    /// <summary>从 .xml 文件加载。</summary>
    public static EditorTileMap Load(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var xr = XmlReader.Create(fs, new XmlReaderSettings
        {
            CloseInput = false,
            IgnoreWhitespace = true,
        });
        var dto = (TileMapXmlDto?)Serializer.Deserialize(xr)
            ?? throw new InvalidDataException("瓦片地图 XML 解析失败：未识别的内容。");
        return FromDto(dto);
    }

    /// <summary>
    ///  旧式兼容：把单个 <c>Tag</c> 字符串拆成「掩码 + 用户标签」两部分。
    ///  有效 <see cref="TileLayerMask"/> 枚举名（Render/Collision/...）归入掩码，其余 token 作为 UserTag 原样保留。
    /// </summary>
    private static (TileLayerMask Mask, string UserTag) SplitLegacyTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return (TileLayerMask.Render, "");
        TileLayerMask mask = TileLayerMask.None;
        var custom = new List<string>();
        foreach (var p in tag.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var t = p.Trim();
            if (t.Length == 0) continue;
            if (Enum.TryParse<TileLayerMask>(t, true, out var flag))
                mask |= flag;
            else
                custom.Add(t);
        }
        return (mask == TileLayerMask.None ? TileLayerMask.Render : mask, string.Join(",", custom));
    }

    /// <summary>枚举名（大小写不敏感）解析，失败回退默认值。</summary>
    private static T ParseEnum<T>(string? s, T fallback) where T : struct, Enum
    {
        if (!string.IsNullOrWhiteSpace(s) && Enum.TryParse<T>(s.Trim(), true, out var v))
            return v;
        return fallback;
    }
}
