using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.IO;

namespace StoneEngine.Tilemap.Setmx
{
    /// <summary>
    /// 导出器：将 TileMapData 序列化为 .setmx 二进制运行时格式。
    /// <para>编辑器用 XmlMapLoader/TiledMapLoader 解析编辑源格式 -> TileMapData -> SetmxWriter.Write 导出 .setmx。</para>
    /// <para>运行时用 SetmxMapLoader 直接加载 .setmx -> TileMapData，跳过 XML/JSON 解析。</para>
    /// <para>
    /// ★ <b>本写出器只写 v5 整图格式，无法承载「图层 ↔ 瓦片集」绑定</b>
    /// （<see cref="TileLayerData.TilesetName"/>）：v5 的层属性段没有该字段。带绑定请走
    /// <see cref="SetmxChunkWriter.Write(StoneEngine.Tilemap.TileMap, Stream, bool)"/>（v8 分块）。
    /// 数据里存在非空绑定时本写出器<b>输出告警并保持老字节布局</b>（不静默假装写进去了）。
    /// </para>
    /// </summary>
    public static class SetmxWriter
    {
        /// <summary>将 TileMapData 序列化为 .setmx 二进制文件。</summary>
        /// <param name="data">地图数据。</param>
        /// <param name="outputPath">输出文件路径。</param>
        public static void Write(TileMapData data, string outputPath) => Write(data, outputPath, null);

        /// <summary>
        /// 序列化为 .setmx 二进制文件，并把告警（例如"v5 承载不了图层绑定"）收集到 <paramref name="warnings"/>。
        /// </summary>
        /// <param name="data">地图数据。</param>
        /// <param name="outputPath">输出文件路径。</param>
        /// <param name="warnings">告警收集器（null ⇒ 只写 <see cref="System.Diagnostics.Trace"/>）。</param>
        public static void Write(TileMapData data, string outputPath, ICollection<string>? warnings)
        {
            string? dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            using var fs = File.Create(outputPath);
            Write(data, fs, warnings);
        }

        /// <summary>序列化到流（便于嵌入资源和内存测试）。告警走 <see cref="System.Diagnostics.Trace"/>。</summary>
        /// <param name="data">地图数据。</param>
        /// <param name="output">输出流。</param>
        public static void Write(TileMapData data, Stream output) => Write(data, output, null);

        /// <summary>
        /// 序列化到流，并把告警（例如"v5 承载不了图层绑定"）收集到 <paramref name="warnings"/>。
        /// </summary>
        /// <param name="data">地图数据。</param>
        /// <param name="output">输出流。</param>
        /// <param name="warnings">告警收集器（null ⇒ 只写 <see cref="System.Diagnostics.Trace"/>）。</param>
        public static void Write(TileMapData data, Stream output, ICollection<string>? warnings)
        {
            WarnDroppedBindings(data, warnings);
            WriteCore(data, output);
        }

        /// <summary>
        /// v5 承载不了图层绑定 ⇒ 有绑定就告警（保持老字节布局，不静默丢用户配置）。
        /// </summary>
        private static void WarnDroppedBindings(TileMapData data, ICollection<string>? warnings)
        {
            var bound = new List<string>();
            if (data.Layers != null)
            {
                foreach (var layer in data.Layers)
                {
                    if (!string.IsNullOrEmpty(layer.TilesetName))
                        bound.Add($"'{layer.Name}'→'{layer.TilesetName}'");
                }
            }
            if (bound.Count == 0) return;

            string message = "[Setmx] v5 整图格式无法承载「图层 ↔ 瓦片集」绑定，以下绑定不会写入文件："
                + string.Join("、", bound)
                + "。如需保留绑定，请改用 SetmxChunkWriter.Write(tileMap, …) 写 v8 分块格式。";
            warnings?.Add(message);
            System.Diagnostics.Debug.WriteLine(message);
            System.Diagnostics.Trace.WriteLine(message);
        }

