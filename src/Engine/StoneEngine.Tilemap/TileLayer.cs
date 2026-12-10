using System;
using System.Collections.Generic;
using StoneEngine.Tilemap.Chunking;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// 运行期瓦片图层：封装 <see cref="TileLayerData"/> 的 GID 网格 + 边界安全索引器。
    /// 内部持有 <see cref="ITileGrid"/> 运行时数据层——按 <see cref="TileChunkingOptions"/>
    /// 选择 <see cref="Grid"/>（稠密全图）或 <see cref="ChunkedTileGrid"/>（分块紧凑，
    /// 权威数据源，<see cref="TileLayerData.Data"/> 切片后可释放），并把单元格变化事件转发为图层事件。
    /// </summary>
    public sealed class TileLayer
    {
        private readonly ITileGrid _grid;
        private TileLayerMask _effectiveMask;

        /// <summary>原始图层数据。</summary>
        public TileLayerData Data { get; }

        /// <summary>内部网格（运行期数据层，供瓦片操作使用）。</summary>
        public ITileGrid Grid => _grid;

        /// <summary>分块网格视图：分块模式下为底层 <see cref="ChunkedTileGrid"/>，否则为 null。</summary>
        public ChunkedTileGrid? ChunkedGrid => _grid as ChunkedTileGrid;

        /// <summary>是否启用了分块存储。</summary>
        public bool IsChunked => _grid is ChunkedTileGrid;

        /// <summary>图层变化事件。</summary>
        public event EventHandler<TileChangedEventArgs>? TileChanged;

        /// <summary>生效掩码变化事件（<see cref="SetMask"/> 改变掩码时触发）。</summary>
        public event EventHandler<LayerMaskChangedEventArgs>? MaskChanged;

        /// <summary>构造运行期图层（稠密 Grid，行为与升级前一致）。</summary>
        /// <param name="data">图层数据。</param>
        /// <param name="tileWidth">瓦片宽度（用于初始化网格单元格尺寸）。</param>
        public TileLayer(TileLayerData data, int tileWidth = 1)
            : this(data, tileWidth, null)
        {
        }

        /// <summary>
        /// 构造运行期图层（可指定分块配置）。
        /// <paramref name="chunking"/> 为 null 或 <see cref="TileChunkingOptions.Enabled"/>=false
        /// 时使用稠密 <see cref="Grid"/>；否则使用 <see cref="ChunkedTileGrid"/>（ushort 紧凑存储）。
        /// </summary>
        /// <param name="data">图层数据。</param>
        /// <param name="tileWidth">瓦片宽度（用于初始化网格单元格尺寸）。</param>
        /// <param name="chunking">分块配置；null = 不分块。</param>
        public TileLayer(TileLayerData data, int tileWidth, TileChunkingOptions? chunking)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            if (chunking is { Enabled: true })
            {
                _grid = new ChunkedTileGrid(
                    data.Width, data.Height, Math.Max(1, tileWidth),
                    chunking.ChunkSize, chunking.GidStrategy);
            }
            else
            {
                var grid = new Grid();
                grid.Resize(data.Width, data.Height, Math.Max(1, tileWidth));
                _grid = grid;
            }
            InitializeCellsFromData();
            _grid.CellChanged += OnCellChanged;
            _effectiveMask = data.Mask;
        }

        // ============ 生效掩码（运行期动态开关） ============

        /// <summary>
        /// 运行期生效掩码（初始 = <see cref="TileLayerData.Mask"/>）。
        /// <para>
        /// 引擎内所有掩码判定（渲染 / 阴影遮挡 / 功能组件 / 可行走判定 / 掩码查询）
        /// 一律读取本值而非 <see cref="TileLayerData.Mask"/>——后者是编辑器与序列化用的
        /// 设计期值，只随 <see cref="ResetMask"/> 还原。这样"临时关掉某个功能"不会污染地图数据。
        /// </para>
        /// </summary>
        public TileLayerMask Mask => _effectiveMask;

        /// <summary>启用掩码位（把 mask 中为 1 的位加进生效掩码）。</summary>
        /// <param name="mask">要启用的掩码位（None 为空操作）。</param>
        public void EnableMask(TileLayerMask mask) => SetMask(_effectiveMask | mask);

        /// <summary>禁用掩码位（把 mask 中为 1 的位从生效掩码中移除）。</summary>
        /// <param name="mask">要禁用的掩码位（None 为空操作）。</param>
        public void DisableMask(TileLayerMask mask) => SetMask(_effectiveMask & ~mask);

        /// <summary>切换掩码位（已启用则禁用，未启用则启用）。</summary>
        /// <param name="mask">要切换的掩码位。</param>
        public void ToggleMask(TileLayerMask mask) => SetMask(_effectiveMask ^ mask);

        /// <summary>直接覆写生效掩码（值未变化则不触发 <see cref="MaskChanged"/>）。</summary>
        /// <param name="mask">新的生效掩码。</param>
        public void SetMask(TileLayerMask mask)
        {
            if (_effectiveMask == mask) return;
            var old = _effectiveMask;
            _effectiveMask = mask;
            MaskChanged?.Invoke(this, new LayerMaskChangedEventArgs(old, mask));
        }

        /// <summary>生效掩码是否包含 mask 中任一位。</summary>
        /// <param name="mask">掩码。</param>
        /// <returns>命中任一位返回 true（mask 为 None 时恒返回 false）。</returns>
        public bool IsMaskEnabled(TileLayerMask mask) => (_effectiveMask & mask) != 0;

        /// <summary>把生效掩码还原为设计期值 <see cref="TileLayerData.Mask"/>。</summary>
        public void ResetMask() => SetMask(Data.Mask);

        private void InitializeCellsFromData()
        {
            // 静默整块载入：构造期无需逐格事件通知（此时 CellChanged 尚未挂接）。
            // 分块模式优先使用 ushort ChunkSource（v6 直填路径），省去 int 中转。
            if (_grid is ChunkedTileGrid cg && Data.ChunkSource is { Length: > 0 } src)
            {
                cg.LoadValuesUshort(src);
                if (src.Length >= Data.Width * Data.Height) Data.Data = Array.Empty<int>();
            }
            else
            {
                _grid.LoadValues(Data.Data);
            }
        }

        private void OnCellChanged(object? sender, CellChangedEventArgs e)
        {
            // 分块模式下 ChunkedTileGrid 是权威数据源（Data.Data 可能已释放），不回写；
            // 稠密模式保持原行为：同步回写源数据数组。
            if (_grid is not ChunkedTileGrid &&
                e.X >= 0 && e.X < Data.Width && e.Y >= 0 && e.Y < Data.Height)
            {
                int idx = e.Y * Data.Width + e.X;
                if (idx < Data.Data.Length)
                    Data.Data[idx] = e.NewValue;
            }

            // 转发瓦片变化事件
            TileChanged?.Invoke(this, new TileChangedEventArgs(-1, e.X, e.Y, e.OldValue, e.NewValue));
        }

        /// <summary>
        /// 释放图层数据源 int[]（<see cref="TileLayerData.Data"/>）。
        /// <para>
        /// 分块模式下权威数据源是 <see cref="ChunkedTileGrid"/>（ushort 紧凑存储），
        /// 切片完成后调用本方法可释放 int[] 消除双份存储（千万级图层约省 80MB）。
        /// 调用后 <see cref="TileLayerData.Data"/> 变为空数组，运行时改瓦片不再回写；
        /// 若后续需要整图 int[]（如序列化），请改用 <see cref="ITileGrid.ToValueArray"/>。
        /// </para>
        /// </summary>
        public void ReleaseSourceData() => Data.Data = Array.Empty<int>();

        // ============ 瓦片操作 API ============

        /// <summary>获取指定位置的瓦片单元格（含坐标与 GID）。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <returns>瓦片单元格；越界返回该坐标的空单元格（GID = 0）。</returns>
        public Cell GetTileCell(int x, int y) => _grid.GetCell(x, y);

        /// <summary>获取指定瓦片的 GID。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <returns>GID；越界或空瓦片返回 0。</returns>
        public int GetTile(int x, int y) => _grid.GetValue(x, y);

        /// <summary>设置单个瓦片。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <param name="gid">GID。</param>
        public void SetTile(int x, int y, int gid) => _grid.SetCell(x, y, gid);

        /// <summary>按单元格对象设置瓦片（使用其 X / Y / Value）。</summary>
        /// <param name="cell">瓦片单元格。</param>
        public void SetTile(in Cell cell) => _grid.SetCell(cell);

        /// <summary>批量设置瓦片（单元格形式）。</summary>
        /// <param name="cells">瓦片单元格序列。</param>
        public void SetTiles(IEnumerable<Cell> cells) => _grid.SetCells(cells);

        /// <summary>批量设置瓦片（坐标三元组形式）。</summary>
        /// <param name="tiles">(x, y, gid) 三元组序列。</param>
        public void SetTiles(IEnumerable<(int x, int y, int gid)> tiles)
        {
            if (tiles == null) return;
            foreach (var (x, y, gid) in tiles)
                _grid.SetCell(x, y, gid);
        }

        /// <summary>清除指定瓦片。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        public void ClearTile(int x, int y) => _grid.ClearCell(x, y);

        /// <summary>清除矩形区域内所有瓦片。</summary>
        /// <param name="x">区域左上角列坐标。</param>
        /// <param name="y">区域左上角行坐标。</param>
        /// <param name="width">区域宽度（格）。</param>
        /// <param name="height">区域高度（格）。</param>
        public void ClearTiles(int x, int y, int width, int height) => _grid.ClearCells(x, y, width, height);

        /// <summary>矩形区域填充瓦片（边界自动裁剪）。</summary>
        /// <param name="x">区域左上角列坐标。</param>
        /// <param name="y">区域左上角行坐标。</param>
        /// <param name="width">区域宽度（格）。</param>
        /// <param name="height">区域高度（格）。</param>
        /// <param name="gid">填充 GID。</param>
        public void FillTiles(int x, int y, int width, int height, int gid) => _grid.FillCells(x, y, width, height, gid);

        /// <summary>泛洪填充瓦片（4 方向连通，迭代 BFS，无递归溢出风险）。</summary>
        /// <param name="x">起始列坐标。</param>
        /// <param name="y">起始行坐标。</param>
        /// <param name="gid">填充 GID。</param>
        public void FloodFill(int x, int y, int gid) => _grid.FloodFillCell(x, y, gid);

        /// <summary>枚举图层内所有非空瓦片（行优先）。</summary>
        /// <returns>非空瓦片单元格序列。</returns>
        public IEnumerable<Cell> EnumerateNonEmptyTiles() => _grid.EnumerateNonEmptyCells();

        // ============ 索引器（保留兼容性） ============

        /// <summary>
        /// 取或设置瓦片 GID（越界 get 返回 0 = 空瓦片，越界 set 忽略，不抛异常）。
        /// </summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        public int this[int x, int y]
        {
            get => GetTile(x, y);
            set => SetTile(x, y, value);
        }

        /// <summary>触发 TileChanged 事件（供 TileMap 替换 layerIndex 后转发）。</summary>
        /// <param name="layerIndex">图层索引。</param>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <param name="oldGid">原 GID。</param>
        /// <param name="newGid">新 GID。</param>
        internal void RaiseTileChanged(int layerIndex, int x, int y, int oldGid, int newGid)
        {
            TileChanged?.Invoke(this, new TileChangedEventArgs(layerIndex, x, y, oldGid, newGid));
        }
    }

    /// <summary>
    /// 图层生效掩码变化事件参数（<see cref="TileLayer.SetMask"/> 触发）。
    /// </summary>
    public sealed class LayerMaskChangedEventArgs : EventArgs
    {
        /// <summary>变化前的生效掩码。</summary>
        public TileLayerMask OldMask { get; }

        /// <summary>变化后的生效掩码。</summary>
        public TileLayerMask NewMask { get; }

        /// <summary>本次变化净新增的掩码位（NewMask 有而 OldMask 没有）。</summary>
        public TileLayerMask Added => NewMask & ~OldMask;

        /// <summary>本次变化净移除的掩码位（OldMask 有而 NewMask 没有）。</summary>
        public TileLayerMask Removed => OldMask & ~NewMask;

        /// <summary>构造事件参数。</summary>
        /// <param name="oldMask">变化前的生效掩码。</param>
        /// <param name="newMask">变化后的生效掩码。</param>
        public LayerMaskChangedEventArgs(TileLayerMask oldMask, TileLayerMask newMask)
        {
            OldMask = oldMask;
            NewMask = newMask;
        }
    }
}
