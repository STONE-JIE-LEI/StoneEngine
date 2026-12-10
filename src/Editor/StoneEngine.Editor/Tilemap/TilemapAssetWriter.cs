using System;
using System.Collections.Generic;
using System.IO;
using StoneEngine.Core;
using StoneEngine.Tilemap;
using StoneEngine.Tilemap.Chunking;
using StoneEngine.Tilemap.Setmx;
using StoneEngine.Tilemap.XmlParsing;

namespace StoneEngine.Editor.Tilemap
{
    /// <summary>
    /// <b>瓦片地图资产的读写策略</b>：编辑/保存的前置检查、原子写回、新建地图、添加瓦片集。
    /// <para>
    /// ★ 写回<b>必须</b>用 <see cref="SetmxChunkWriter.Write(TileMap, string, bool)"/>（v6/v7 分块）：
    /// 旧的整体写出器 <c>SetmxWriter.Write(TileMapData, …)</c> 在"源数据已被释放"（分块模式默认行为，
    /// <c>TileMap.SetData</c> 会 <c>ReleaseSourceData</c>）时<b>直接抛异常</b>；
    /// 而 v6 写出器逐块读 <c>ChunkedTileGrid</c>，并持久化
    /// 头（尺寸/单瓦片尺寸/朝向/居中/块边长）+ 瓦片集 + 图层（Name/Opacity/Visible/Offset/FirstGid/Mask/UserTag/OffsetUnit）。
    /// </para>
    /// <para>
    /// ★ <b>流式分块（Streaming）禁止编辑与保存</b>：v6 写出器对未装载块按"空块"写出
    /// （<c>SetmxChunkWriter</c> 注释原话），在流式模式下保存会<b>静默丢掉</b>相机范围外的瓦片。
    /// 常驻（Resident，引擎默认）模式下全部块都在内存，安全。
    /// </para>
    /// </summary>
    public static class TilemapAssetWriter
    {
        /// <summary>
        /// 能否<b>绘制</b>：需要已装载的地图数据 + 非常驻流式 + 块边长一致。
        /// </summary>
        /// <param name="map">实况瓦片地图（可为 null）。</param>
        /// <param name="reason">不可绘制的原因（可绘制时为空串）。</param>
        public static bool CanPaint(TileMap? map, out string reason)
        {
            reason = string.Empty;
            if (map == null) { reason = "找不到实况 TileMap 节点（场景未装载？）"; return false; }
            if (map.Data == null) { reason = "该节点还没有地图数据：请先「新建地图…」或绑定 .setmx"; return false; }

            if (map.Chunking.Enabled && map.Chunking.Mode == ChunkingMode.Streaming)
            {
                reason = "地图为「流式分块」：编辑/保存会丢失相机范围外的瓦片。请先「重载为常驻」。";
                return false;
            }
            if (LayerChunkSizeMismatch(map, out string mismatch))
            {
                reason = mismatch;
                return false;
            }
            return true;
        }

        /// <summary>能否<b>写回原资产</b>：<see cref="CanPaint"/> + 已绑定资产名。</summary>
        /// <param name="map">实况瓦片地图。</param>
        /// <param name="assetName">节点上的地图数据资产名（Content 相对去扩展名）。</param>
        /// <param name="reason">不可写回的原因。</param>
        public static bool CanSaveToAsset(TileMap? map, string? assetName, out string reason)
        {
            if (!CanPaint(map, out reason)) return false;
            if (string.IsNullOrWhiteSpace(assetName))
            {
                reason = "尚未绑定地图资产：请用「另存为…」选一个 .setmx";
                return false;
            }
            return true;
        }

