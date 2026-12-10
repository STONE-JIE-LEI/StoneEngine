using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Resources;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Serialization;

namespace StoneEngine.Tilemap.XmlParsing
{
    /// <summary>
    /// 加载 StoneEngine.TilemapEditor（瓦片地图编辑器）导出的 XML，产出格式无关的 <see cref="TileMapData"/>。
    /// <para>镜像 <see cref="Tiled.TiledMapLoader"/> 风格：LoadBytes 后台 IO，Construct 主线程构造纯数据，释放空实现。</para>
    /// <para>关键翻译策略（编辑器 XML 非图集 → TileMapData 图集兼容模型）：</para>
    /// <list type="bullet">
    /// <item>每层独立 Tileset：firstgid = 该层最小 tile id（保证非负）。★ <b>它并不保证各层互不冲突</b> ——
    ///   各层最小 id 通常都是 1，于是多层瓦片集的 firstgid 全是 1，"GID → 瓦片集"是<b>多义</b>的。
    ///   唯一的答案来源是图层自己：故建层时写死 <see cref="TileLayerData.TilesetName"/>（图层 ↔ 瓦片集显式绑定）。</item>
    /// <item>PerTileImageUris：{ localId → ImageUri }，localId = 原始 id - minId（即 gid - firstgid）</item>
    /// <item>网格 -1 → 0（空瓦片）；其余 id 保持（= gid）</item>
    /// <item>图层按 depth 升序（低 depth 先渲染）</item>
    /// </list>
    /// </summary>
    public sealed class XmlMapLoader : IAssetLoader<TileMapData>
    {
        /// <summary>后台 IO：读取 XML 字节（对标 AtlasLoader.LoadBytes）。</summary>
        public byte[] LoadBytes(ResourceContext ctx) =>
            ResourceHelper.LoadBytes(ctx.Uri, ctx.BaseDirectory, ctx.ResAssembly);

