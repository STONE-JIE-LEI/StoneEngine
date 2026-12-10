using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Resources;
using System;
using System.Collections.Generic;
using System.IO;

namespace StoneEngine.Tilemap.Setmx
{
    /// <summary>
    /// 加载器：读取 .setmx 二进制运行时格式，产出 TileMapData。
    /// <para>镜像 TiledMapLoader/XmlMapLoader 的三阶段：LoadBytes 后台 IO -> Construct 主线程构造 -> Release 空实现。</para>
    /// <para>对比编辑源格式加载器：无 XmlSerializer/JSON 反序列化，无字符串解析，纯 BinaryReader 值类型读取，加载速度快 10~50 倍。</para>
    /// <para>
    /// 版本支持：
    /// <list type="bullet">
    /// <item>v5（旧整图格式）：Layer 段为全量 int[] GID，产物 <see cref="TileLayerData.Data"/>；
    ///       由 TileLayer 按分块配置自动切片（v5 + Streaming 会降级 Resident 并告警）。</item>
    /// <item>v6（分块格式，<c>FlagHasChunked</c>）：Layer 段为逐块布局，产物
    ///       <see cref="TileLayerData.ChunkSource"/>（ushort，免 int 中转），并记录
    ///       <see cref="TileMapData.LayerChunkOffsets"/> 块偏移供流式模式重新读取。</item>
    /// <item>v7（碰撞剖面）：Tilesets 段每瓦片集在 Animations 后追加可选剖面段，产物
    ///       <see cref="TilesetData.TileCollisionProfiles"/>（斜坡/半砖/单边平台/自定义多边形）。
    ///       v6/v5 文件读出剖面为 null；v7 仅由分块写出器在含剖面时写出。</item>
    /// <item>v8（图层 ↔ 瓦片集绑定）：Layer 属性段在 <c>OffsetUnit</c> 后追加 <see cref="TileLayerData.TilesetName"/>。
    ///       v8 仅由分块写出器在"任一图层有绑定"时写出；v7 及更早读出的绑定为空串 ⇒
    ///       解析时自动回退到全局 GID 查找（老资产零迁移）。</item>
    /// </list>
    /// </para>
    /// <para>
    /// ★ <b>v5/v6/v7 读出后会跑一次</b> <see cref="ApplyLegacyLayerBindings"/>（按 <c>{层名}_Tileset</c>
    /// 命名约定补绑定）——这些版本的层属性段没有绑定字段，不补的话老地图仍然是"全局 GID 查找"
    /// ⇒ 多层同局部 GID 时错配的老现象原样复现。v8 文件不做任何猜测。
    /// </para>
    /// </summary>
    public sealed class SetmxMapLoader : IAssetLoader<TileMapData>
    {
        /// <summary>后台 IO：读取 .setmx 文件字节。</summary>
        public byte[] LoadBytes(ResourceContext ctx) =>
            ResourceHelper.LoadBytes(ctx.Uri, ctx.BaseDirectory, ctx.ResAssembly);

