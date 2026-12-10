namespace StoneEngine.Tilemap.Chunking
{
    /// <summary>
    /// 一个<b>覆盖块</b>（玩家对地图的修改增量）的完整数据。
    /// <para>
    /// 覆盖块是 Tilemap 持久化的最小单元：某块被改脏后，整块 GID 数据被记录为覆盖，
    /// 加载时优先于 v6 源文件。存档系统通过 <see cref="ChunkManager.CaptureOverrides"/> /
    /// <see cref="ChunkManager.ApplyOverrides"/> 把它整体搬进/搬出 <c>world.sav</c>，
    /// 使每个存档槽的地图状态自包含。
    /// </para>
    /// </summary>
    public sealed class ChunkOverride
    {
        /// <summary>图层索引。</summary>
        public int LayerIndex { get; init; }

        /// <summary>块列坐标。</summary>
        public int ChunkX { get; init; }

        /// <summary>块行坐标。</summary>
        public int ChunkY { get; init; }

        /// <summary>块宽（格）。</summary>
        public ushort Width { get; init; }

        /// <summary>块高（格）。</summary>
        public ushort Height { get; init; }

        /// <summary>GID 数据（行优先，长度 = <see cref="Width"/> × <see cref="Height"/>）；<see langword="null"/> 表示"空覆盖"（整块被清空）。</summary>
        public ushort[]? Gids { get; init; }
    }
}
