using System;
using System.Collections.Generic;
using StoneEngine.Tilemap.Chunking;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// 通用网格数据结构：以 <see cref="Cell"/> 结构体为最小单位，行优先一维数组存储。
    /// <para>
    /// 作为纯粹的网格数据层，本身不包含任何瓦片地图特定概念（瓦片集、图层、方向等）；
    /// 瓦片地图语义由 <see cref="TileLayer"/> / <see cref="TileMap"/> 负责。
    /// </para>
    /// <para>
    /// 设计原则：
    /// <list type="bullet">
    /// <item>纯数据结构：不继承 <c>Component</c>，由 <see cref="TileLayer"/> 直接持有；</item>
    /// <item>存储单元统一为 <see cref="Cell"/>（坐标 + 值），不再散落裸 <c>int</c>；</item>
    /// <item>越界读取一律返回空单元格（值 0），越界写入静默忽略，不抛异常；</item>
    /// <item>单格写入触发 <see cref="CellChanged"/>，整块写入（<see cref="LoadValues"/>）静默。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 分块化改造后本类实现 <see cref="Chunking.ITileGrid"/>（稠密全图实现），
    /// 与 <see cref="Chunking.ChunkedTileGrid"/>（分块紧凑实现）可互换——由
    /// <see cref="TileLayer"/> 按 <see cref="TileChunkingOptions.Enabled"/> 选择。
    /// </para>
    /// </summary>
    public sealed class Grid : ITileGrid
    {
        private int _width;
        private int _height;
        private int _cellSize;
        private Cell[] _cells = Array.Empty<Cell>();

        /// <summary>数据变化事件（网格尺寸重建时触发）。</summary>
        public event EventHandler? DataChanged;

        /// <summary>单元格变化事件（单个单元格值改变时触发）。</summary>
        public event EventHandler<CellChangedEventArgs>? CellChanged;

        /// <summary>网格宽度（列数）。</summary>
        public int Width => _width;

        /// <summary>网格高度（行数）。</summary>
        public int Height => _height;

        /// <summary>单元格像素尺寸。</summary>
        public int CellSize => _cellSize;

        /// <summary>单元格总数。</summary>
        public int CellCount => _cells.Length;

        /// <summary>网格是否为空（无任何单元格）。</summary>
        public bool IsEmpty => _cells.Length == 0;

        /// <summary>设置网格尺寸并重建数据（原有内容全部丢弃，新单元格一律为空）。</summary>
        /// <param name="width">列数（负值钳到 0）。</param>
        /// <param name="height">行数（负值钳到 0）。</param>
        /// <param name="cellSize">单元格像素尺寸（小于 1 钳到 1）。</param>
        public void Resize(int width, int height, int cellSize)
        {
            _width = Math.Max(0, width);
            _height = Math.Max(0, height);
            _cellSize = Math.Max(1, cellSize);
            _cells = new Cell[_width * _height];
            for (int y = 0; y < _height; y++)
                for (int x = 0; x < _width; x++)
                    _cells[y * _width + x] = new Cell(x, y);
            DataChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>坐标是否在网格范围内。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <returns>在范围内返回 true。</returns>
        public bool Contains(int x, int y) => (uint)x < (uint)_width && (uint)y < (uint)_height;

        /// <summary>按行优先排布换算一维下标（越界返回 -1）。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <returns>一维下标；越界返回 -1。</returns>
        public int IndexOf(int x, int y) => Contains(x, y) ? y * _width + x : -1;

        // ============ 读取 ============

        /// <summary>
        /// 获取指定位置的单元格对象。
        /// 越界时返回一个位于该坐标、值为 0 的空单元格（而非 <c>default</c>），
        /// 便于调用方安全读取 <see cref="Cell.X"/> / <see cref="Cell.Y"/>。
        /// </summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <returns>单元格；越界返回该坐标的空单元格。</returns>
        public Cell GetCell(int x, int y) => Contains(x, y) ? _cells[y * _width + x] : new Cell(x, y);

        /// <summary>尝试获取指定位置的单元格。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <param name="cell">取到的单元格；越界时为 <c>default</c>。</param>
        /// <returns>命中网格范围返回 true。</returns>
        public bool TryGetCell(int x, int y, out Cell cell)
        {
            if (Contains(x, y)) { cell = _cells[y * _width + x]; return true; }
            cell = default;
            return false;
        }

        /// <summary>按一维下标（行优先）获取单元格；越界返回 <c>default</c>。</summary>
        /// <param name="index">一维下标。</param>
        /// <returns>单元格；越界返回 <c>default</c>。</returns>
        public Cell GetCellAt(int index) => (uint)index < (uint)_cells.Length ? _cells[index] : default;

        /// <summary>获取指定单元格的值（快捷路径，越界返回 0）。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <returns>单元格值；越界返回 0。</returns>
        public int GetValue(int x, int y) => Contains(x, y) ? _cells[y * _width + x].Value : 0;

        // ============ 写入 ============

        /// <summary>设置指定单元格的值（值未变化则不触发事件）。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <param name="value">新值。</param>
        public void SetCell(int x, int y, int value)
        {
            if (!Contains(x, y)) return;
            int index = y * _width + x;
            ref Cell cell = ref _cells[index];
            int oldValue = cell.Value;
            if (oldValue == value) return;
            cell.Value = value;
            CellChanged?.Invoke(this, new CellChangedEventArgs(x, y, oldValue, value));
        }

        /// <summary>按单元格对象写入（使用其 <see cref="Cell.X"/> / <see cref="Cell.Y"/> / <see cref="Cell.Value"/>）。</summary>
        /// <param name="cell">单元格。</param>
        public void SetCell(in Cell cell) => SetCell(cell.X, cell.Y, cell.Value);

        /// <summary>批量设置单元格（逐个触发 <see cref="CellChanged"/>）。</summary>
        /// <param name="cells">单元格序列。</param>
        public void SetCells(IEnumerable<Cell> cells)
        {
            if (cells == null) return;
            foreach (var cell in cells) SetCell(cell);
        }

        /// <summary>批量设置单元格（坐标三元组形式，逐个触发 <see cref="CellChanged"/>）。</summary>
        /// <param name="cells">(x, y, value) 三元组序列。</param>
        public void SetCells(IEnumerable<(int x, int y, int value)> cells)
        {
            if (cells == null) return;
            foreach (var (x, y, value) in cells) SetCell(x, y, value);
        }

        /// <summary>清除指定单元格（值设为 0）。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        public void ClearCell(int x, int y) => SetCell(x, y, 0);

        /// <summary>清除矩形区域内所有单元格。</summary>
        /// <param name="x">区域左上角列坐标。</param>
        /// <param name="y">区域左上角行坐标。</param>
        /// <param name="width">区域宽度（格）。</param>
        /// <param name="height">区域高度（格）。</param>
        public void ClearCells(int x, int y, int width, int height)
        {
            if (width <= 0 || height <= 0) return;
            for (int dy = 0; dy < height; dy++)
                for (int dx = 0; dx < width; dx++)
                    SetCell(x + dx, y + dy, 0);
        }

        /// <summary>清除全部单元格（保留网格尺寸）。</summary>
        public void Clear() => ClearCells(0, 0, _width, _height);

        /// <summary>矩形区域填充单元格（边界自动裁剪）。</summary>
        /// <param name="x">区域左上角列坐标。</param>
        /// <param name="y">区域左上角行坐标。</param>
        /// <param name="width">区域宽度（格）。</param>
        /// <param name="height">区域高度（格）。</param>
        /// <param name="value">填充值。</param>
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

        /// <summary>全部单元格填充为同一值。</summary>
        /// <param name="value">填充值。</param>
        public void Fill(int value) => FillCells(0, 0, _width, _height, value);

        /// <summary>泛洪填充单元格（4 方向连通，迭代 BFS，无递归溢出风险）。</summary>
        /// <param name="startX">起始列坐标。</param>
        /// <param name="startY">起始行坐标。</param>
        /// <param name="value">填充值。</param>
        public void FloodFillCell(int startX, int startY, int value)
        {
            if (!Contains(startX, startY)) return;
            int oldValue = _cells[startY * _width + startX].Value;
            if (oldValue == value) return;

            var queue = new Queue<(int x, int y)>();
            queue.Enqueue((startX, startY));
            // 使用 SetCell 触发事件链；出队后先判断再写入，避免重复入队导致死循环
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

        // ============ 整块存取 ============

        /// <summary>
        /// 以行优先一维数组整块载入单元格值（静默写入：不触发 <see cref="CellChanged"/> / <see cref="DataChanged"/>）。
        /// 用于构造期初始化或整块回填等不需要逐格事件通知的场景。
        /// </summary>
        /// <param name="values">行优先值数组；长度不足的部分保持原值，超出的部分忽略。</param>
        public void LoadValues(ReadOnlySpan<int> values)
        {
            int n = Math.Min(values.Length, _cells.Length);
            for (int i = 0; i < n; i++)
                _cells[i].Value = values[i];
        }

        /// <summary>导出全部单元格值（行优先一维数组，与 <see cref="LoadValues"/> 互逆）。</summary>
        /// <returns>值数组副本。</returns>
        public int[] ToValueArray()
        {
            var result = new int[_cells.Length];
            for (int i = 0; i < _cells.Length; i++)
                result[i] = _cells[i].Value;
            return result;
        }

        /// <summary>把当前值写回目标数组（行优先）；目标长度不足时只写前 min 个。</summary>
        /// <param name="destination">目标数组。</param>
        /// <returns>实际写入的元素数。</returns>
        public int CopyValuesTo(int[] destination)
        {
            if (destination == null) return 0;
            int n = Math.Min(destination.Length, _cells.Length);
            for (int i = 0; i < n; i++)
                destination[i] = _cells[i].Value;
            return n;
        }

        // ============ 视图 / 枚举 ============

        /// <summary>获取底层单元格数组（只读视图）。</summary>
        /// <returns>单元格只读跨度。</returns>
        public ReadOnlySpan<Cell> GetCellData() => _cells;

        /// <summary>复制出一份单元格数组快照。</summary>
        /// <returns>单元格数组副本。</returns>
        public Cell[] ToArray() => (Cell[])_cells.Clone();

        /// <summary>枚举全部单元格（行优先）。</summary>
        /// <returns>单元格序列。</returns>
        public IEnumerable<Cell> EnumerateCells()
        {
            for (int i = 0; i < _cells.Length; i++)
                yield return _cells[i];
        }

        /// <summary>枚举所有非空单元格（值 != 0，行优先）。</summary>
        /// <returns>非空单元格序列。</returns>
        public IEnumerable<Cell> EnumerateNonEmptyCells()
        {
            for (int i = 0; i < _cells.Length; i++)
            {
                if (_cells[i].Value != 0)
                    yield return _cells[i];
            }
        }
    }

    /// <summary>
    /// 单元格变化事件参数。
    /// </summary>
    public sealed class CellChangedEventArgs : EventArgs
    {
        /// <summary>列坐标。</summary>
        public int X { get; }

        /// <summary>行坐标。</summary>
        public int Y { get; }

        /// <summary>变化前的值。</summary>
        public int OldValue { get; }

        /// <summary>变化后的值。</summary>
        public int NewValue { get; }

        /// <summary>变化前的单元格。</summary>
        public Cell OldCell => new Cell(X, Y, OldValue);

        /// <summary>变化后的单元格。</summary>
        public Cell NewCell => new Cell(X, Y, NewValue);

        /// <summary>构造事件参数。</summary>
        /// <param name="x">列坐标。</param>
        /// <param name="y">行坐标。</param>
        /// <param name="oldValue">变化前的值。</param>
        /// <param name="newValue">变化后的值。</param>
        public CellChangedEventArgs(int x, int y, int oldValue, int newValue)
        {
            X = x;
            Y = y;
            OldValue = oldValue;
            NewValue = newValue;
        }
    }
}