        /// <summary>
        /// 主线程构造：BinaryReader 反序列化 .setmx 字节为 TileMapData。
        /// </summary>
        /// <param name="raw">.setmx 文件字节。</param>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>格式无关的瓦片地图数据。</returns>
        public TileMapData Construct(byte[] raw, ResourceContext ctx)
        {
            using var ms = new MemoryStream(raw);
            using var br = new BinaryReader(ms);

            // Header
            SetmxFormat.ValidateMagic(br);
            byte version = br.ReadByte();
            if (version != SetmxFormat.Version && version != SetmxFormat.Version7
                && version != SetmxFormat.Version8 && version != SetmxFormat.Version5)
                throw new InvalidDataException(
                    $"[Setmx] Unsupported version {version}, expected {SetmxFormat.Version8}, {SetmxFormat.Version7}, {SetmxFormat.Version} or {SetmxFormat.Version5}.");
            byte flags = br.ReadByte();
            if (version >= SetmxFormat.Version && (flags & SetmxFormat.FlagHasChunked) == 0)
                throw new InvalidDataException(
                    "[Setmx] v6/v7/v8 文件缺少 FlagHasChunked 标志，布局不合法。");

            // Map Metadata
            var data = new TileMapData
            {
                Width = br.ReadInt32(),
                Height = br.ReadInt32(),
                TileWidth = br.ReadInt32(),
                TileHeight = br.ReadInt32(),
                Orientation = (TileMapOrientation)br.ReadInt32(),
                CenterReference = (TileMapCenterReference)br.ReadInt32(),
                CenterScope = (TileMapCenterScope)br.ReadInt32(),
            };
            if (version >= SetmxFormat.Version)
                data.ChunkSize = br.ReadInt32();   // v6/v7：块边长（v5 无此字段，保持默认 64）
            if ((flags & SetmxFormat.FlagHasBackgroundColor) != 0)
            {
                byte r = br.ReadByte(), g = br.ReadByte(), b = br.ReadByte(), a = br.ReadByte();
                data.BackgroundColor = new Color(r, g, b, a);
            }

            // Tilesets（v5/v6 布局一致；v7 追加可选碰撞剖面段）
            ReadTilesets(br, data, version);

            // Layers
            // ★ v6 起的**所有**版本都是分块布局（v7 加碰撞剖面、v8 加图层绑定，段布局对 Layer 段无影响）。
            //   原先写成 `version == Version` 会把 v7/v8 误送进 v5 整图读取分支 ⇒ 段错位（v7 曾因此读不出来）。
            if (version >= SetmxFormat.Version)
                ReadLayersV6(br, data, flags, version);
            else
                ReadLayersV5(br, data);

            // Trailing
            if ((flags & SetmxFormat.FlagHasBaseDirectory) != 0)
                data.BaseDirectory = br.ReadString();

            // ★ 旧文件（v5/v6/v7）的一次性迁移：这些版本的层属性段没有 TilesetName 字段，
            //   光靠"全局 GID 查找"在多层同局部 GID 时必然错配 ⇒ 按引擎自己的命名约定补绑定。
            //   v8 文件绝不猜（空串 = 用户显式选了「未绑定」）。
            if (version < SetmxFormat.Version8)
                ApplyLegacyLayerBindings(data);

            // 运行时派生信息（流式模式重新打开源文件用）
            data.SourceUri = ctx?.Uri;
            data.SourceBaseDirectory = ctx?.BaseDirectory;

            return data;
        }

        /// <summary>
        /// <b>旧 .setmx（v5/v6/v7：层属性段没有绑定字段）的一次性迁移</b>：给未绑定层补上
        /// <see cref="TileLayerData.TilesetName"/> —— 条件是该层存在<b>唯一</b>同名瓦片集
        /// <c>{层名}_Tileset</c>。
        /// <para>
        /// 为什么是这个约定：<see cref="XmlParsing.XmlMapLoader"/>（WinForms 编辑器 XML 的入口）就是按
        /// <c>{层名}_Tileset</c> 命名每层瓦片集的，引擎保存过的旧 .setmx 里名字被原样带着走
        /// （实测用户的 <c>new_map.setmx</c> 正是 <c>Surface_Tileset</c>/<c>Ground_Tileset</c>）。
        /// 不迁移的话，这些老地图打开后仍然是"全局 GID 查找"⇒ 老现象原样复现。
        /// </para>
        /// <para>
        /// 保守边界（宁可不绑，也不绑错）：
        /// <list type="bullet">
        /// <item>只处理<b>未绑定</b>层（已绑定的原样保留）；</item>
        /// <item>名字<b>完全不匹配</b>（0 个）或<b>有歧义</b>（≥2 个同名瓦片集）⇒ 跳过，保持未绑定；</item>
        /// <item><b>只对 v5/v6/v7 生效</b>：v8 文件的空绑定 = 用户显式选了「未绑定」，绝不被覆盖。</item>
        /// </list>
        /// </para>
        /// </summary>
        /// <param name="data">已读出的地图数据（就地修改）。</param>
        /// <returns>实际补上绑定的层数（0 = 没有可迁移的层）。</returns>
        public static int ApplyLegacyLayerBindings(TileMapData data)
        {
            if (data?.Layers == null || data.Tilesets == null) return 0;
            int applied = 0;
            foreach (var layer in data.Layers)
            {
                if (layer == null || !string.IsNullOrEmpty(layer.TilesetName)) continue;
                string expected = (layer.Name ?? string.Empty) + "_Tileset";
                int hits = 0;
                foreach (var ts in data.Tilesets)
                {
                    if (ts != null && string.Equals(ts.Name, expected, StringComparison.Ordinal)) hits++;
                }
                if (hits != 1) continue;   // 0 = 名字对不上；≥2 = 有歧义 ⇒ 都不猜
                layer.TilesetName = expected;
                applied++;
            }
            return applied;
        }

