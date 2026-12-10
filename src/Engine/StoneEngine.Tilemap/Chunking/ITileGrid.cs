using System;
using System.Collections.Generic;

namespace StoneEngine.Tilemap.Chunking
{
    /// <summary>
    /// 瓦片网格的统一单格语义契约：<see cref="Grid"/>（稠密全图）与
    /// <see cref="ChunkedTileGrid"/>（分块紧凑）共同实现，使 <see cref="TileLayer"/>
    /// 对底层存储无感。
    /// <para>
    /// 注意：仅承载"单格 + 整块装载"语义；chunk 级访问（<c>TryGetChunkView</c> 等）
    /// 因涉及 <c>ref struct</c>，只提供在具体类型 <see cref="ChunkedTileGrid"/> 上，
    /// 不进接口。
    /// </para>
    /// </summary>
    public interface ITileGrid
    {
        /// <summary>网格宽（列数）。</summary>
        int Width { get; }

        /// <summary>网格高（行数）。</summary>
        int Height { get; }

        /// <summary>单元格像素尺寸。</summary>
        int CellSize { get; }

        /// <summary>已分配的单元格总数。</summary>
        int CellCount { get; }

        /// <summary>网格是否为空（无任何已分配单元格）。</summary>
        bool IsEmpty { get; }

        /// <summary>数据变化事件（网格尺寸重建时触发）。</summary>
        event EventHandler? DataChanged;

        /// <summary>单元格变化事件（单个单元格值改变时触发；整块装载静默）。</summary>
        event EventHandler<CellChangedEventArgs>? CellChanged;

        /// <summary>坐标是否在网格范围内。</summary>
        bool Contains(int x, int y);

        /// <summary>获取指定位置的单元格（越界返回该坐标的空单元格，而非 default）。</summary>
        Cell GetCell(int x, int y);

        /// <summary>尝试获取指定位置的单元格。</summary>
        bool TryGetCell(int x, int y, out Cell cell);

        /// <summary>获取指定位置的值（快捷路径，越界返回 0）。</summary>
        int GetValue(int x, int y);

        /// <summary>设置指定单元格的值（值未变化不触发事件，越界静默忽略）。</summary>
        void SetCell(int x, int y, int value);

        /// <summary>按单元格对象写入（使用其 X / Y / Value）。</summary>
        void SetCell(in Cell cell);

        /// <summary>批量设置单元格（逐个触发事件）。</summary>
        void SetCells(IEnumerable<Cell> cells);

        /// <summary>批量设置单元格（坐标三元组形式，逐个触发事件）。</summary>
        void SetCells(IEnumerable<(int x, int y, int value)> cells);

        /// <summary>清除指定单元格（值设为 0）。</summary>
        void ClearCell(int x, int y);

        /// <summary>清除矩形区域内所有单元格。</summary>
        void ClearCells(int x, int y, int width, int height);

        /// <summary>矩形区域填充单元格（边界自动裁剪）。</summary>
        void FillCells(int x, int y, int width, int height, int value);

        /// <summary>泛洪填充单元格（4 方向连通，迭代 BFS）。</summary>
        void FloodFillCell(int startX, int startY, int value);

        /// <summary>以行优先 int 数组整块装载（静默写入：不触发事件）。</summary>
        void LoadValues(ReadOnlySpan<int> values);

        /// <summary>导出全部单元格值（行优先 int 数组；未装载区域为 0）。</summary>
        int[] ToValueArray();

        /// <summary>枚举单元格（分块实现仅枚举已装载块；稠密实现枚举全图）。</summary>
        IEnumerable<Cell> EnumerateCells();

        /// <summary>枚举所有非空单元格（值 != 0）。</summary>
        IEnumerable<Cell> EnumerateNonEmptyCells();
    }
}