        /// <summary>
        /// 主线程构造：XmlSerializer 反序列化 → 翻译 Editor XML 模型为 <see cref="TileMapData"/>。
        /// </summary>
        /// <param name="raw">XML 字节。</param>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>格式无关的瓦片地图数据。</returns>
        public TileMapData Construct(byte[] raw, ResourceContext ctx)
        {
            using var ms = new MemoryStream(raw);
            using var xr = XmlReader.Create(ms, new XmlReaderSettings { CloseInput = false, IgnoreWhitespace = true });
            var serializer = new XmlSerializer(typeof(TileMapXml));
            var xml = (TileMapXml?)serializer.Deserialize(xr)
                ?? throw new InvalidDataException("Editor XML 解析失败：未识别的内容。");

            string xmlDir = ResolveBaseDirectory(ctx.Uri);

            var tileSizes = xml.Layers.Where(l => l.GridWidth > 0).Select(l => (w: l.GridWidth, h: l.GridHeight)).Distinct().ToList();
            int tileW = tileSizes.FirstOrDefault().w;
            int tileH = tileSizes.FirstOrDefault().h;
            if (tileW <= 0) tileW = 32;
            if (tileH <= 0) tileH = 32;

            var sortedLayers = xml.Layers.OrderBy(l => l.Depth).ToList();
            var result = new TileMapData
            {
                TileWidth = tileW,
                TileHeight = tileH,
                // ★ 朝向：XML 可选属性 orientation（枚举名，大小写不敏感）；缺省正交（老文件零迁移）。
                //   写死正交会让"编辑器 XML → .setmx"的导出链路把非正交地图静默抹平。
                Orientation = ParseEnum(xml.Orientation, TileMapOrientation.Orthogonal),
                BaseDirectory = xmlDir,
            };

            int mapW = 0, mapH = 0;
            string? xmlDirFull = string.IsNullOrEmpty(xmlDir) ? null : Path.GetFullPath(xmlDir);

            foreach (var layerXml in sortedLayers)
            {
                var tileList = layerXml.Tileset?.Tiles ?? new List<TileXml>();
                int minId = tileList.Count == 0 ? 1 : tileList.Min(t => t.Id);
                int maxId = tileList.Count == 0 ? 0 : tileList.Max(t => t.Id);

                int idOffset = 0;
                int firstGid = minId;
                if (minId <= 0)
                {
                    idOffset = (0 - minId) + 1;
                    firstGid = 1;
                }
                int tileCount = Math.Max(0, maxId - minId + 1) + idOffset;

                var perTile = new Dictionary<int, string>(tileList.Count);
                foreach (var t in tileList)
                {
                    int localId = t.Id - minId;
                    string uri = ResolveImageUri(t.TexturePath, xmlDirFull);
                    perTile[localId] = uri;
                }

                // —— 同步构建 Animations 字典（key = 主控瓦片 localId = t.Id - minId；与 PerTileImageUris key 完全一致）——
                Dictionary<int, TileAnimationData>? animsDict = null;
                foreach (var t in tileList)
                {
                    if (t.Animation == null || t.Animation.Frames.Count == 0) continue;
                    int masterLocalId = t.Id - minId;
                    int totalMs = 0;
                    var frames = new List<TileAnimationFrameData>(t.Animation.Frames.Count);
                    foreach (var f in t.Animation.Frames)
                    {
                        int dur = Math.Max(1, f.DurationMs);
                        int frameLocalId = f.TileId - minId;  // 帧的 localId 用同一套公式（idOffset=minId<=0 时仍成立）
                        frames.Add(new TileAnimationFrameData { LocalTileId = frameLocalId, DurationMs = dur });
                        totalMs += dur;
                    }
                    animsDict ??= new Dictionary<int, TileAnimationData>();
                    animsDict[masterLocalId] = new TileAnimationData { Frames = frames, TotalDurationMs = totalMs };
                }

                var tilesetData = new TilesetData
                {
                    Name = string.IsNullOrEmpty(layerXml.Name) ? $"Layer{layerXml.Depth}_Tileset" : $"{layerXml.Name}_Tileset",
                    FirstGid = firstGid,
                    TileWidth = tileW,
                    TileHeight = tileH,
                    TileCount = tileCount,
                    Columns = 1,
                    Spacing = 0,
                    Margin = 0,
                    PerTileImageUris = perTile,
                    Animations = animsDict,
                };
                result.Tilesets.Add(tilesetData);

                int cols = layerXml.Data.Cols;
                int rows = layerXml.Data.Rows;
                mapW = Math.Max(mapW, cols);
                mapH = Math.Max(mapH, rows);

                int[] data = new int[cols * rows];
                for (int y = 0; y < rows; y++)
                for (int x = 0; x < cols; x++)
                {
                    int originalId = (x < layerXml.Data.Grid.GetLength(0) && y < layerXml.Data.Grid.GetLength(1))
                        ? layerXml.Data.Grid[x, y]
                        : -1;
                    int gid = originalId == -1 ? 0 : (originalId + idOffset);
                    data[y * cols + x] = gid;
                }

                var off = ParseOrigin(layerXml.Origin);
                // 优先用独立的 mask 属性；旧文件没有该属性时，按旧式兼容：
                // 把 Tag（用户标签）拆成「有效枚举名 → 掩码」+「其余 token → UserTag」。
                TileLayerMask mask;
                string userTag;
                if (!string.IsNullOrWhiteSpace(layerXml.Mask))
                {
                    mask = ParseMask(layerXml.Mask);
                    userTag = layerXml.Tag ?? "";
                }
                else
                {
                    (mask, userTag) = SplitLegacyTag(layerXml.Tag);
                }
                result.Layers.Add(new TileLayerData
                {
                    Name = layerXml.Name ?? $"Layer{layerXml.Depth}",
                    Width = cols,
                    Height = rows,
                    Data = data,
                    Opacity = 1f,
                    Visible = true,
                    OffsetX = off.X,
                    OffsetY = off.Y,
                    FirstGid = firstGid,
                    Mask = mask,
                    UserTag = userTag,
                    OffsetUnit = ParseEnum(layerXml.OffsetUnit, TileLayerOffsetUnit.Pixels),
                    // ★ 图层 ↔ 瓦片集显式绑定：本加载器逐层建瓦片集，天然知道该层用哪个。
                    //   必须写上，否则"每层一个瓦片集、各层局部 GID 相同"（1,2,4 / 1,2）时，
                    //   引擎只能全局查找 ⇒ Ground 的 1/2 会被画成 Surface 的树/叶（用户实测）。
                    TilesetName = tilesetData.Name,
                });
            }

            result.Width = mapW;
            result.Height = mapH;
            result.CenterReference = ParseEnum(xml.CenterReference, TileMapCenterReference.LayerGrid);
            result.CenterScope = ParseEnum(xml.CenterScope, TileMapCenterScope.PerLayer);
            result.Tilesets.Sort((a, b) => a.FirstGid.CompareTo(b.FirstGid));
            return result;
        }

