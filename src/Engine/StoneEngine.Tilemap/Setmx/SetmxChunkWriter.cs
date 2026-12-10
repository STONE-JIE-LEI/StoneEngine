using System;
using System.Collections.Generic;
using System.IO;

namespace StoneEngine.Tilemap.Setmx
{
    /// <summary>
    /// v6 分块格式导出器：把运行时 <see cref="TileMap"/>（分块图层）序列化为 .setmx v6 块段格式。
    /// <para>
    /// 与 v5 整图写出器（<see cref="SetmxWriter.Write(StoneEngine.Tilemap.TileMapData, Stream)"/>，
    /// 编辑器路径，保持不动）并列；逐块直读 <see cref="ChunkedTileGrid"/>，
    /// 全程不物化整图 int[]。文件中的块数据一律存全局 GID（Compact 模式反查），
    /// 保证与加载策略解耦、可移植。
    /// </para>
    /// <para>
    /// 布局（v6，<c>FlagHasChunked=0x08</c>）：
    /// <code>
    /// Header(Magic+Version=6/7+Flags) → Metadata(7×int) → ChunkSize(int)
    /// → [背景色 RGBA] → Tilesets 段(同 v5；v7 每瓦片集追加可选碰撞剖面段)
    /// → Layers: count → 每 layer: Name,W,H,chunkCols,chunkRows
    ///           → for cy for cx: isEmpty(byte)
    ///                          → 非空: cw,ch(ushort) → RLE? [compLen(int)+(run,value)×n] : [cw*ch×2 字节]
    ///           → 层属性(同 v5)
    /// → [BaseDirectory]
    /// </code>
    /// v7：任一瓦片集含 <see cref="TilesetData.TileCollisionProfiles"/>（瓦片碰撞剖面）时写出，
    /// 否则保持 v6（既有缓存文件与旧引擎兼容）。
    /// v8：任一图层含非空 <see cref="TileLayerData.TilesetName"/>（图层 ↔ 瓦片集显式绑定）时写出，
    /// 否则保持 v6/v7；层属性段在 <c>OffsetUnit</c> 之后多一枚 TilesetName(string)。
    /// </para>
    /// </summary>
    public static class SetmxChunkWriter
    {
        /// <summary>把分块 TileMap 序列化为 .setmx v6 文件。</summary>
        /// <param name="map">分块瓦片地图（图层应为分块模式；稠密图层会自动降级物化写出）。</param>
        /// <param name="outputPath">输出文件路径。</param>
        /// <param name="useRle">是否启用 chunk 级 RLE 压缩（对大面积空块/均匀区块收益明显）。</param>
        public static void Write(TileMap map, string outputPath, bool useRle = false)
        {
            string? dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            using var fs = File.Create(outputPath);
            Write(map, fs, useRle);
        }

        /// <summary>序列化到流（便于嵌入资源和内存测试）。</summary>
        public static void Write(TileMap map, Stream output, bool useRle = false)
        {
            var data = map?.Data ?? throw new ArgumentNullException(nameof(map));
            if (map.Layers.Count != data.Layers.Count)
                throw new InvalidOperationException(
                    $"[SetmxV6] 运行时图层数({map.Layers.Count})与数据图层数({data.Layers.Count})不一致，无法写出。");

            // 任一瓦片集含碰撞剖面 → 升 v7（v7 瓦片集段多一个可选剖面段）；否则保持 v6 兼容既有缓存
            bool hasAnyProfiles = false;
            foreach (var ts in data.Tilesets)
            {
                if (ts.TileCollisionProfiles is { Count: > 0 }) { hasAnyProfiles = true; break; }
            }
            // 任一图层有显式瓦片集绑定 → 再升 v8（v8 图层属性段多一枚 TilesetName）；
            // 无绑定地图仍写 v6/v7 ⇒ 既有缓存的字节布局不变、旧引擎照旧能读。
            bool hasAnyBinding = false;
            foreach (var ld in data.Layers)
            {
                if (!string.IsNullOrEmpty(ld.TilesetName)) { hasAnyBinding = true; break; }
            }
            byte version = hasAnyBinding ? SetmxFormat.Version8
                : hasAnyProfiles ? SetmxFormat.Version7
                : SetmxFormat.Version;

            byte flags = SetmxFormat.FlagHasChunked;
            if (useRle) flags |= SetmxFormat.FlagHasCompressedData;
            if (data.BackgroundColor.HasValue) flags |= SetmxFormat.FlagHasBackgroundColor;
            if (!string.IsNullOrEmpty(data.BaseDirectory)) flags |= SetmxFormat.FlagHasBaseDirectory;

            using var bw = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);

            // Header
            bw.Write(SetmxFormat.Magic, 0, 4);
            bw.Write(version);
            bw.Write(flags);

