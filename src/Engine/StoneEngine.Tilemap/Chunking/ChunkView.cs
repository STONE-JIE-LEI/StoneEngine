using System;

namespace StoneEngine.Tilemap.Chunking
{
    /// <summary>
    /// 已装载 chunk 的只读视图：<see cref="ChunkedTileGrid.TryGetChunkView"/> 的返回值。
    /// <para>
    /// <see cref="Span"/> 为该块行优先的 ushort 数据（值 = 全局 GID，0 = 空格），
    /// 长度恰为 <see cref="Width"/>×<see cref="Height"/>（边缘块可小于标准块边长）。
    /// 为零拷贝直读，本类型是 <c>ref struct</c>——只可在栈上使用，
    /// chunk 级 API 不进 <see cref="ITileGrid"/> 接口。
    /// </para>
    /// </summary>
    public readonly ref struct ChunkView
    {
        /// <summary>块左上角的全局列坐标（瓦片）。</summary>
        public readonly int OriginX;

        /// <summary>块左上角的全局行坐标（瓦片）。</summary>
        public readonly int OriginY;

        /// <summary>块实际宽（瓦片；边缘块 &lt; ChunkSize）。</summary>
        public readonly int Width;

        /// <summary>块实际高（瓦片；边缘块 &lt; ChunkSize）。</summary>
        public readonly int Height;

        /// <summary>块内行优先 ushort 数据（值 = GID，0 = 空）。</summary>
        public readonly ReadOnlySpan<ushort> Span;

        /// <summary>构造块视图。</summary>
        public ChunkView(int originX, int originY, int width, int height, ReadOnlySpan<ushort> span)
        {
            OriginX = originX;
            OriginY = originY;
            Width = width;
            Height = height;
            Span = span;
        }

        /// <summary>按块内局部坐标取 GID（0 = 空）。</summary>
        public ushort this[int localX, int localY] => Span[localY * Width + localX];
    }
}