        /// <summary>释放（纯数据，无 GPU 资源，空实现）。</summary>
        public void Release(TileMapData asset) { }

        // —— helpers ——

        private static string ResolveBaseDirectory(string uri)
        {
            if (string.IsNullOrEmpty(uri) || uri.StartsWith("res", StringComparison.OrdinalIgnoreCase))
                return "";
            var dir = Path.GetDirectoryName(uri)?.Replace('\\', '/');
            return string.IsNullOrEmpty(dir) ? "" : dir;
        }

        private static string ResolveImageUri(string texturePath, string? xmlDirFull)
        {
            if (string.IsNullOrEmpty(texturePath)) return "";
            if (Path.IsPathRooted(texturePath) && xmlDirFull != null)
            {
                try
                {
                    Uri texUri = new Uri(texturePath);
                    Uri baseUri = new Uri(xmlDirFull.TrimEnd('/', '\\') + Path.DirectorySeparatorChar);
                    string rel = Uri.UnescapeDataString(baseUri.MakeRelativeUri(texUri).ToString());
                    if (!rel.StartsWith("..") || rel.Split(new[] { ".." }, StringSplitOptions.RemoveEmptyEntries).Length <= 3)
                        return rel.Replace('\\', '/');
                }
                catch { }
            }
            return texturePath.Replace('\\', '/');
        }

        /// <summary>将 XML Tag 字符串（逗号分隔的名称，如 "Collision,Event"）解析为 <see cref="TileLayerMask"/> 位标志。</summary>
        private static TileLayerMask ParseMask(string? tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return TileLayerMask.Render;
            TileLayerMask result = TileLayerMask.None;
            var parts = tag.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var p in parts)
            {
                if (Enum.TryParse<TileLayerMask>(p.Trim(), true, out var flag))
                    result |= flag;
            }
            return result == TileLayerMask.None ? TileLayerMask.Render : result;
        }

        /// <summary>
        ///  旧式兼容：把单个 <c>Tag</c> 字符串拆成「掩码 + 自定义用户标签」两部分。
        ///  <para>有效 <see cref="TileLayerMask"/> 枚举名（Render/Collision/...）归入掩码，其余 token 作为 UserTag 原样保留。</para>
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

        private static Vector2 ParseOrigin(string origin)
        {
            if (string.IsNullOrWhiteSpace(origin)) return Vector2.Zero;
            string s = origin.Trim();
            if (s.StartsWith("(") && s.EndsWith(")"))
            {
                string[] parts = s.Substring(1, s.Length - 2).Split(',');
                if (parts.Length == 2 &&
                    float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
                    float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
                    return new Vector2(x, y);
            }
            return Vector2.Zero;
        }

        private static T ParseEnum<T>(string? s, T fallback) where T : struct, Enum
        {
            if (!string.IsNullOrWhiteSpace(s) && Enum.TryParse<T>(s.Trim(), true, out var v))
                return v;
            return fallback;
        }
    }
}