        /// <summary>释放（纯数据 POCO，无 GPU 资源，空实现）。</summary>
        public void Release(TileMapData asset) { }

        // ============================================================
        //  Tilesets 段（v5/v6 布局一致；v7 每瓦片集追加可选碰撞剖面段）
        // ============================================================
        private static void ReadTilesets(BinaryReader br, TileMapData data, byte version)
        {
            int tsCount = br.ReadInt32();
            for (int i = 0; i < tsCount; i++)
            {
                var ts = new TilesetData
                {
                    Name = br.ReadString(),
                    FirstGid = br.ReadInt32(),
                    TileWidth = br.ReadInt32(),
                    TileHeight = br.ReadInt32(),
                    Spacing = br.ReadInt32(),
                    Margin = br.ReadInt32(),
                    TileCount = br.ReadInt32(),
                    Columns = br.ReadInt32(),
                    ImageUri = br.ReadString(),
                    ImageWidth = br.ReadInt32(),
                    ImageHeight = br.ReadInt32(),
                };
                bool hasPerTile = br.ReadBoolean();
                if (hasPerTile)
                {
                    int ptCount = br.ReadInt32();
                    ts.PerTileImageUris = new Dictionary<int, string>(ptCount);
                    for (int j = 0; j < ptCount; j++)
                    {
                        int localId = br.ReadInt32();
                        string uri = br.ReadString();
                        ts.PerTileImageUris[localId] = uri;
                    }
                }

                bool hasAnims = br.ReadBoolean();
                if (hasAnims)
                {
                    int animCount = br.ReadInt32();
                    ts.Animations = new Dictionary<int, TileAnimationData>(animCount);
                    for (int j = 0; j < animCount; j++)
                    {
                        int key = br.ReadInt32();
                        int frameCount = br.ReadInt32();
                        int totalMs = br.ReadInt32();
                        var anim = new TileAnimationData { TotalDurationMs = totalMs };
                        for (int k = 0; k < frameCount; k++)
                        {
                            int frameLocalId = br.ReadInt32();
                            int frameMs = br.ReadInt32();
                            anim.Frames.Add(new TileAnimationFrameData
                            {
                                LocalTileId = frameLocalId,
                                DurationMs = frameMs
                            });
                        }
                        ts.Animations[key] = anim;
                    }
                }

                // v7：碰撞剖面段（与 SetmxChunkWriter.WriteTilesets 严格镜像）
                if (version >= SetmxFormat.Version7)
                {
                    bool hasProfiles = br.ReadBoolean();
                    if (hasProfiles)
                    {
                        int profCount = br.ReadInt32();
                        ts.TileCollisionProfiles = new Dictionary<int, TileCollisionProfile>(profCount);
                        for (int j = 0; j < profCount; j++)
                        {
                            int localId = br.ReadInt32();
                            var shape = (TileCollisionShape)br.ReadByte();
                            byte pflags = br.ReadByte();
                            float friction = br.ReadSingle();
                            float restitution = br.ReadSingle();
                            byte polyCount = br.ReadByte();

                            var profile = new TileCollisionProfile { Shape = shape };
                            if (shape == TileCollisionShape.Custom && polyCount > 0)
                            {
                                var verts = new Vector2[polyCount];
                                for (int k = 0; k < polyCount; k++)
                                    verts[k] = new Vector2(br.ReadSingle(), br.ReadSingle());
                                profile.Vertices = verts;
                            }
                            if (pflags != 0)
                            {
                                if ((pflags & SetmxFormat.ProfileFlagOneWay) != 0)
                                    profile.OneWay = true;
                            }
                            if (shape == TileCollisionShape.Platform)
                                profile.OneWay = true;   // 平台形状隐含单边（写入端允许显式置位，此处兜底）
                            if (!float.IsNaN(friction)) profile.Friction = friction;
                            if (!float.IsNaN(restitution)) profile.Restitution = restitution;
                            ts.TileCollisionProfiles[localId] = profile;
                        }
                    }
                }

                data.Tilesets.Add(ts);
            }
        }