        private static void WriteCore(TileMapData data, Stream output)
        {
            byte flags = 0;
            if (data.BackgroundColor.HasValue) flags |= SetmxFormat.FlagHasBackgroundColor;
            if (!string.IsNullOrEmpty(data.BaseDirectory)) flags |= SetmxFormat.FlagHasBaseDirectory;

            using var bw = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);

            // Header（编辑器/整图兼容路径：始终写 v5 旧版格式，v6 分块格式走 SetmxChunkWriter）
            bw.Write(SetmxFormat.Magic, 0, 4);
            bw.Write(SetmxFormat.Version5);
            bw.Write(flags);

            // Map Metadata
            bw.Write(data.Width);
            bw.Write(data.Height);
            bw.Write(data.TileWidth);
            bw.Write(data.TileHeight);
            bw.Write((int)data.Orientation);
            bw.Write((int)data.CenterReference);
            bw.Write((int)data.CenterScope);
            if ((flags & SetmxFormat.FlagHasBackgroundColor) != 0)
            {
                var c = data.BackgroundColor.Value;
                bw.Write(c.R); bw.Write(c.G); bw.Write(c.B); bw.Write(c.A);
            }

            // Tilesets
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
            }

            // Layers
            bw.Write(data.Layers.Count);
            foreach (var layer in data.Layers)
            {
                bw.Write(layer.Name ?? "");
                bw.Write(layer.Width);
                bw.Write(layer.Height);
                int dataLen = layer.Data?.Length ?? 0;
                bool hasChunkSource = dataLen == 0
                    && layer.ChunkSource is { Length: > 0 };
                if (dataLen == 0 && !hasChunkSource && layer.Width > 0 && layer.Height > 0)
                {
                    // 分块模式下源数据已被 TileLayer.ReleaseSourceData 释放（权威数据在运行时
                    // ChunkedTileGrid 里），本 v5 整图写出器无法还原——显式失败优于静默丢数据。
                    throw new InvalidOperationException(
                        $"[Setmx] 图层 '{layer.Name}' 的源数据已被释放（分块模式）。" +
                        "请改用 SetmxChunkWriter.Write(tileMap) 走 v6 分块写出，" +
                        "或在 SetData 前设置 TileMap.KeepSourceData = true 保留源数据。");
                }
                bw.Write(hasChunkSource ? layer.ChunkSource!.Length : dataLen);
                if (dataLen > 0)
                {
                    byte[] bytes = new byte[dataLen * 4];
                    Buffer.BlockCopy(layer.Data!, 0, bytes, 0, bytes.Length);
                    bw.Write(bytes);
                }
                else if (hasChunkSource)
                {
                    // v6 分块加载的地图走旧 v5 写出路径：从 ushort ChunkSource 现场转 int（不回填，避免内存峰值）
                    var src = layer.ChunkSource!;
                    byte[] bytes = new byte[src.Length * 4];
                    for (int i = 0; i < src.Length; i++)
                    {
                        bytes[i * 4] = (byte)(src[i] & 0xFF);
                        bytes[i * 4 + 1] = (byte)((src[i] >> 8) & 0xFF);
                        // 每元素低 2 字节存 GID，高 2 字节 = 0（与 int 小端布局一致）
                    }
                    bw.Write(bytes);
                }
                bw.Write(layer.Opacity);
                bw.Write(layer.Visible);
                bw.Write(layer.OffsetX);
                bw.Write(layer.OffsetY);
                bw.Write(layer.FirstGid);
                bw.Write((int)layer.Mask);
                bw.Write(layer.UserTag ?? "");
                bw.Write((int)layer.OffsetUnit);
            }

            // Trailing
            if ((flags & SetmxFormat.FlagHasBaseDirectory) != 0)
                bw.Write(data.BaseDirectory!);

            bw.Flush();
        }
    }
}