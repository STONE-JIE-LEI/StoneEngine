using System;
using System.Collections.Generic;
using System.IO;

namespace StoneEngine.Tilemap.Chunking
{
    /// <summary>
    /// 分块瓦片网格：以 <see cref="ChunkSize"/>×<see cref="ChunkSize"/> 瓦片为一块的
    /// ushort 紧凑存储（2 字节/格，0 = 空格），是分块模式下的<b>权威运行时数据源</b>
    /// （<see cref="TileLayerData.Data"/> 的 int[] 仅作为加载源，切片后可释放）。
    /// <para>
    /// 设计要点：
    /// <list type="bullet">
    /// <item>空块不分配：<c>_chunks</c> 中为 null 的块代表"全空"，内存按需增长；</item>
    /// <item>事件语义与 <see cref="Grid"/> 完全一致：单格写入值变化才抛
    ///       <see cref="CellChanged"/>，<see cref="LoadValues"/> 整块装载静默；</item>
    /// <item>脏标记按块记录，供存档系统只写修改过的块；</item>
    /// <item>非线程安全：与引擎其余部分一致，假定单一游戏线程访问。</item>
    /// </list>
    /// </para>
    /// </summary>
    public sealed class ChunkedTileGrid : ITileGrid
    {
        private readonly int _width;
        private readonly int _height;
        private readonly int _cellSize;
        private readonly int _chunkSize;
        private readonly int _chunksX;
        private readonly int _chunksY;
        private readonly GidStrategy _gidStrategy;

        // 行优先块数组：元素为 null = 空块（未装载/全空），否则为该块的 ushort[] 数据
        private ushort[]?[] _chunks;
        private readonly bool[] _dirty;

        // Compact 模式的双向查找表
        private readonly Dictionary<int, ushort>? _gidToLocal;
        private readonly List<int>? _localToGid;

        /// <summary>数据变化事件（分块网格不重建尺寸，当前不会触发；保留接口一致性）。</summary>
        public event EventHandler? DataChanged;

        /// <summary>单元格变化事件（单格写入且值变化时触发，携带全局坐标与 int 新旧值）。</summary>
        public event EventHandler<CellChangedEventArgs>? CellChanged;

        /// <summary>
        /// 构造分块瓦片网格。
        /// </summary>
        /// <param name="width">网格宽（瓦片数）。</param>
        /// <param name="height">网格高（瓦片数）。</param>
        /// <param name="cellSize">单元格像素尺寸。</param>
        /// <param name="chunkSize">单块边长（瓦片数，建议 2 的幂，钳制到 1~4096）。</param>
        /// <param name="gidStrategy">GID 编码策略。</param>
        public ChunkedTileGrid(int width, int height, int cellSize, int chunkSize,
            GidStrategy gidStrategy = GidStrategy.Validate)
        {
            _width = Math.Max(0, width);
            _height = Math.Max(0, height);
            _cellSize = Math.Max(1, cellSize);
            _chunkSize = Math.Clamp(chunkSize, 1, 4096);
            _chunksX = Math.Max(1, (_width + _chunkSize - 1) / _chunkSize);
            _chunksY = Math.Max(1, (_height + _chunkSize - 1) / _chunkSize);
            _chunks = new ushort[]?[_chunksX * _chunksY];
            _dirty = new bool[_chunksX * _chunksY];
            _gidStrategy = gidStrategy;
            if (gidStrategy == GidStrategy.Compact)
            {
                _gidToLocal = new Dictionary<int, ushort>();
                _localToGid = new List<int>();
            }
        }

        // ============ 尺寸与分块几何 ============

        /// <summary>网格宽（列数）。</summary>
        public int Width => _width;

        /// <summary>网格高（行数）。</summary>
        public int Height => _height;

        /// <summary>单元格像素尺寸。</summary>
        public int CellSize => _cellSize;

        /// <summary>单块边长（瓦片数）。</summary>
        public int ChunkSize => _chunkSize;

