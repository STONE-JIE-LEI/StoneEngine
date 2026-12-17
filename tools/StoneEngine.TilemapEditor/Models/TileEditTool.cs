namespace StoneEngine.TilemapEditor.Models;

/// <summary>瓦片编辑器可用工具。</summary>
public enum TileEditTool
{
    /// <summary>画笔（可调笔刷半径）。</summary>
    Brush,
    /// <summary>橡皮擦（可调笔刷半径）。</summary>
    Eraser,
    /// <summary>油漆桶：填充同 id 连通区域。</summary>
    Fill,
    /// <summary>矩形填充（拖拽框选区域批量写入）。</summary>
    Rectangle,
    /// <summary>直线绘制（Bresenham）。</summary>
    Line,
    /// <summary>吸管：从画布吸取瓦片 id 作为调色板选中。</summary>
    Eyedropper,
    /// <summary>矩形选区：框选/复制/剪切/粘贴。</summary>
    Select,
}

/// <summary>笔刷形状。</summary>
public enum BrushShape
{
    /// <summary>圆形（半径内按欧氏距离裁剪）。</summary>
    Circle,
    /// <summary>方形（半径内全部包含）。</summary>
    Square,
}

/// <summary>
///  瓦片选区（相对坐标存储，-1 表示空）。
///  用作剪贴板/画布当前选区的通用数据结构。
/// </summary>
public sealed class TileSelection
{
    /// <summary>选区在源图层中的左上角 col（粘贴原点）。</summary>
    public int OriginCol { get; set; }

    /// <summary>选区在源图层中的左上角 row（粘贴原点）。</summary>
    public int OriginRow { get; set; }

    /// <summary>选区宽度（列数）。</summary>
    public int Width { get; }

    /// <summary>选区高度（行数）。</summary>
    public int Height { get; }

    /// <summary>瓦片数据 [相对 col, 相对 row]，-1 = 空瓦片。</summary>
    public int[,] Data { get; }

    public TileSelection(int originCol, int originRow, int[,] data)
    {
        OriginCol = originCol;
        OriginRow = originRow;
        Data = data;
        Width = data.GetLength(0);
        Height = data.GetLength(1);
    }

    /// <summary>构造空选区（尺寸有效但全 -1）。</summary>
    public TileSelection(int originCol, int originRow, int width, int height)
    {
        OriginCol = originCol;
        OriginRow = originRow;
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        Data = new int[Width, Height];
        for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++)
                Data[x, y] = -1;
    }

    /// <summary>深拷贝。</summary>
    public TileSelection Clone()
    {
        var copy = new int[Width, Height];
        for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++)
                copy[x, y] = Data[x, y];
        return new TileSelection(OriginCol, OriginRow, copy);
    }

    /// <summary>将选区内全部瓦片清为 -1。</summary>
    public void Clear()
    {
        for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++)
                Data[x, y] = -1;
    }

    /// <summary>将选区内全部瓦片填充为指定 id。</summary>
    public void Fill(int tileId)
    {
        for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++)
                Data[x, y] = tileId;
    }
}
