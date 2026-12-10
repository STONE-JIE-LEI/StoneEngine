namespace StoneEngine.Save
{
    /// <summary>
    /// 存档中一个 Tilemap 覆盖块清单条目（只读诊断用，不含块数据）。
    /// <para>
    /// 由 <see cref="SaveSystem.ReadSavedChunkManifest"/> 返回，用于确认"某个槽位到底带了哪些地图改动"，
    /// 以及验证存档的<b>自包含性</b>（不依赖槽位目录里残留的 <c>.chunk</c> 文件）。
    /// </para>
    /// </summary>
    public readonly struct SavedChunkInfo
    {
        /// <summary>图层索引。</summary>
        public int LayerIndex { get; }

        /// <summary>块列坐标。</summary>
        public int ChunkX { get; }

        /// <summary>块行坐标。</summary>
        public int ChunkY { get; }

        /// <summary>块宽（格）。</summary>
        public ushort Width { get; }

        /// <summary>块高（格）。</summary>
        public ushort Height { get; }

        /// <summary>是否携带 GID 数据（false = "空覆盖"，即该块被整体清空）。</summary>
        public bool HasData { get; }

        /// <summary>构造条目。</summary>
        public SavedChunkInfo(int layerIndex, int chunkX, int chunkY, ushort width, ushort height, bool hasData)
        {
            LayerIndex = layerIndex;
            ChunkX = chunkX;
            ChunkY = chunkY;
            Width = width;
            Height = height;
            HasData = hasData;
        }

        /// <inheritdoc />
        public override string ToString() => $"L{LayerIndex}_C{ChunkX}_{ChunkY} ({Width}×{Height}, {HasData})";
    }
}