        // ============================================================
        //  Layers 段：v5 整图（全量 int[] GID）
        // ============================================================
        private static void ReadLayersV5(BinaryReader br, TileMapData data)
        {
            int layerCount = br.ReadInt32();
            for (int i = 0; i < layerCount; i++)
            {
                var layer = new TileLayerData
                {
                    Name = br.ReadString(),
                    Width = br.ReadInt32(),
                    Height = br.ReadInt32(),
                };
                int dataLen = br.ReadInt32();
                if (dataLen > 0)
                {
                    int[] gids = new int[dataLen];
                    byte[] bytes = br.ReadBytes(dataLen * 4);
                    if (bytes.Length < dataLen * 4)
                        throw new InvalidDataException(
                            $"[Setmx] Layer Data truncated: expected {dataLen * 4} bytes, got {bytes.Length}.");
                    Buffer.BlockCopy(bytes, 0, gids, 0, bytes.Length);
                    layer.Data = gids;
                }
                ReadLayerProperties(br, layer, SetmxFormat.Version5);
                data.Layers.Add(layer);
            }
        }

        // ============================================================
        //  Layers 段：v6 分块（v7/v8 布局对 Layer 段无影响；v8 多一枚 TilesetName）
        // ============================================================
        private static void ReadLayersV6(BinaryReader br, TileMapData data, byte flags, byte version)
        {
            bool rle = (flags & SetmxFormat.FlagHasCompressedData) != 0;
            int chunkSize = Math.Max(1, data.ChunkSize);
            data.LayerChunkOffsets = new List<long[]>();

            int layerCount = br.ReadInt32();
            for (int i = 0; i < layerCount; i++)
            {
                var layer = new TileLayerData
                {
                    Name = br.ReadString(),
                    Width = br.ReadInt32(),
                    Height = br.ReadInt32(),
                };
                int chunkCols = br.ReadInt32();
                int chunkRows = br.ReadInt32();

                var source = layer.Width > 0 && layer.Height > 0
                    ? new ushort[layer.Width * layer.Height]
                    : Array.Empty<ushort>();
                var offsets = new long[Math.Max(0, chunkCols * chunkRows)];

                for (int cy = 0; cy < chunkRows; cy++)
                {
                    for (int cx = 0; cx < chunkCols; cx++)
                    {
                        int cIdx = cy * chunkCols + cx;
                        long mark = br.BaseStream.Position;

                        var chunk = ReadChunkData(br, rle, out ushort cw, out ushort ch);
                        offsets[cIdx] = chunk == null ? -1 : mark;
                        if (chunk == null) continue;
                        CopyChunkRows(chunk, source, layer.Width, cx * chunkSize, cy * chunkSize, cw, ch);
                    }
                }

                layer.ChunkSource = source;
                ReadLayerProperties(br, layer, version);
                data.Layers.Add(layer);
                data.LayerChunkOffsets.Add(offsets);
            }
        }

