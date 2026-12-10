using System;
using System.IO;

namespace StoneEngine.Tilemap.Setmx
{
    /// <summary>
    /// .setmx二进制运行时瓦片地图格式常量。
    /// </summary>
    internal static class SetmxFormat
    {
        public static readonly byte[] Magic = { 0x53, 0x54, 0x4D, 0x58 };

        // v2：图层 OffsetX/OffsetY 由 int（Tiled 式像素偏移）改为 float（图层中心相对世界原点的偏移）。
        // v3：Map Metadata 新增 CenterReference / CenterScope 两枚 int（居中参考矩形与作用范围），
        //     旧 v2 文件按新布局读取会错位，故升版本拒绝。
        // v4：Layer 段新增 OffsetUnit 一枚 int（偏移单位：Pixels=0 / Tile=1），位于 UserTag 之后。
        //     旧 v3 文件按新布局读取会在 UserTag 之后多读 4 字节导致后续字段错位，故升版本拒绝。
        // v5：TileLayerMask 重构，移除语义重复的 Ground/Wall（碰撞细分），仅保留 Render/Collision/Event/Object + 自定义位，
        //     位布局整体前移（Event/Object 由 bit4/5 移到 bit2/3）。旧 v4 文件按新位解读会把原 Ground/Wall 误读为 Event/Object，
        //     故升版本拒绝旧文件。
        // v6：新增分块段（FlagHasChunked=0x08）。Layer 段由"全量 int[] GID"改为
        //     "逐块 isEmpty(byte) + [cw,ch(ushort) + 数据(ushort GID 行优先，可选 RLE)]"，
        //     并在 Map Metadata 后新增 ChunkSize(int)。旧 v5 文件按 v6 布局读取会错位，
        //     故 v5 走旧整图分支（加载后由 TileLayer 自动切片分块）。
        // v7：Tilesets 段（分块写出器路径）每个瓦片集在 Animations 之后新增可选碰撞剖面段
        //     hasProfiles(bool) + 逐条 [localId(int)/shape(byte)/flags(byte)/friction(f32)/restitution(f32)/Custom:顶点表]。
        //     仅当任一瓦片集含 TileCollisionProfiles 时升 v7 写出（无剖面地图仍写 v6，旧缓存文件继续有效）。
        //     旧引擎读 v7 明确报 Unsupported version（与 v3→v4→v5 升级惯例一致）。
        // v8：Layer 属性段在 OffsetUnit 之后新增 TilesetName(string) —— 「本图层用哪个瓦片集」的显式绑定。
        //     多层瓦片集 FirstGid 相同时（WinForms 导出：每层一个瓦片集）GID 是**多义**的，
        //     此前只能全局查找 ⇒ 必然错配（Ground 的 1/2 被画成 Surface 的树/叶）。
        //     仅当任一图层含非空绑定名时升 v8 写出（无绑定地图仍写 v6/v7，旧缓存与旧引擎行为不变）；
        //     旧引擎读 v8 明确报 Unsupported version（与其他版本升级惯例一致），
        //     加载端 v6/v7 读出的绑定为空 ⇒ 自动走全局查找回退（向后兼容）。
        public const byte Version = 6;

        /// <summary>v7：瓦片集段新增碰撞剖面（TileCollisionProfiles，分块写出器路径）。</summary>
        public const byte Version7 = 7;

        /// <summary>v8：图层属性段新增 <see cref="TileLayerData.TilesetName"/>（图层 ↔ 瓦片集显式绑定）。</summary>
        public const byte Version8 = 8;

        /// <summary>旧版整图格式版本（由 <see cref="SetmxWriter.Write(StoneEngine.Tilemap.TileMapData, Stream)"/> 编辑器路径写出，加载器兼容读取）。</summary>
        public const byte Version5 = 5;

        public const byte FlagHasBackgroundColor = 0x01;

        public const byte FlagHasBaseDirectory = 0x02;

        /// <summary>
        /// v5 语义：预留未使用。v6 语义：chunk 级 RLE 压缩
        /// （每块独立编码为 (runLen:ushort, value:ushort) 序列，便于随机访问与流式解码）。
        /// </summary>
        public const byte FlagHasCompressedData = 0x04;

        /// <summary>v6：存在分块段（Layer 段为逐块布局，Map Metadata 后带 ChunkSize:int）。</summary>
        public const byte FlagHasChunked = 0x08;

        /// <summary>v7 碰撞剖面条目 flags 位：单边碰撞（one-way，从下方可穿、上方可站）。</summary>
        public const byte ProfileFlagOneWay = 0x01;

        public static void ValidateMagic(BinaryReader br)
        {
            byte[] actual = br.ReadBytes(4);
            if (actual.Length < 4 ||
                actual[0] != Magic[0] || actual[1] != Magic[1] ||
                actual[2] != Magic[2] || actual[3] != Magic[3])
            {
                throw new InvalidDataException(
                    "[Setmx] Magic mismatch: expected 'STMX'.");
            }
        }
    }
}