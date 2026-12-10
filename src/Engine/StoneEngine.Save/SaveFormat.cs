using System;
using System.IO;

namespace StoneEngine.Save
{
    /// <summary>
    /// <c>world.sav</c> 二进制存档格式常量。
    /// <para>
    /// 布局（小端）：
    /// <code>
    /// [0]  Global Header（32 字节）
    ///      byte[4] Magic = 'S','S','A','V'
    ///      byte    Version
    ///      byte    Flags
    ///      byte[2] Reserved
    ///      int     CreatedUnixTime
    ///      long    PlayTimeTicks
    ///      ushort  SceneSectionCount
    ///      ushort  TypeTableCount
    ///      byte[12] Reserved（对齐 32）
    /// [32] Metadata Section   int jsonLen + UTF8(json)
    /// [..] Type Table         逐条 ushort TypeId + string TypeKey
    /// [..] Guid Ref Table     ushort RefCount + 逐条 byte[16] Guid
    /// [..] Scene Sections[]   见 SceneSerializer
    /// [..] Chunk Manifest     （可选，覆盖块清单）
    /// [..] Footer             'E','N','D','!' + uint32 CRC32
    /// </code>
    /// </para>
    /// </summary>
    public static class SaveFormat
    {
        /// <summary>文件魔数 "SSAV"。</summary>
        public static readonly byte[] Magic = { 0x53, 0x53, 0x41, 0x56 };

        /// <summary>当前存档格式全局版本。</summary>
        public const byte Version = 1;

        /// <summary>已发布过的最低格式版本（文档用途；实际可读性由迁移链决定，不再做硬拦截）。</summary>
        public const byte MinSupportedVersion = 1;

        /// <summary>全局头固定长度（字节）。</summary>
        public const int HeaderSize = 32;

        /// <summary>文件尾标记 "END!"。</summary>
        public static readonly byte[] FooterMagic = { 0x45, 0x4E, 0x44, 0x21 };

        /// <summary>无引用槽位（空引用）的引用表索引。</summary>
        public const ushort EmptyRefIndex = 0xFFFF;

        /// <summary>Flags：存档含缩略图（仅元数据层面，实际图在 sidecar）。</summary>
        public const byte FlagHasThumbnail = 0x01;

        /// <summary>Flags：含子场景段。</summary>
        public const byte FlagHasSubScenes = 0x02;

        /// <summary>Flags：含 Tilemap 段（覆盖块清单）。</summary>
        public const byte FlagHasTilemap = 0x04;

        /// <summary>主存档文件名。</summary>
        public const string SaveFileName = "world.sav";

        /// <summary>写入中的临时文件名。</summary>
        public const string TempSaveFileName = "world.sav.tmp";

        /// <summary>元数据文件名。</summary>
        public const string MetadataFileName = "slot.meta.json";

        /// <summary>覆盖块子目录名。</summary>
        public const string ChunksDirName = "chunks";

        /// <summary>默认缩略图文件名。</summary>
        public const string ThumbnailFileName = "thumbnail.png";

        /// <summary>校验并跳过 32 字节全局头，返回解析出的头字段。</summary>
        internal static SaveHeader ReadHeader(BinaryReader br)
        {
            byte[] magic = br.ReadBytes(4);
            if (magic.Length < 4 ||
                magic[0] != Magic[0] || magic[1] != Magic[1] ||
                magic[2] != Magic[2] || magic[3] != Magic[3])
            {
                throw new InvalidDataException("[Save] Magic mismatch: expected 'SSAV'.");
            }

            var header = new SaveHeader
            {
                Version = br.ReadByte(),
                Flags = br.ReadByte(),
                Reserved0 = br.ReadUInt16(),
                CreatedUnixTime = br.ReadInt32(),
                PlayTimeTicks = br.ReadInt64(),
                SceneSectionCount = br.ReadUInt16(),
                TypeTableCount = br.ReadUInt16()
            };
            br.ReadBytes(12); // 保留对齐
            return header;
        }

        /// <summary>写出 32 字节全局头。</summary>
        internal static void WriteHeader(BinaryWriter bw, in SaveHeader header)
        {
            bw.Write(Magic);
            bw.Write(header.Version);
            bw.Write(header.Flags);
            bw.Write(header.Reserved0);
            bw.Write(header.CreatedUnixTime);
            bw.Write(header.PlayTimeTicks);
            bw.Write(header.SceneSectionCount);
            bw.Write(header.TypeTableCount);
            bw.Write(new byte[12]);
        }
    }

    /// <summary>全局头字段。</summary>
    internal struct SaveHeader
    {
        public byte Version;
        public byte Flags;
        public ushort Reserved0;
        public int CreatedUnixTime;
        public long PlayTimeTicks;
        public ushort SceneSectionCount;
        public ushort TypeTableCount;
    }
}