            // Map Metadata
            bw.Write(data.Width);
            bw.Write(data.Height);
            bw.Write(data.TileWidth);
            bw.Write(data.TileHeight);
            bw.Write((int)data.Orientation);
            bw.Write((int)data.CenterReference);
            bw.Write((int)data.CenterScope);
            bw.Write(data.ChunkSize);
            if ((flags & SetmxFormat.FlagHasBackgroundColor) != 0)
            {
                var c = data.BackgroundColor.Value;
                bw.Write(c.R); bw.Write(c.G); bw.Write(c.B); bw.Write(c.A);
            }

            // Tilesets（v6 与 v5 布局一致；v7 追加可选碰撞剖面段）
            WriteTilesets(bw, data, version);

            // Layers（v6 块段）
            bw.Write(map.Layers.Count);
            for (int li = 0; li < map.Layers.Count; li++)
            {
                var layer = map.Layers[li];
                var ld = data.Layers[li];
                var cg = layer.ChunkedGrid;
                int chunkSize = cg?.ChunkSize ?? Math.Max(1, data.ChunkSize);
                if (chunkSize != data.ChunkSize)
                    throw new InvalidOperationException(
                        $"[SetmxV6] 图层 '{layer.Data.Name}' 的块边长({chunkSize})与地图 ChunkSize({data.ChunkSize}) 不一致。");

                bw.Write(layer.Data.Name ?? "");
                bw.Write(ld.Width);
                bw.Write(ld.Height);
                int chunkCols = Math.Max(1, (ld.Width + chunkSize - 1) / chunkSize);
                int chunkRows = Math.Max(1, (ld.Height + chunkSize - 1) / chunkSize);
                bw.Write(chunkCols);
                bw.Write(chunkRows);

                if (cg != null)
                {
                    // 分块图层：逐块直读（未装载块按"空块"写出——写出前应确保所需块已装载）
                    for (int cy = 0; cy < chunkRows; cy++)
                    {
                        for (int cx = 0; cx < chunkCols; cx++)
                        {
                            var chunkData = cg.GetChunkGidCopy(cx, cy);
                            int cw = cg.ChunkWidth(cx);
                            int ch = cg.ChunkHeight(cy);
                            WriteChunk(bw, chunkData, cw, ch, useRle);
                        }
                    }
                }
                else
                {
                    // 稠密图层（ChunkingEnabled=false）：物化 ushort 全图后按块切片写出
                    var full = MaterializeUshort(layer, ld.Width * ld.Height);
                    int cols = Math.Max(1, ld.Width);
                    for (int cy = 0; cy < chunkRows; cy++)
                    {
                        for (int cx = 0; cx < chunkCols; cx++)
                        {
                            int gx0 = cx * chunkSize, gy0 = cy * chunkSize;
                            int cw = Math.Min(chunkSize, ld.Width - gx0);
                            int ch = Math.Min(chunkSize, ld.Height - gy0);
                            if (cw <= 0 || ch <= 0)
                            {
                                WriteChunk(bw, null, 0, 0, useRle);
                                continue;
                            }
                            var chunkData = new ushort[cw * ch];
                            bool any = false;
                            for (int ly = 0; ly < ch; ly++)
                            {
                                int srcRow = (gy0 + ly) * cols + gx0;
                                for (int lx = 0; lx < cw; lx++)
                                {
                                    ushort v = full[srcRow + lx];
                                    chunkData[ly * cw + lx] = v;
                                    if (v != 0) any = true;
                                }
                            }
                            WriteChunk(bw, any ? chunkData : null, cw, ch, useRle);
                        }
                    }
                }

                // 层属性（布局与 v5 一致）
                bw.Write(ld.Opacity);
                bw.Write(ld.Visible);
                bw.Write(ld.OffsetX);
                bw.Write(ld.OffsetY);
                bw.Write(ld.FirstGid);
                bw.Write((int)ld.Mask);
                bw.Write(ld.UserTag ?? "");
                bw.Write((int)ld.OffsetUnit);
                // v8：图层 ↔ 瓦片集显式绑定（空 = 未绑定 ⇒ 加载后走全局查找回退）
                if (version >= SetmxFormat.Version8)
                    bw.Write(ld.TilesetName ?? "");
            }

            // Trailing
            if ((flags & SetmxFormat.FlagHasBaseDirectory) != 0)
                bw.Write(data.BaseDirectory!);

            bw.Flush();
        }