        /// <summary>各图层块边长是否与地图块边长一致（不一致写出器会抛）。</summary>
        /// <param name="map">实况瓦片地图。</param>
        /// <param name="reason">不一致原因。</param>
        public static bool LayerChunkSizeMismatch(TileMap map, out string reason)
        {
            reason = string.Empty;
            var data = map?.Data;
            if (data == null) return false;
            for (int i = 0; i < map!.Layers.Count; i++)
            {
                var cg = map.Layers[i].ChunkedGrid;
                if (cg == null) continue;
                if (cg.ChunkSize != data.ChunkSize)
                {
                    reason = $"图层「{map.Layers[i].Data.Name}」块边长 {cg.ChunkSize} 与地图 {data.ChunkSize} 不一致，无法写出";
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// <b>写回资产</b>（临时文件 + 替换，避免写坏原文件）。
        /// </summary>
        /// <param name="map">实况瓦片地图。</param>
        /// <param name="targetPath">目标 .setmx 绝对路径。</param>
        /// <param name="useRle">是否启用块级 RLE（默认关，保持与既有资产一致的体积/可读性）。</param>
        /// <returns>错误信息；成功返回 null。</returns>
        public static string? SaveToAsset(TileMap map, string targetPath, bool useRle = false)
        {
            if (string.IsNullOrWhiteSpace(targetPath)) return "目标路径为空";
            if (!CanPaint(map, out string reason)) return reason;

            // ★ 写盘前把"推算出来的列数"固化进瓦片集数据：老 XML 导出的 `.setmx` 里 `Columns` 恒为 1，
            //   运行时靠 `Tileset.EffectiveColumns` 兜住了，但**别的消费方**（WinForms 瓦片地图编辑器、
            //   Tiled 等）只读文件里的 Columns ⇒ 会把 2×2 图集当单列竖排显示。
            //   只修 `Columns <= 1` 的（作者显式写过的值一律不动），Per-Tile 模式跳过。
            //   ⚠ 必须遍历 `map.Data.Tilesets`（文件里的权威列表）；运行时 `map.Tilesets` 由渲染器
            //     装载时填充，无头/未渲染时是空的（踩过：遍历它等于什么都没做）。
            var runtimeTilesets = map.Tilesets;
            foreach (var ts in map.Data.Tilesets)
            {
                if (ts.PerTileImageUris != null && ts.PerTileImageUris.Count > 0) continue;
                if (ts.Columns > 1) continue;
                int textureWidth = 0;
                foreach (var rt in runtimeTilesets)
                {
                    if (rt.FirstGid != ts.FirstGid) continue;
                    textureWidth = rt.Texture?.Width ?? 0;
                    break;
                }
                int effective = StoneEngine.Tilemap.Tileset.ResolveColumns(ts, textureWidth);
                if (effective > 1) ts.Columns = effective;
            }

            string tmp = targetPath + ".tmp";
            try
            {
                string? dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                SetmxChunkWriter.Write(map, tmp, useRle);

                if (File.Exists(targetPath)) File.Replace(tmp, targetPath, null);
                else File.Move(tmp, targetPath);
                return null;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* 清理失败不影响结论 */ }
                return $"写入失败（{ex.GetType().Name}: {ex.Message}）";
            }
        }

        /// <summary>
        /// 构造一张<b>空白地图数据</b>（单层、全空、常驻分块）。
        /// </summary>
        /// <param name="width">宽（格）。</param>
        /// <param name="height">高（格）。</param>
        /// <param name="tileWidth">单瓦片宽（像素）。</param>
        /// <param name="tileHeight">单瓦片高（像素）。</param>
        /// <param name="layerName">首层名。</param>
        /// <param name="chunkSize">块边长（须与运行时 <c>TileChunkingOptions.ChunkSize</c> 一致）。</param>
        /// <param name="baseDirectory">地图所在目录（瓦片集图片相对它解析）。</param>
        /// <summary>
        /// <b>改地图尺寸 / 单元格尺寸</b>（就地替换本节点的地图数据，保留原有内容中仍在范围内的部分）。
        /// <para>
        /// 取代旧 UI 的"新建地图并替换"：新建会把已画的内容全丢掉，而用户真正要的是"改大小再保存当前文件"。
        /// </para>
        /// </summary>
        /// <param name="map">实况地图。</param>
        /// <param name="width">新宽（格）。</param>
        /// <param name="height">新高（格）。</param>
        /// <param name="tileWidth">新单瓦片宽。</param>
        /// <param name="tileHeight">新单瓦片高。</param>
        /// <returns>错误信息；成功返回 null。</returns>
        public static string? ResizeMap(TileMap map, int width, int height, int tileWidth, int tileHeight)
        {
            if (map?.Data == null) return "没有地图数据";
            if (width <= 0 || height <= 0) return "地图尺寸必须大于 0";
            if (tileWidth <= 0 || tileHeight <= 0) return "单元格尺寸必须大于 0";
            var old = map.Data;
            if (old.Width == width && old.Height == height
                && old.TileWidth == tileWidth && old.TileHeight == tileHeight) return null;

            // 逐层把仍在范围内的瓦片搬到新数据（越界部分丢弃；尺寸用小的情况等于裁剪）
            var newData = new TileMapData
            {
                Width = width,
                Height = height,
                TileWidth = tileWidth,
                TileHeight = tileHeight,
                Orientation = old.Orientation,
                CenterReference = old.CenterReference,
                CenterScope = old.CenterScope,
                ChunkSize = old.ChunkSize,
                BaseDirectory = old.BaseDirectory,
                Tilesets = old.Tilesets,
            };
            int copyW = Math.Min(old.Width, width);
            int copyH = Math.Min(old.Height, height);
            for (int layerIndex = 0; layerIndex < map.Layers.Count; layerIndex++)
            {
                var src = map.Layers[layerIndex].Data;
                var arr = new int[width * height];
                for (int y = 0; y < copyH; y++)
                    for (int x = 0; x < copyW; x++)
                        arr[y * width + x] = map.GetTile(layerIndex, x, y);
                newData.Layers.Add(new TileLayerData
                {
                    Name = src.Name,
                    Width = width,
                    Height = height,
                    Data = arr,
                    Visible = src.Visible,
                    Opacity = src.Opacity,
                    OffsetX = src.OffsetX,
                    OffsetY = src.OffsetY,
                    FirstGid = src.FirstGid,
                    Mask = src.Mask,
                    UserTag = src.UserTag,
                    OffsetUnit = src.OffsetUnit,
                    TilesetName = src.TilesetName,   // ★ 改尺寸不能丢"本层用哪个瓦片集"的绑定
                });
            }
            map.SetData(newData);
            return null;
        }
        public static TileMapData NewMapData(int width, int height, int tileWidth, int tileHeight,
            string layerName = "图层1", int chunkSize = 64, string? baseDirectory = null)
        {
            int w = Math.Max(1, width), h = Math.Max(1, height);
            var data = new TileMapData
            {
                Width = w,
                Height = h,
                TileWidth = Math.Max(1, tileWidth),
                TileHeight = Math.Max(1, tileHeight),
                ChunkSize = Math.Max(1, chunkSize),
                BaseDirectory = string.IsNullOrEmpty(baseDirectory) ? null : baseDirectory,
            };
            data.Layers.Add(new TileLayerData
            {
                Name = layerName,
                Width = w,
                Height = h,
                Data = new int[w * h],           // 全 0 = 全空
                Mask = TileLayerMask.Render,
            });
            return data;
        }

        /// <summary>
        /// <b>生成一张空白地图并写盘</b>（不绑定节点、不重载场景；绑定由调用方做）。
        /// <para>
        /// ★ 写盘在<b>临时 TileMap</b> 上完成：命名/磁盘/权限任何一步失败都不会碰到
        /// <paramref name="target"/> 已装载的地图数据（旧路径先 SetData 再写，失败会把节点留在半成品状态）。
        /// </para>
        /// <para>
        /// 本方法只依赖公开 API + 文件系统 ⇒ 可在 ConsoleVerify 里无头验证
        /// （编辑器 UI 侧只剩"写属性 + 重载"两行编排）。
        /// </para>
        /// </summary>
        /// <param name="target">目标地图（只读其分块边长；不会被修改）。</param>
        /// <param name="assetName">Content 相对资产名（可带 .setmx / 反斜杠）。</param>
        /// <param name="width">宽（格）。</param>
        /// <param name="height">高（格）。</param>
        /// <param name="tileWidth">单瓦片宽（像素）。</param>
        /// <param name="tileHeight">单瓦片高（像素）。</param>
        /// <param name="layerName">首层名（空则「图层1」）。</param>
        /// <param name="contentDir">工程 Content 目录。</param>
        /// <param name="overwrite">目标文件已存在时是否允许覆盖。</param>
        /// <param name="name">输出：规范化后的资产名。</param>
        /// <param name="fullPath">输出：目标 .setmx 绝对路径。</param>
        /// <returns>错误信息；成功返回 null。</returns>
        public static string? CreateBlankAsset(TileMap? target, string? assetName, int width, int height,
            int tileWidth, int tileHeight, string? layerName, string? contentDir, bool overwrite,
            out string name, out string fullPath)
        {
            name = string.Empty;
            fullPath = string.Empty;
            if (target == null) return "目标 TileMap 节点不存在";
            if (width <= 0 || height <= 0) return "地图尺寸必须大于 0";
            if (tileWidth <= 0 || tileHeight <= 0) return "单元格尺寸必须大于 0";
            long cells = (long)width * height;
            if (cells > MaxBlankMapCells)
                return $"地图过大（{width}×{height} = {cells} 格，上限 {MaxBlankMapCells} 格）";

            string? nameError = ValidateAssetName(assetName, contentDir, out name, out fullPath);
            if (nameError != null) return nameError;
            if (File.Exists(fullPath) && !overwrite)
                return $"资产已存在：{name}.setmx（覆盖需确认）";

            int chunkSize = Math.Max(1, target.Chunking.ChunkSize);
            var staging = new TileMap();
            staging.Chunking = new TileChunkingOptions
            {
                Enabled = true,
                ChunkSize = chunkSize,
                Mode = ChunkingMode.Resident,
            };
            string layer = string.IsNullOrWhiteSpace(layerName) ? "图层1" : layerName!.Trim();
            staging.SetData(NewMapData(width, height, tileWidth, tileHeight, layer, chunkSize,
                contentDir?.Replace('\\', '/')));
            return SaveToAsset(staging, fullPath);
        }

        /// <summary>空白地图允许的最大格数（16M ≈ 4096×4096；单层 int[] 约 64MB，防误输入把编辑器拖死）。</summary>
        public const int MaxBlankMapCells = 16_777_216;

        /// <summary>
        /// <b>校验并规范化"新建地图"的资产名</b>（Content 相对路径，去扩展名）。
        /// <para>
        /// 规则与 <see cref="AssetCatalog"/> 的命名同源：正斜杠相对路径、不带 <c>.setmx</c> 扩展名、
        /// 不允许绝对路径/盘符/空段/<c>..</c>、不允许跳出 Content 目录。
        /// 返回 null 表示合法（<paramref name="name"/> / <paramref name="fullPath"/> 有效）。
        /// </para>
        /// </summary>
        /// <param name="raw">用户输入的资产名（可带 .setmx / 反斜杠）。</param>
        /// <param name="contentDir">工程 Content 目录。</param>
        /// <param name="name">输出：规范化后的资产名（如 <c>maps/level1</c>）。</param>
        /// <param name="fullPath">输出：目标 .setmx 绝对路径。</param>
        /// <returns>错误信息；合法返回 null。</returns>
        public static string? ValidateAssetName(string? raw, string? contentDir,
            out string name, out string fullPath)
        {
            name = (raw ?? string.Empty).Trim().Replace('\\', '/');
            fullPath = string.Empty;
            if (name.EndsWith(".setmx", StringComparison.OrdinalIgnoreCase))
                name = name[..^".setmx".Length].TrimEnd('/');
            if (name.Length == 0) return "资产名不能为空";
            if (string.IsNullOrWhiteSpace(contentDir)) return "未打开工程（没有 Content 目录）";
            if (name.StartsWith("/", StringComparison.Ordinal) || name.Contains(':'))
                return "资产名必须是 Content 下的相对路径（不能是绝对路径/盘符）";

            foreach (string segment in name.Split('/'))
            {
                if (segment.Length == 0) return "资产名不能包含空路径段（如 a//b）";
                if (segment == "." || segment == "..") return "资产名不能包含 . / .. 路径段";
                if (segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    return "资产名包含非法字符";
            }

            try
            {
                string root = Path.GetFullPath(contentDir!).TrimEnd(Path.DirectorySeparatorChar);
                string candidate = Path.GetFullPath(Path.Combine(
                    root, name.Replace('/', Path.DirectorySeparatorChar) + ".setmx"));
                if (!candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return "资产名不能跳出 Content 目录";
                fullPath = candidate;
                return null;
            }
            catch (Exception ex)
            {
                return $"资产名无效（{ex.GetType().Name}: {ex.Message}）";
            }
        }

        /// <summary>
        /// <b>添加瓦片集</b>（不触碰引擎 <c>internal</c> API 的做法：序列化 → 补丁 → 回灌）。
        /// <para>
        /// 步骤：把当前实况地图写成 v6 字节 → <see cref="SetmxMapLoader"/> 还原成 <see cref="TileMapData"/> →
        /// 追加瓦片集（按 FirstGid 升序）→ <c>map.SetData(新数据)</c>。
        /// 这样既有瓦片（含分块数据）与图层属性都原样保留。
        /// </para>
        /// </summary>
        /// <param name="map">实况瓦片地图。</param>
        /// <param name="tileset">要添加的瓦片集。</param>
        /// <param name="error">错误信息（成功为 null）。</param>
        /// <returns>成功返回 true。</returns>
        public static bool AddTileset(TileMap map, TilesetData tileset, out string? error)
        {
            error = null;
            if (map?.Data == null) { error = "没有地图数据，无法添加瓦片集"; return false; }
            if (tileset == null) { error = "瓦片集为空"; return false; }

            try
            {
                var data = RoundTrip(map);
                // 去掉同 FirstGid 的旧项（避免两个瓦片集抢同一段 GID）
                data.Tilesets.RemoveAll(t => t.FirstGid == tileset.FirstGid);
                data.Tilesets.Add(tileset);
                data.Tilesets.Sort((a, b) => a.FirstGid.CompareTo(b.FirstGid));
                map.SetData(data);
                return true;
            }
            catch (Exception ex)
            {
                error = $"添加瓦片集失败（{ex.GetType().Name}: {ex.Message}）";
                return false;
            }
        }

        /// <summary>
        /// 把实况地图<b>序列化再读回</b>成一份新的 <see cref="TileMapData"/>（既有分块数据完整保留）。
        /// 用于"改地图级字段（瓦片集等）→ 回灌"这类引擎没开 public 变更 API 的场景。
        /// </summary>
        /// <param name="map">实况瓦片地图。</param>
        public static TileMapData RoundTrip(TileMap map)
        {
            if (map?.Data == null) throw new InvalidOperationException("没有地图数据，无法往返");
            using var ms = new MemoryStream();
            SetmxChunkWriter.Write(map, ms);
            var ctx = new ResourceContext
            {
                Uri = map.Data.SourceUri ?? string.Empty,
                BaseDirectory = map.Data.BaseDirectory ?? string.Empty,
            };
            return new SetmxMapLoader().Construct(ms.ToArray(), ctx);
        }

        /// <summary>
        /// 生成瓦片集图片的 <c>ImageUri</c>：<b>相对地图目录（BaseDirectory）的正斜杠相对路径</b>，
        /// 与 <see cref="XmlMapLoader"/> 的既有约定一致（渲染器用 <c>ResourceHelper.LoadBytes(ImageUri, BaseDirectory)</c> 解析）。
        /// </summary>
        /// <param name="imageAbsolutePath">图片绝对路径。</param>
        /// <param name="baseDirectory">地图目录（空 ⇒ 原样返回正斜杠化的绝对路径）。</param>
        public static string MakeRelativeImageUri(string imageAbsolutePath, string? baseDirectory)
        {
            if (string.IsNullOrWhiteSpace(imageAbsolutePath)) return string.Empty;
            string full = Path.GetFullPath(imageAbsolutePath).Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(baseDirectory)) return full;
            try
            {
                string baseDir = Path.GetFullPath(baseDirectory!).Replace('\\', '/').TrimEnd('/');
                if (full.StartsWith(baseDir + "/", StringComparison.OrdinalIgnoreCase))
                    return full.Substring(baseDir.Length + 1);
                return full;
            }
            catch
            {
                return full;
            }
        }

        /// <summary>
        /// 从一张图集图片推导瓦片集的几何字段（<see cref="TilesetData.Columns"/> / <see cref="TilesetData.TileCount"/>）。
        /// </summary>
        /// <param name="imageWidth">图片宽（像素）。</param>
        /// <param name="imageHeight">图片高（像素）。</param>
        /// <param name="tileWidth">单瓦片宽。</param>
        /// <param name="tileHeight">单瓦片高。</param>
        /// <param name="spacing">瓦片间隔。</param>
        /// <param name="margin">外边距。</param>
        /// <param name="columns">输出：每行列数。</param>
        /// <param name="tileCount">输出：瓦片总数。</param>
        public static void ComputeAtlasGrid(int imageWidth, int imageHeight, int tileWidth, int tileHeight,
            int spacing, int margin, out int columns, out int tileCount)
        {
            int tw = Math.Max(1, tileWidth), th = Math.Max(1, tileHeight);
            int usableW = Math.Max(0, imageWidth - 2 * Math.Max(0, margin));
            int usableH = Math.Max(0, imageHeight - 2 * Math.Max(0, margin));
            columns = Math.Max(1, (usableW + Math.Max(0, spacing)) / (tw + Math.Max(0, spacing)));
            int rows = Math.Max(1, (usableH + Math.Max(0, spacing)) / (th + Math.Max(0, spacing)));
            tileCount = Math.Max(0, columns * rows);
        }

        /// <summary>下一个可用的 <c>FirstGid</c>（= 现有瓦片集最大 LastGid + 1，Tiled 约定从 1 开始）。</summary>
        /// <param name="map">实况瓦片地图。</param>
        public static int NextFirstGid(TileMap map)
        {
            int maxLast = 0;
            if (map?.Tilesets != null)
            {
                foreach (var ts in map.Tilesets)
                    if (ts.LastGid > maxLast) maxLast = ts.LastGid;
            }
            return maxLast + 1;
        }

        /// <summary>
        /// <b>新增图层的默认瓦片集绑定</b>：优先"刚添加的瓦片集"，其次"当前编辑层已绑定的瓦片集"。
        /// <para>
        /// 为什么要给默认值：不然新层永远处于"未绑定"⇒ 绘制时走全局 GID 查找 ⇒ 多层 GID 相同就错配
        /// （这正是本机制要消灭的现象）。都没有时返回空串 = 未绑定（走全局查找回退，老行为不变）。
        /// </para>
        /// </summary>
        /// <param name="lastAddedTileset">本次会话里刚添加的瓦片集名（无则 null/空）。</param>
        /// <param name="activeLayerTileset">当前编辑层已绑定的瓦片集名（无则 null/空）。</param>
        public static string NextLayerTilesetName(string? lastAddedTileset, string? activeLayerTileset)
            => !string.IsNullOrEmpty(lastAddedTileset) ? lastAddedTileset!
             : activeLayerTileset ?? string.Empty;

        /// <summary>枚举瓦片集里出现过的全部 GID（调色板/吸管用；空地图返回空集）。</summary>
        /// <param name="map">实况瓦片地图。</param>
        public static List<int> EnumerateUsedGids(TileMap map)
        {
            var set = new SortedSet<int>();
            if (map?.Layers == null) return new List<int>();
            for (int i = 0; i < map.Layers.Count; i++)
            {
                var layer = map.Layers[i];
                if (layer == null) continue;
                foreach (var cell in layer.EnumerateNonEmptyTiles())
                    if (cell.Value != 0) set.Add(cell.Value);
            }
            return new List<int>(set);
        }

        // ==================== 资产 → 节点定位（资源下拉「编辑」按钮用）====================

        /// <summary>TileMap 节点类型全名（与 <c>SceneBuilder.ResolveNodeType</c> / 节点属性键同源）。</summary>
        public const string TileMapNodeTypeKey = "StoneEngine.Tilemap.TileMap";

        /// <summary>
        /// 在文档里找<b>引用了指定 .setmx 的 TileMap 节点</b>（资源下拉的「编辑」按钮只有资产路径，
        /// 需要据此定位到"在哪个节点上就地编辑"）。
        /// <para>多个命中时优先返回 <paramref name="prefer"/>；否则返回文档顺序里的第一个。</para>
        /// </summary>
        /// <param name="root">文档根节点（可为 null）。</param>
        /// <param name="nameToUri">资产名 → 绝对路径（编辑器传 <c>Catalog.Find(name)?.Uri</c>）。</param>
        /// <param name="assetUri">目标资产绝对路径。</param>
        /// <param name="prefer">优先命中的节点 Guid（通常是当前选中的节点）。</param>
        public static Guid? FindTileMapNodeForAsset(StoneEngine.SceneAssets.SceneNodeData? root,
            Func<string, string?> nameToUri, string? assetUri, Guid? prefer = null)
        {
            if (root == null || string.IsNullOrEmpty(assetUri) || nameToUri == null) return null;

            Guid? first = null;
            Guid? preferred = null;
            Walk(root);
            return preferred ?? first;

            void Walk(StoneEngine.SceneAssets.SceneNodeData node)
            {
                if (node == null) return;
                if (string.Equals(node.NodeType, TileMapNodeTypeKey, StringComparison.Ordinal)
                    && node.Properties.TryGetValue("MapAssetName", out var el)
                    && el is System.Text.Json.JsonElement je)
                {
                    string? name = StoneEngine.SceneAssets.SceneAssetSerializer
                        .ValueToClr(je, typeof(string)) as string;
                    if (!string.IsNullOrEmpty(name))
                    {
                        string? uri = nameToUri(name!);
                        if (!string.IsNullOrEmpty(uri)
                            && string.Equals(uri, assetUri, StringComparison.OrdinalIgnoreCase))
                        {
                            first ??= node.Guid;
                            if (prefer is Guid p && p == node.Guid) preferred ??= node.Guid;
                        }
                    }
                }
                foreach (var child in node.Children) Walk(child);
            }
        }
    }
}
