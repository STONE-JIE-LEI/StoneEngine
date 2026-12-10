using System;

namespace StoneEngine.Tilemap.Chunking
{
    /// <summary>
    /// GID 编码策略：决定分块网格内 ushort 单元与全局瓦片 ID（GID）的映射方式。
    /// </summary>
    public enum GidStrategy
    {
        /// <summary>
        /// 直接校验（默认）：chunk 内直接存全局 GID（0 = 空格）。
        /// 加载/写入时若 GID 超出 ushort 上限（65535）立即抛 <see cref="InvalidDataException"/>。
        /// 渲染查表路径零开销。
        /// </summary>
        Validate,

        /// <summary>
        /// 紧凑映射：构建「GID → 局部 ID(1..65535)」查找表，chunk 内存局部 ID，
        /// 读取时经数组下标反查回 GID。任意 GID 集合都能塞进 ushort 存储，
        /// 代价是读写各多一次字典/数组查找。
        /// </summary>
        Compact,
    }

    /// <summary>
    /// 分块调度模式（由 <see cref="ChunkManager"/> 消费）。
    /// </summary>
    public enum ChunkingMode
    {
        /// <summary>
        /// 常驻（默认）：所有 chunk 在 <c>TileMap.SetData</c> 时一次性切片常驻内存，
        /// 运行期无加载/卸载开销。适合千万级以内的世界（ushort 存储约 2B/格）。
        /// </summary>
        Resident,

        /// <summary>
        /// 流式：以相机为中心按半径动态加载/卸载 chunk；
        /// 未修改的 chunk 卸载即丢弃，修改过（脏）的 chunk 先写存档目录再卸载。
        /// 适合超大世界或需要限制内存的平台。
        /// </summary>
        Streaming,
    }

    /// <summary>
    /// 瓦片分块配置：由 <see cref="TileMap"/> 持有并下发给
    /// <see cref="TileLayer"/>（选择网格实现）与 <see cref="ChunkManager"/>（调度策略）。
    /// <para><see cref="Enabled"/>=false 时完全回退到朴素 <see cref="Grid"/> 全图行为。</para>
    /// </summary>
    public sealed class TileChunkingOptions
    {
        /// <summary>是否启用分块存储（false = 使用传统稠密 Grid，行为与升级前一致）。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>单块边长（瓦片数）。默认 64（64×64=4096 格/块，2B/格 ≈ 8KB/块）。</summary>
        public int ChunkSize { get; set; } = 64;

        /// <summary>GID 编码策略（默认 <see cref="GidStrategy.Validate"/>）。</summary>
        public GidStrategy GidStrategy { get; set; } = GidStrategy.Validate;

        /// <summary>调度模式（默认 <see cref="ChunkingMode.Resident"/> 常驻）。</summary>
        public ChunkingMode Mode { get; set; } = ChunkingMode.Resident;

        /// <summary>Streaming 模式：相机周围保留加载的 chunk 半径。</summary>
        public int LoadRadiusChunks { get; set; } = 3;

        /// <summary>Streaming 模式：超出该半径即卸载（应大于 <see cref="LoadRadiusChunks"/> 留滞回差）。</summary>
        public int UnloadRadiusChunks { get; set; } = 4;

        /// <summary>Streaming 模式：每帧最多执行的加载/卸载操作数（分帧预算，防卡顿）。</summary>
        public int MaxOperationsPerFrame { get; set; } = 8;

        /// <summary>预置的「禁用分块」配置（共享只读实例）。</summary>
        public static TileChunkingOptions Disabled { get; } = new() { Enabled = false };
    }
}