        /// <summary>
        /// 从流当前位置读取单个块数据（<see cref="Chunking.ChunkManager"/> 流式重载复用同一实现）。
        /// <para>流位置须指向该块的 isEmpty 字节；读取完成后流定位到块数据末尾。</para>
        /// <returns>块内连续（行宽 cw）的 ushort GID 数组；空块返回 null。</returns>
        /// </summary>
        internal static ushort[]? ReadChunkData(BinaryReader br, bool rle, out ushort cw, out ushort ch)
        {
            cw = 0; ch = 0;
            if (br.ReadByte() != 0) return null;   // isEmpty = 1
            cw = br.ReadUInt16();
            ch = br.ReadUInt16();
            int count = cw * ch;
            var tmp = new ushort[count];

            if (rle)
            {
                int compLen = br.ReadInt32();
                if (compLen < 0 || compLen % 4 != 0)
                    throw new InvalidDataException($"[Setmx] chunk RLE 长度非法：{compLen}。");
                byte[] comp = br.ReadBytes(compLen);
                if (comp.Length < compLen)
                    throw new InvalidDataException("[Setmx] chunk RLE 数据被截断。");
                int p = 0, decoded = 0;
                while (decoded < count)
                {
                    if (p + 4 > compLen)
                        throw new InvalidDataException("[Setmx] chunk RLE 流不足。");
                    ushort run = BitConverter.ToUInt16(comp, p);
                    ushort val = BitConverter.ToUInt16(comp, p + 2);
                    p += 4;
                    int n = Math.Min(run, count - decoded);
                    tmp.AsSpan(decoded, n).Fill(val);
                    decoded += n;
                    if (run > n) break;   // 尾部越界 run：按写入方约定不应出现，安全截断
                }
            }
            else
            {
                byte[] bytes = br.ReadBytes(count * 2);
                if (bytes.Length < count * 2)
                    throw new InvalidDataException("[Setmx] chunk 数据被截断。");
                Buffer.BlockCopy(bytes, 0, tmp, 0, bytes.Length);
            }
            return tmp;
        }

        /// <summary>把块内连续缓冲按行跨距拷入整图数组（块宽 cw ≠ 整图宽 W 时不能整块 BlockCopy）。</summary>
        private static void CopyChunkRows(ushort[] src, ushort[] dst, int dstWidth, int gx0, int gy0, int cw, int ch)
        {
            int rowBytes = cw * 2;
            for (int ly = 0; ly < ch; ly++)
                Buffer.BlockCopy(src, ly * rowBytes, dst, ((gy0 + ly) * dstWidth + gx0) * 2, rowBytes);
        }

        /// <summary>
        /// 图层属性段（v5/v6/v7 布局一致，位于瓦片数据之后；v8 在 <c>OffsetUnit</c> 之后多一枚 TilesetName）。
        /// </summary>
        /// <param name="br">读取器（流位置指向属性段开头）。</param>
        /// <param name="layer">目标图层数据。</param>
        /// <param name="version">文件版本（&lt; v8 ⇒ 不读绑定字段 ⇒ 留空 ⇒ 走全局查找回退）。</param>
        private static void ReadLayerProperties(BinaryReader br, TileLayerData layer, byte version)
        {
            layer.Opacity = br.ReadSingle();
            layer.Visible = br.ReadBoolean();
            layer.OffsetX = br.ReadSingle();
            layer.OffsetY = br.ReadSingle();
            layer.FirstGid = br.ReadInt32();
            layer.Mask = (TileLayerMask)br.ReadInt32();
            layer.UserTag = br.ReadString();
            layer.OffsetUnit = (TileLayerOffsetUnit)br.ReadInt32();
            // v8：图层 ↔ 瓦片集显式绑定（老版本无此字段 ⇒ 空串 = 未绑定）
            layer.TilesetName = version >= SetmxFormat.Version8 ? br.ReadString() : string.Empty;
        }
    }
}