        /// <summary>
        /// 写出单个块：null/全空 → isEmpty=1；否则 isEmpty=0 + cw,ch + 数据（可选 RLE）。
        /// 与 <see cref="SetmxMapLoader"/> 的块段读取严格镜像。
        /// </summary>
        private static void WriteChunk(BinaryWriter bw, ushort[]? chunkData, int cw, int ch, bool useRle)
        {
            bool any = false;
            if (chunkData != null && chunkData.Length > 0)
            {
                foreach (var v in chunkData)
                {
                    if (v != 0) { any = true; break; }
                }
            }

            if (!any)
            {
                bw.Write((byte)1);
                return;
            }

            bw.Write((byte)0);
            bw.Write((ushort)cw);
            bw.Write((ushort)ch);

            if (useRle)
            {
                // RLE：连续相同值压为 (runLen:ushort, value:ushort)，单 run 最长 65535
                var pairs = new List<byte>(chunkData!.Length * 2);
                int compLen = 0;
                int i = 0;
                while (i < chunkData.Length)
                {
                    ushort val = chunkData[i];
                    int run = 1;
                    while (run < ushort.MaxValue && i + run < chunkData.Length && chunkData[i + run] == val)
                        run++;
                    AppendUshort(pairs, (ushort)run);
                    AppendUshort(pairs, val);
                    compLen += 4;
                    i += run;
                }
                bw.Write(compLen);
                bw.Write(pairs.ToArray());
            }
            else
            {
                byte[] bytes = new byte[chunkData!.Length * 2];
                Buffer.BlockCopy(chunkData, 0, bytes, 0, bytes.Length);
                bw.Write(bytes);
            }
        }

        private static void AppendUshort(List<byte> list, ushort value)
        {
            list.Add((byte)(value & 0xFF));
            list.Add((byte)((value >> 8) & 0xFF));
        }

        /// <summary>物化稠密图层为 ushort GID 全图数组（越界 GID 抛异常）。</summary>
        private static ushort[] MaterializeUshort(TileLayer layer, int cellCount)
        {
            var result = new ushort[Math.Max(0, cellCount)];
            int cols = Math.Max(1, layer.Data.Width);
            foreach (var cell in layer.EnumerateNonEmptyTiles())
            {
                if ((uint)cell.Value > ushort.MaxValue)
                    throw new InvalidDataException(
                        $"[SetmxV6] 瓦片 GID={cell.Value} 超出 ushort 上限，无法写出 v6 格式。");
                result[cell.Y * cols + cell.X] = (ushort)cell.Value;
            }
            return result;
        }

        /// <summary>Tilesets 段写出（v6 与 v5 布局一致；v7 每个瓦片集在 Animations 后追加可选碰撞剖面段）。</summary>
        private static void WriteTilesets(BinaryWriter bw, TileMapData data, byte version)
        {
            bw.Write(data.Tilesets.Count);
            foreach (var ts in data.Tilesets)
            {
                bw.Write(ts.Name ?? "");
                bw.Write(ts.FirstGid);
                bw.Write(ts.TileWidth);
                bw.Write(ts.TileHeight);
                bw.Write(ts.Spacing);
                bw.Write(ts.Margin);
                bw.Write(ts.TileCount);
                bw.Write(ts.Columns);
                bw.Write(ts.ImageUri ?? "");
                bw.Write(ts.ImageWidth);
                bw.Write(ts.ImageHeight);

                bool hasPerTile = ts.PerTileImageUris != null && ts.PerTileImageUris.Count > 0;
                bw.Write(hasPerTile);
                if (hasPerTile)
                {
                    bw.Write(ts.PerTileImageUris!.Count);
                    foreach (var kv in ts.PerTileImageUris)
                    {
                        bw.Write(kv.Key);
                        bw.Write(kv.Value ?? "");
                    }
                }

                bool hasAnims = ts.Animations != null && ts.Animations.Count > 0;
                bw.Write(hasAnims);
                if (hasAnims)
                {
                    bw.Write(ts.Animations!.Count);
                    foreach (var kv in ts.Animations)
                    {
                        bw.Write(kv.Key);
                        bw.Write(kv.Value.Frames.Count);
                        bw.Write(kv.Value.TotalDurationMs);
                        foreach (var frame in kv.Value.Frames)
                        {
                            bw.Write(frame.LocalTileId);
                            bw.Write(frame.DurationMs);
                        }
                    }
                }

                // v7：碰撞剖面段（hasProfiles(bool) + 逐条 [localId(int), shape(byte), flags(byte),
                // friction(f32, NaN=继承), restitution(f32, NaN=继承), Custom: polyCount(byte)+顶点(2×f32)×n]）
                if (version >= SetmxFormat.Version7)
                {
                    bool hasProfiles = ts.TileCollisionProfiles is { Count: > 0 };
                    bw.Write(hasProfiles);
                    if (hasProfiles)
                    {
                        bw.Write(ts.TileCollisionProfiles!.Count);
                        foreach (var kv in ts.TileCollisionProfiles)
                        {
                            var p = kv.Value ?? new TileCollisionProfile();
                            bw.Write(kv.Key);
                            bw.Write((byte)p.Shape);
                            byte pflags = p.OneWay ? SetmxFormat.ProfileFlagOneWay : (byte)0;
                            bw.Write(pflags);
                            bw.Write(p.Friction ?? float.NaN);
                            bw.Write(p.Restitution ?? float.NaN);
                            bool custom = p.Shape == TileCollisionShape.Custom && p.Vertices is { Length: > 0 };
                            bw.Write((byte)(custom ? p.Vertices!.Length : 0));
                            if (custom)
                            {
                                foreach (var v in p.Vertices!)
                                {
                                    bw.Write(v.X);
                                    bw.Write(v.Y);
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}
