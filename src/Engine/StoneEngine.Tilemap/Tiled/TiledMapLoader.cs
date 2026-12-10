using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Resources;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StoneEngine.Tilemap.Tiled
{
    /// <summary>
    /// 加载 Tiled 地图编辑器导出的 JSON（.tmj/.json），产出格式无关的 <see cref="TileMapData"/>。
    /// <para>仅解析数据（不加载纹理）；瓦片集纹理由 <see cref="TileMap.LoadContent"/> 负责。
    /// tileset image 相对路径按 .json 所在目录解析（对标 AtlasLoader 的 jsonDir 拼接）。</para>
    /// <para>首版仅支持 Tiled 默认导出的 int[] 数组格式 <c>data</c> 字段；
    /// base64 编码（encoding/compression）作为扩展位，首版不实现。</para>
    /// </summary>
    public sealed class TiledMapLoader : IAssetLoader<TileMapData>
    {
        /// <summary>后台 IO：读取 JSON 字节（对标 AtlasLoader.LoadBytes）。</summary>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>JSON 字节。</returns>
        public byte[] LoadBytes(ResourceContext ctx) =>
            ResourceHelper.LoadBytes(ctx.Uri, ctx.BaseDirectory, ctx.ResAssembly);

        /// <summary>
        /// 主线程构造：解析 JSON → 填充 <see cref="TileMapData"/>（纯数据，不加载纹理）。
        /// </summary>
        /// <param name="raw">JSON 字节。</param>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>瓦片地图数据。</returns>
        public TileMapData Construct(byte[] raw, ResourceContext ctx)
        {
            // 跳过可能存在的 UTF-8 BOM（EF BB BF）——嵌入资源或 Tiled 编辑器导出的 JSON 常带 BOM，
            // JsonSerializer.Deserialize(ReadOnlySpan<byte>) 不会自动跳过，会导致 '0xEF' 非法起始字节错误。
            ReadOnlySpan<byte> span = raw;
            if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
                span = span[3..];

            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var json = JsonSerializer.Deserialize<TiledMapJson>(span, opts)
                ?? throw new InvalidDataException("Tiled JSON 解析失败");

            var data = new TileMapData
            {
                Width = json.width,
                Height = json.height,
                TileWidth = json.tilewidth,
                TileHeight = json.tileheight,
                Orientation = json.orientation switch
                {
                    "isometric" => TileMapOrientation.Isometric,
                    "staggered" => TileMapOrientation.Staggered,
                    _ => TileMapOrientation.Orthogonal
                },
                BackgroundColor = ParseColor(json.backgroundcolor)
            };

            // tileset 图片相对路径解析（对标 AtlasLoader 的 jsonDir + imageFile 拼接）
            string jsonDir = ResolveBaseDirectory(ctx.Uri);
            foreach (var ts in json.tilesets)
            {
                string imgSrc = ts.image?.source ?? "";
                string imageUri = string.IsNullOrEmpty(jsonDir) ? imgSrc : jsonDir + "/" + imgSrc;
                var tsData = new TilesetData
                {
                    Name = ts.name,
                    FirstGid = ts.firstgid,
                    TileWidth = ts.tilewidth,
                    TileHeight = ts.tileheight,
                    Spacing = ts.spacing,
                    Margin = ts.margin,
                    TileCount = ts.tilecount,
                    Columns = ts.columns,
                    ImageUri = imageUri,
                    ImageWidth = ts.image?.width ?? ts.imagewidth,
                    ImageHeight = ts.image?.height ?? ts.imageheight
                };
                ParseTileCollisionProfiles(ts, tsData);
                data.Tilesets.Add(tsData);
            }

            // 仅取 type=="tilelayer" 的层（忽略 objectgroup/imagelayer/group）
            foreach (var lyr in json.layers.Where(l => l.type == "tilelayer"))
            {
                data.Layers.Add(new TileLayerData
                {
                    Name = lyr.name,
                    Width = lyr.width,
                    Height = lyr.height,
                    Data = lyr.data.ToArray(),
                    Opacity = lyr.opacity,
                    Visible = lyr.visible,
                    OffsetX = lyr.offsetx,
                    OffsetY = lyr.offsety
                });
            }
            return data;
        }

        /// <summary>释放（纯数据无 GPU 资源，空实现）。</summary>
        /// <param name="asset">瓦片地图数据。</param>
        public void Release(TileMapData asset) { }

        // —— helpers ——

        /// <summary>
        /// 解析瓦片集的 <c>tiles[].properties</c> 为碰撞剖面（写入 <see cref="TilesetData.TileCollisionProfiles"/>）。
        /// <para>属性名约定（全部大小写不敏感、可任意子集）：</para>
        /// <list type="bullet">
        /// <item><c>collision</c>(string)：<c>box|none|slope45up_r|slope45up_l|slope22upr_low|slope22upr_high|slope22upl_low|slope22upl_high|slab|platform|custom</c></item>
        /// <item><c>oneway</c>(bool/int)：单边碰撞（platform 形状隐含 true）。</item>
        /// <item><c>friction</c>/<c>restitution</c>(float)：材质覆盖。</item>
        /// <item><c>poly</c>(string)：归一化顶点 <c>"0,0 1,0.5 1,1 0,1"</c>（隐含 custom 形状，限凸多边形）。</item>
        /// </list>
        /// </summary>
        private static void ParseTileCollisionProfiles(TiledTilesetJson ts, TilesetData tsData)
        {
            if (ts.tiles == null || ts.tiles.Count == 0) return;
            Dictionary<int, TileCollisionProfile>? profiles = null;
            foreach (var tile in ts.tiles)
            {
                if (tile.properties == null || tile.properties.Count == 0) continue;
                var profile = BuildCollisionProfile(tile.properties);
                if (profile == null) continue;
                profiles ??= new Dictionary<int, TileCollisionProfile>();
                profiles[tile.id] = profile;
            }
            if (profiles != null)
                tsData.TileCollisionProfiles = profiles;
        }

        /// <summary>把属性列表聚合成剖面；无任何碰撞相关属性时返回 null。</summary>
        private static TileCollisionProfile? BuildCollisionProfile(List<TiledTilePropertyJson> props)
        {
            string? shapeStr = null;
            bool? oneWay = null;
            float? friction = null;
            float? restitution = null;
            Vector2[]? vertices = null;

            foreach (var p in props)
            {
                switch (p.name?.Trim().ToLowerInvariant())
                {
                    case "collision": shapeStr = AsString(p.value); break;
                    case "oneway": oneWay = AsBool(p.value); break;
                    case "friction": friction = AsFloat(p.value); break;
                    case "restitution": restitution = AsFloat(p.value); break;
                    case "poly": vertices = ParsePoly(AsString(p.value)); break;
                }
            }

            if (shapeStr == null && !oneWay.HasValue && !friction.HasValue && !restitution.HasValue && vertices == null)
                return null;

            var profile = new TileCollisionProfile();
            if (vertices != null)
            {
                profile.Shape = TileCollisionShape.Custom;
                profile.Vertices = vertices;
            }
            else if (shapeStr != null)
            {
                if (!TryParseShape(shapeStr, out TileCollisionShape parsed))
                    return null;   // 未识别的形状名：视为无剖面（不误生成默认盒覆盖）
                profile.Shape = parsed;
            }

            if (oneWay.HasValue) profile.OneWay = oneWay.Value;
            if (profile.Shape == TileCollisionShape.Platform) profile.OneWay = true;   // 平台隐含单边
            if (friction.HasValue) profile.Friction = friction.Value;
            if (restitution.HasValue) profile.Restitution = restitution.Value;
            return profile;
        }

        /// <summary>形状名 → 枚举（大小写不敏感，支持下划线/连字符省略）。</summary>
        private static bool TryParseShape(string s, out TileCollisionShape shape)
        {
            switch (s.Trim().ToLowerInvariant().Replace("-", "").Replace("_", ""))
            {
                case "box": shape = TileCollisionShape.Box; return true;
                case "none": shape = TileCollisionShape.None; return true;
                case "slope45upr": case "slope45r": shape = TileCollisionShape.Slope45UpR; return true;
                case "slope45upl": case "slope45l": shape = TileCollisionShape.Slope45UpL; return true;
                case "slope22uprlow": shape = TileCollisionShape.Slope22UpR_Low; return true;
                case "slope22uprhigh": shape = TileCollisionShape.Slope22UpR_High; return true;
                case "slope22upllow": shape = TileCollisionShape.Slope22UpL_Low; return true;
                case "slope22uplhigh": shape = TileCollisionShape.Slope22UpL_High; return true;
                case "slab": case "halfslab": shape = TileCollisionShape.HalfSlab; return true;
                case "platform": shape = TileCollisionShape.Platform; return true;
                case "custom": shape = TileCollisionShape.Custom; return true;
                default: shape = TileCollisionShape.Box; return false;
            }
        }

        /// <summary>"0,0 1,0.5 1,1 0,1" → 归一化顶点数组；格式非法返回 null。</summary>
        private static Vector2[]? ParsePoly(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            var parts = s.Split(new[] { ' ', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return null;   // 多边形至少 3 顶点
            var verts = new Vector2[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                var xy = parts[i].Split(',');
                if (xy.Length != 2 ||
                    !float.TryParse(xy[0].Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float x) ||
                    !float.TryParse(xy[1].Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float y))
                    return null;
                verts[i] = new Vector2(x, y);
            }
            return verts;
        }

        /// <summary>属性值 → 字符串（Tiled 的 value 实际为 JsonElement，按 ValueKind 宽松转换）。</summary>
        private static string? AsString(object? v) => v switch
        {
            null => null,
            string s => s,
            JsonElement e => e.ValueKind switch
            {
                JsonValueKind.String => e.GetString(),
                JsonValueKind.Number => e.GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null
            },
            _ => v.ToString()
        };

        /// <summary>属性值 → bool（true/false、"true"/"1"、非零数）。</summary>
        private static bool? AsBool(object? v) => v switch
        {
            null => null,
            bool b => b,
            JsonElement e => e.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number => e.GetDouble() != 0,
                JsonValueKind.String => bool.TryParse(e.GetString(), out var b) ? b
                    : (e.GetString() == "1" ? true : null),
                _ => null
            },
            _ => null
        };

        /// <summary>属性值 → float（Number 或可解析字符串，不变文化）。</summary>
        private static float? AsFloat(object? v) => v switch
        {
            null => null,
            JsonElement e => e.ValueKind switch
            {
                JsonValueKind.Number => (float)e.GetDouble(),
                JsonValueKind.String => float.TryParse(e.GetString(),
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : null,
                _ => null
            },
            _ => null
        };

        /// <summary>取 uri 所在目录（对标 AtlasLoader.Construct 的同名逻辑）。</summary>
        /// <param name="uri">资源标识。</param>
        /// <returns>目录路径（无目录返回空串）。</returns>
        private static string ResolveBaseDirectory(string uri)
        {
            if (string.IsNullOrEmpty(uri) || uri.StartsWith("res", StringComparison.OrdinalIgnoreCase))
                return "";
            var dir = Path.GetDirectoryName(uri)?.Replace('\\', '/');
            return string.IsNullOrEmpty(dir) ? "" : dir;
        }

        /// <summary>"#RRGGBB" → Color？；null/空返回 null。</summary>
        /// <param name="hex">颜色十六进制串。</param>
        /// <returns>颜色；无法解析返回 null。</returns>
        private static Color? ParseColor(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return null;
            string s = hex.TrimStart('#');
            if (s.Length == 6)
                return new Color(Convert.ToByte(s.Substring(0, 2), 16),
                                 Convert.ToByte(s.Substring(2, 2), 16),
                                 Convert.ToByte(s.Substring(4, 2), 16));
            if (s.Length == 8)
                return new Color(Convert.ToByte(s.Substring(0, 2), 16),
                                 Convert.ToByte(s.Substring(2, 2), 16),
                                 Convert.ToByte(s.Substring(4, 2), 16),
                                 Convert.ToByte(s.Substring(6, 2), 16));
            return null;
        }
    }
}