        /// <summary>横向块数。</summary>
        public int ChunkCountX => _chunksX;

        /// <summary>纵向块数。</summary>
        public int ChunkCountY => _chunksY;

        /// <summary>已装载（已分配）的块数。</summary>
        public int LoadedChunkCount => CountLoadedChunks();

        /// <summary>脏块数（修改过且尚未存档的块）。</summary>
        public int DirtyChunkCount => CountDirtyChunks();

        /// <summary>是否有任何脏块。</summary>
        public bool IsDirty => DirtyChunkCount > 0;

        /// <summary>已分配的单元格总数（仅计已装载块）。</summary>
        public int CellCount
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < _chunks.Length; i++)
                {
                    if (_chunks[i] is { } arr) sum += arr.Length;
                }
                return sum;
            }
        }

        /// <summary>网格是否为空（无任何已装载块）。</summary>
        public bool IsEmpty => LoadedChunkCount == 0;

        /// <summary>块 (cx,cy) 的实际宽（边缘块小于 <see cref="ChunkSize"/>）。</summary>
        public int ChunkWidth(int cx) => Math.Min(_chunkSize, _width - cx * _chunkSize);

        /// <summary>块 (cx,cy) 的实际高（边缘块小于 <see cref="ChunkSize"/>）。</summary>
        public int ChunkHeight(int cy) => Math.Min(_chunkSize, _height - cy * _chunkSize);

        /// <summary>坐标是否在网格范围内。</summary>
        public bool Contains(int x, int y) => (uint)x < (uint)_width && (uint)y < (uint)_height;

        /// <summary>块坐标是否在块网格范围内。</summary>
        public bool ContainsChunk(int cx, int cy) => (uint)cx < (uint)_chunksX && (uint)cy < (uint)_chunksY;

        private int ChunkIndex(int cx, int cy) => cy * _chunksX + cx;

        // ============ GID 编解码 ============

        private ushort EncodeGid(int gid)
        {
            if (gid == 0) return 0;
            if (_gidStrategy == GidStrategy.Validate)
            {
                if ((uint)gid > ushort.MaxValue)
                    throw new InvalidDataException(
                        $"瓦片 GID={gid} 超出 ushort 上限({ushort.MaxValue})。请减少瓦片种类，或改用 GidStrategy.Compact。");
                return (ushort)gid;
            }
            if (_gidToLocal!.TryGetValue(gid, out var local)) return local;
            if (_localToGid!.Count >= ushort.MaxValue)
                throw new InvalidDataException("GidStrategy.Compact 模式下去重 GID 数超过 65535。");
            local = (ushort)(_localToGid.Count + 1);
            _localToGid.Add(gid);
            _gidToLocal[gid] = local;
            return local;
        }

        private int DecodeGid(ushort stored)
        {
            if (stored == 0) return 0;
            return _gidStrategy == GidStrategy.Validate ? stored : _localToGid![stored - 1];
        }

        // ============ 单格读取（ITileGrid） ============

        /// <summary>获取指定位置的单元格（越界返回该坐标的空单元格，语义与 Grid 一致）。</summary>
        public Cell GetCell(int x, int y) => Contains(x, y) ? new Cell(x, y, GetValue(x, y)) : new Cell(x, y);

        /// <summary>尝试获取指定位置的单元格。</summary>
        public bool TryGetCell(int x, int y, out Cell cell)
        {
            if (Contains(x, y)) { cell = new Cell(x, y, GetValue(x, y)); return true; }
            cell = default;
            return false;
        }

        /// <summary>获取指定位置的值（越界或块未装载返回 0）。</summary>
        public int GetValue(int x, int y)
        {
            if (!Contains(x, y)) return 0;
            int cx = x / _chunkSize, cy = y / _chunkSize;
            var arr = _chunks[ChunkIndex(cx, cy)];
            if (arr is null) return 0;
            int cw = ChunkWidth(cx);
            return DecodeGid(arr[(y - cy * _chunkSize) * cw + (x - cx * _chunkSize)]);
        }

        // ============ 单格写入（ITileGrid） ============

        /// <summary>设置指定单元格的值（越界静默忽略；值未变化不触发事件；写入会标记所在块为脏）。</summary>
        public void SetCell(int x, int y, int value)
        {
            if (!Contains(x, y)) return;
            int cx = x / _chunkSize, cy = y / _chunkSize;
            int idx = ChunkIndex(cx, cy);
            int cw = ChunkWidth(cx), chh = ChunkHeight(cy);
            int li = (y - cy * _chunkSize) * cw + (x - cx * _chunkSize);
            ushort enc = EncodeGid(value);

            var arr = _chunks[idx];
            int old;
            if (arr is null)
            {
                if (enc == 0) return;                 // 空块写空 → 无事发生
                arr = new ushort[cw * chh];           // 按需分配
                _chunks[idx] = arr;
                old = 0;
            }
            else
            {
                old = DecodeGid(arr[li]);
                if (old == value) return;             // 值未变化
            }

            arr[li] = enc;
            _dirty[idx] = true;
            CellChanged?.Invoke(this, new CellChangedEventArgs(x, y, old, value));
        }

        /// <summary>按单元格对象写入（使用其 X / Y / Value）。</summary>
        public void SetCell(in Cell cell) => SetCell(cell.X, cell.Y, cell.Value);

        /// <summary>批量设置单元格（逐个触发事件）。</summary>
        public void SetCells(IEnumerable<Cell> cells)
        {
            if (cells == null) return;
            foreach (var cell in cells) SetCell(cell);
        }

        /// <summary>批量设置单元格（坐标三元组形式，逐个触发事件）。</summary>
        public void SetCells(IEnumerable<(int x, int y, int value)> cells)
        {
            if (cells == null) return;
            foreach (var (x, y, value) in cells) SetCell(x, y, value);
        }

        /// <summary>清除指定单元格（值设为 0）。</summary>
        public void ClearCell(int x, int y) => SetCell(x, y, 0);

        /// <summary>清除矩形区域内所有单元格（越界静默忽略）。</summary>
        public void ClearCells(int x, int y, int width, int height)
        {
            if (width <= 0 || height <= 0) return;
            for (int dy = 0; dy < height; dy++)
                for (int dx = 0; dx < width; dx++)
                    SetCell(x + dx, y + dy, 0);
        }

        /// <summary>矩形区域填充单元格（边界自动裁剪）。</summary>
        public void FillCells(int x, int y, int width, int height, int value)
        {
            if (width <= 0 || height <= 0) return;
            int x0 = Math.Max(0, x);
            int y0 = Math.Max(0, y);
            int x1 = Math.Min(_width - 1, x + width - 1);
            int y1 = Math.Min(_height - 1, y + height - 1);
            if (x0 > x1 || y0 > y1) return;
            for (int yy = y0; yy <= y1; yy++)
                for (int xx = x0; xx <= x1; xx++)
                    SetCell(xx, yy, value);
        }

        /// <summary>泛洪填充单元格（4 方向连通，迭代 BFS，无递归溢出风险）。</summary>
        public void FloodFillCell(int startX, int startY, int value)
        {
            if (!Contains(startX, startY)) return;
            int oldValue = GetValue(startX, startY);
            if (oldValue == value) return;

            var queue = new Queue<(int x, int y)>();
            queue.Enqueue((startX, startY));
            while (queue.Count > 0)
            {
                var (cx, cy) = queue.Dequeue();
                if (!Contains(cx, cy)) continue;
                if (GetValue(cx, cy) != oldValue) continue;
                SetCell(cx, cy, value);
                queue.Enqueue((cx + 1, cy));
                queue.Enqueue((cx - 1, cy));
                queue.Enqueue((cx, cy + 1));
                queue.Enqueue((cx, cy - 1));
            }
        }

        // ============ 整块装载 / 导出 ============

        /// <summary>
        /// 以行优先 int 数组整块装载（静默写入：不触发事件）。
        /// 全空块保持 null 不分配；长度不足的部分视为 0。
        /// </summary>
        public void LoadValues(ReadOnlySpan<int> values)
        {
            Array.Clear(_chunks);
            Array.Clear(_dirty);
            if (values.IsEmpty) return;

            if (_gidStrategy == GidStrategy.Compact)
            {
                foreach (var v in values)
                    if (v != 0) EncodeGid(v);   // 预建 LUT，避免装载中逐格扩容
            }

            int n = Math.Min(values.Length, _width * _height);
            for (int cy = 0; cy < _chunksY; cy++)
            {
                for (int cx = 0; cx < _chunksX; cx++)
                {
                    int x0 = cx * _chunkSize, y0 = cy * _chunkSize;
                    int cw = ChunkWidth(cx), chh = ChunkHeight(cy);

                    bool any = false;
                    for (int ly = 0; ly < chh && !any; ly++)
                    {
                        int rowStart = (y0 + ly) * _width + x0;
                        int count = Math.Min(cw, Math.Max(0, n - rowStart));
                        for (int lx = 0; lx < count; lx++)
                        {
                            if (values[rowStart + lx] != 0) { any = true; break; }
                        }
                    }
                    if (!any) continue;

                    var arr = new ushort[cw * chh];
                    for (int ly = 0; ly < chh; ly++)
                    {
                        int rowStart = (y0 + ly) * _width + x0;
                        int count = Math.Min(cw, Math.Max(0, n - rowStart));
                        for (int lx = 0; lx < count; lx++)
                            arr[ly * cw + lx] = EncodeGid(values[rowStart + lx]);
                    }
                    _chunks[ChunkIndex(cx, cy)] = arr;
                }
            }
        }

        /// <summary>
        /// 以行优先 ushort GID 数组整块装载（v6 格式 ChunkSource 直填路径；静默写入）。
        /// 语义同 <see cref="LoadValues(ReadOnlySpan{int})"/>，省去 int 中转。
        /// </summary>
        public void LoadValuesUshort(ReadOnlySpan<ushort> gids)
        {
            Array.Clear(_chunks);
            Array.Clear(_dirty);
            if (gids.IsEmpty) return;

            if (_gidStrategy == GidStrategy.Compact)
            {
                foreach (var v in gids)
                    if (v != 0) EncodeGid(v);
            }

            int n = Math.Min(gids.Length, _width * _height);
            for (int cy = 0; cy < _chunksY; cy++)
            {
                for (int cx = 0; cx < _chunksX; cx++)
                {
                    int x0 = cx * _chunkSize, y0 = cy * _chunkSize;
                    int cw = ChunkWidth(cx), chh = ChunkHeight(cy);

                    bool any = false;
                    for (int ly = 0; ly < chh && !any; ly++)
                    {
                        int rowStart = (y0 + ly) * _width + x0;
                        int count = Math.Min(cw, Math.Max(0, n - rowStart));
                        for (int lx = 0; lx < count; lx++)
                        {
                            if (gids[rowStart + lx] != 0) { any = true; break; }
                        }
                    }
                    if (!any) continue;

                    var arr = new ushort[cw * chh];
                    for (int ly = 0; ly < chh; ly++)
                    {
                        int rowStart = (y0 + ly) * _width + x0;
                        int count = Math.Min(cw, Math.Max(0, n - rowStart));
                        for (int lx = 0; lx < count; lx++)
                            arr[ly * cw + lx] = EncodeGid(gids[rowStart + lx]);
                    }
                    _chunks[ChunkIndex(cx, cy)] = arr;
                }
            }
        }

        /// <summary>导出全部单元格值（行优先 int 数组；未装载块区域为 0；保存/兼容用，按需调用）。</summary>
        public int[] ToValueArray()
        {
            var result = new int[_width * _height];
            for (int cy = 0; cy < _chunksY; cy++)
            {
                for (int cx = 0; cx < _chunksX; cx++)
                {
                    if (_chunks[ChunkIndex(cx, cy)] is not { } arr) continue;
                    int x0 = cx * _chunkSize, y0 = cy * _chunkSize;
                    int cw = ChunkWidth(cx);
                    for (int ly = 0; ly < ChunkHeight(cy); ly++)
                    {
                        int dstRow = (y0 + ly) * _width + x0;
                        int srcRow = ly * cw;
                        for (int lx = 0; lx < cw; lx++)
                            result[dstRow + lx] = DecodeGid(arr[srcRow + lx]);
                    }
                }
            }
            return result;
        }

        // ============ 枚举（ITileGrid） ============

        /// <summary>枚举单元格（仅已装载块；未装载块视为全空不产出）。</summary>
        public IEnumerable<Cell> EnumerateCells()
        {
            for (int cy = 0; cy < _chunksY; cy++)
            {
                for (int cx = 0; cx < _chunksX; cx++)
                {
                    if (_chunks[ChunkIndex(cx, cy)] is not { } arr) continue;
                    int x0 = cx * _chunkSize, y0 = cy * _chunkSize;
                    int cw = ChunkWidth(cx);
                    for (int ly = 0; ly < ChunkHeight(cy); ly++)
                        for (int lx = 0; lx < cw; lx++)
                            yield return new Cell(x0 + lx, y0 + ly, DecodeGid(arr[ly * cw + lx]));
                }
            }
        }

        /// <summary>枚举所有非空单元格（值 != 0；仅已装载块）。</summary>
        public IEnumerable<Cell> EnumerateNonEmptyCells()
        {
            for (int cy = 0; cy < _chunksY; cy++)
            {
                for (int cx = 0; cx < _chunksX; cx++)
                {
                    if (_chunks[ChunkIndex(cx, cy)] is not { } arr) continue;
                    int x0 = cx * _chunkSize, y0 = cy * _chunkSize;
                    int cw = ChunkWidth(cx);
                    for (int ly = 0; ly < ChunkHeight(cy); ly++)
                    {
                        for (int lx = 0; lx < cw; lx++)
                        {
                            int gid = DecodeGid(arr[ly * cw + lx]);
                            if (gid != 0)
                                yield return new Cell(x0 + lx, y0 + ly, gid);
                        }
                    }
                }
            }
        }

        // ============ chunk 级访问（热路径：渲染器 span 直读） ============

        /// <summary>块 (cx,cy) 是否已装载。</summary>
        public bool IsChunkLoaded(int cx, int cy) => ContainsChunk(cx, cy) && _chunks[ChunkIndex(cx, cy)] != null;

        /// <summary>枚举所有已装载块的坐标（调度器遍历用，零分配迭代器）。</summary>
        public IEnumerable<(int Cx, int Cy)> GetLoadedChunkCoords()
        {
            for (int cy = 0; cy < _chunksY; cy++)
            {
                for (int cx = 0; cx < _chunksX; cx++)
                {
                    if (_chunks[ChunkIndex(cx, cy)] != null)
                        yield return (cx, cy);
                }
            }
        }

        /// <summary>块 (cx,cy) 是否为脏（修改过）。</summary>
        public bool IsChunkDirty(int cx, int cy) => ContainsChunk(cx, cy) && _dirty[ChunkIndex(cx, cy)];

        /// <summary>把块 (cx,cy) 标记为干净（存档完成后调用）。</summary>
        public void MarkChunkClean(int cx, int cy)
        {
            if (ContainsChunk(cx, cy)) _dirty[ChunkIndex(cx, cy)] = false;
        }

        /// <summary>
        /// 获取块视图（渲染热路径零分配直读）。
        /// 块未装载返回 false（调用方按"全空"跳过）。
        /// </summary>
        public bool TryGetChunkView(int cx, int cy, out ChunkView view)
        {
            if (!ContainsChunk(cx, cy) || _chunks[ChunkIndex(cx, cy)] is not { } arr)
            {
                view = default;
                return false;
            }
            view = new ChunkView(cx * _chunkSize, cy * _chunkSize, ChunkWidth(cx), ChunkHeight(cy), arr);
            return true;
        }

        /// <summary>获取块数据的深拷贝（保存用）；块未装载返回 null。</summary>
        public ushort[]? GetChunkCopy(int cx, int cy)
        {
            if (!ContainsChunk(cx, cy)) return null;
            return _chunks[ChunkIndex(cx, cy)] is { } arr ? (ushort[])arr.Clone() : null;
        }

        /// <summary>
        /// 获取块数据的 <b>GID 形式</b>深拷贝（文件/存档写出用）：
        /// <see cref="GidStrategy.Validate"/> 模式等价 <see cref="GetChunkCopy"/>；
        /// <see cref="GidStrategy.Compact"/> 模式把局部 ID 反查回全局 GID，保证文件可移植。
        /// 块未装载返回 null。
        /// </summary>
        public ushort[]? GetChunkGidCopy(int cx, int cy)
        {
            if (!ContainsChunk(cx, cy)) return null;
            if (_chunks[ChunkIndex(cx, cy)] is not { } arr) return null;
            if (_gidStrategy == GidStrategy.Validate) return (ushort[])arr.Clone();
            var dst = new ushort[arr.Length];
            for (int i = 0; i < arr.Length; i++) dst[i] = (ushort)DecodeGid(arr[i]);
            return dst;
        }

        /// <summary>确保块已装载（未装载则分配零填充数组）；返回块数组供直读。</summary>
        public ushort[] EnsureChunkLoaded(int cx, int cy)
        {
            if (!ContainsChunk(cx, cy))
                throw new ArgumentOutOfRangeException(nameof(cx), $"chunk 坐标 ({cx},{cy}) 超出块网格范围。");
            int idx = ChunkIndex(cx, cy);
            if (_chunks[idx] is { } arr) return arr;
            arr = new ushort[ChunkWidth(cx) * ChunkHeight(cy)];
            _chunks[idx] = arr;
            return arr;
        }

        /// <summary>用原始块数据装载指定块（覆盖加载；块内格式 = 行优先 ushort GID）。</summary>
        public void LoadChunkData(int cx, int cy, ReadOnlySpan<ushort> data)
        {
            if (!ContainsChunk(cx, cy))
                throw new ArgumentOutOfRangeException(nameof(cx), $"chunk 坐标 ({cx},{cy}) 超出块网格范围。");
            int cw = ChunkWidth(cx), chh = ChunkHeight(cy);
            if (data.Length != cw * chh)
                throw new ArgumentException($"chunk 数据长度 {data.Length} 与块尺寸 {cw}×{chh} 不符。", nameof(data));

            bool any = false;
            foreach (var v in data) { if (v != 0) { any = true; break; } }
            int idx = ChunkIndex(cx, cy);
            if (!any) { _chunks[idx] = null; _dirty[idx] = true; return; }

            var arr = new ushort[cw * chh];
            for (int i = 0; i < data.Length; i++) arr[i] = EncodeGid(data[i]);
            _chunks[idx] = arr;
            _dirty[idx] = true;
        }

        /// <summary>卸载块（数据直接丢弃；返回卸载前是否已装载）。脏块应由调用方先行存档。</summary>
        public bool UnloadChunk(int cx, int cy)
        {
            if (!ContainsChunk(cx, cy)) return false;
            int idx = ChunkIndex(cx, cy);
            bool had = _chunks[idx] != null;
            _chunks[idx] = null;
            _dirty[idx] = false;
            return had;
        }

        // ============ 内部统计 ============

        private int CountLoadedChunks()
        {
            int count = 0;
            for (int i = 0; i < _chunks.Length; i++)
                if (_chunks[i] != null) count++;
            return count;
        }

        private int CountDirtyChunks()
        {
            int count = 0;
            for (int i = 0; i < _dirty.Length; i++)
                if (_dirty[i]) count++;
            return count;
        }
    }
}
