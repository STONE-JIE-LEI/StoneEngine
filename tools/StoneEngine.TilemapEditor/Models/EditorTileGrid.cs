using System.Globalization;
using System.Text;

namespace StoneEngine.TilemapEditor.Models;

/// <summary>
///  cols×rows 数据网格。<see cref="Data"/>[col, row] = 瓦片 ID，<c>-1</c> = 空瓦片
///  （与 <c>EditorXmlMapSchema.DataXml</c> 约定一致）。
/// </summary>
public sealed class EditorTileGrid
{
    /// <summary>列数（X 方向）。</summary>
    public int Cols { get; private set; }

    /// <summary>行数（Y 方向）。</summary>
    public int Rows { get; private set; }

    /// <summary>数据数组 [col, row]，-1 = 空瓦片。</summary>
    public int[,] Data { get; private set; }

    public EditorTileGrid(int cols, int rows)
    {
        Cols = Math.Max(1, cols);
        Rows = Math.Max(1, rows);
        Data = new int[Cols, Rows];
        // 默认全空
        for (int x = 0; x < Cols; x++)
        for (int y = 0; y < Rows; y++)
            Data[x, y] = -1;
    }

    /// <summary>索引访问（自动越界检查，越界返回 -1）。</summary>
    public int this[int col, int row]
    {
        get => (uint)col < (uint)Cols && (uint)row < (uint)Rows ? Data[col, row] : -1;
        set
        {
            if ((uint)col < (uint)Cols && (uint)row < (uint)Rows)
                Data[col, row] = value;
        }
    }

    /// <summary>调整尺寸：保留已有数据，新增格子默认 -1。</summary>
    public void Resize(int newCols, int newRows)
    {
        newCols = Math.Max(1, newCols);
        newRows = Math.Max(1, newRows);
        var newData = new int[newCols, newRows];
        for (int x = 0; x < newCols; x++)
        for (int y = 0; y < newRows; y++)
            newData[x, y] = -1;

        int copyCols = Math.Min(Cols, newCols);
        int copyRows = Math.Min(Rows, newRows);
        for (int x = 0; x < copyCols; x++)
        for (int y = 0; y < copyRows; y++)
            newData[x, y] = Data[x, y];

        Cols = newCols;
        Rows = newRows;
        Data = newData;
    }

    /// <summary>清空所有格子为 -1。</summary>
    public void Clear()
    {
        for (int x = 0; x < Cols; x++)
        for (int y = 0; y < Rows; y++)
            Data[x, y] = -1;
    }

    /// <summary>
    ///  转为 Data 节点文本：行优先空格分隔，每行末尾空格。
    ///  与 <c>EditorXmlMapSchema.DataXml</c> 写出的格式一致。
    /// </summary>
    public string ToDataString()
    {
        var sb = new StringBuilder(Cols * Rows * 4);
        for (int y = 0; y < Rows; y++)
        {
            for (int x = 0; x < Cols; x++)
            {
                sb.Append(Data[x, y].ToString(CultureInfo.InvariantCulture));
                sb.Append(' ');
            }
            sb.Append(' ');
        }
        return sb.ToString();
    }

    /// <summary>从 Data 节点文本解析（空格/换行分隔，无法解析的 token 视为 -1）。</summary>
    public static EditorTileGrid FromDataString(string content, int cols, int rows)
    {
        var grid = new EditorTileGrid(Math.Max(1, cols), Math.Max(1, rows));
        if (string.IsNullOrEmpty(content)) return grid;

        // 与 DataXmlDto.ReadXml 完全一致的 flat-token 解析，保证 FromDataString / FromDto 语义统一
        var tokens = content.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        cols = Math.Max(1, cols);
        rows = Math.Max(1, rows);
        if (grid.Cols != cols || grid.Rows != rows)
            grid.Resize(cols, rows);
        // 默认值 -1（空瓦片）
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < cols; x++)
            grid.Data[x, y] = -1;

        int total = Math.Min(tokens.Length, cols * rows);
        for (int i = 0; i < total; i++)
        {
            int y = i / cols;
            int x = i % cols;
            grid.Data[x, y] = int.TryParse(tokens[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
                ? v : -1;
        }
        return grid;
    }
}
