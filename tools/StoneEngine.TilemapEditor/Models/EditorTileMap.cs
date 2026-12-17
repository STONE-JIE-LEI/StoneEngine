using System.Collections.ObjectModel;
using System.Text;
using StoneEngine.Tilemap;

namespace StoneEngine.TilemapEditor.Models;

/// <summary>
///  可编辑瓦片地图根模型。
///  <para>镜像 <c>StoneEngine.Tilemap.XmlParsing.TileMapXml</c> 但包含 UI 运行期状态
///  （ActiveLayer / IsDirty / 撤销重做栈），与序列化 DTO 分离。</para>
/// </summary>
public sealed class EditorTileMap
{
    /// <summary>地图包含的图层（编辑顺序，导出时按 Depth 升序）。</summary>
    public List<EditorLayer> Layers { get; } = new();

    /// <summary>单瓦片像素宽（map 级默认，新图层继承）。</summary>
    public int GridWidth { get; set; } = 16;

    /// <summary>单瓦片像素高。</summary>
    public int GridHeight { get; set; } = 16;

    /// <summary>居中参考矩形：LayerGrid=整块网格中心 / NonEmptyBounds=非空瓦片包围盒中心。</summary>
    public TileMapCenterReference CenterReference { get; set; } = TileMapCenterReference.LayerGrid;

    /// <summary>居中作用范围：PerLayer=逐层独立居中 / WholeMap=整图统一居中（层间相对位置保持）。</summary>
    public TileMapCenterScope CenterScope { get; set; } = TileMapCenterScope.PerLayer;

    /// <summary>当前编辑图层（null = 无选中）。</summary>
    public EditorLayer? ActiveLayer { get; set; }

    /// <summary>未保存标记（涂画/属性变更后置 true）。</summary>
    public bool IsDirty { get; set; }

    // —— 撤销/重做栈 ——
    private readonly Stack<GridSnapshot> _undoStack = new();
    private readonly Stack<GridSnapshot> _redoStack = new();
    private const int MaxUndo = 20;

    /// <summary>压入撤销快照（涂画笔触开始时调用）。</summary>
    public void PushUndo(EditorLayer layer)
    {
        var snap = new GridSnapshot(layer);
        _undoStack.Push(snap);
        if (_undoStack.Count > MaxUndo)
        {
            // 保留最近 MaxUndo 条：转为数组倒序再重建
            var arr = _undoStack.ToArray();
            _undoStack.Clear();
            for (int i = arr.Length - 1; i >= arr.Length - MaxUndo; i--)
                _undoStack.Push(arr[i]);
        }
        _redoStack.Clear();
    }

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    /// <summary>撤销：恢复最近快照到对应图层 Grid，并把当前状态压入 redo 栈。</summary>
    public bool Undo()
    {
        if (_undoStack.Count == 0) return false;
        var snap = _undoStack.Pop();
        var layer = FindLayer(snap.LayerReference) ?? ActiveLayer;
        if (layer == null) return false;
        _redoStack.Push(new GridSnapshot(layer));
        snap.ApplyTo(layer);
        IsDirty = true;
        return true;
    }

    /// <summary>重做。</summary>
    public bool Redo()
    {
        if (_redoStack.Count == 0) return false;
        var snap = _redoStack.Pop();
        var layer = FindLayer(snap.LayerReference) ?? ActiveLayer;
        if (layer == null) return false;
        _undoStack.Push(new GridSnapshot(layer));
        snap.ApplyTo(layer);
        IsDirty = true;
        return true;
    }

    private EditorLayer? FindLayer(EditorLayer reference) =>
        Layers.FirstOrDefault(l => ReferenceEquals(l, reference));

    /// <summary>创建新地图（默认 12×12 单层）。</summary>
    public static EditorTileMap CreateNew(int cols = 12, int rows = 12, int gridW = 16, int gridH = 16)
    {
        var map = new EditorTileMap { GridWidth = gridW, GridHeight = gridH };
        var layer = new EditorLayer
        {
            Name = "Tile Layer1",
            Depth = 0,
            Origin = "(0,0)",
            GridWidth = gridW,
            GridHeight = gridH,
            Grid = new EditorTileGrid(cols, rows),
        };
        map.Layers.Add(layer);
        map.ActiveLayer = layer;
        return map;
    }

    /// <summary>获取按 Depth 升序排列的图层（导出用）。</summary>
    public List<EditorLayer> GetLayersOrderedByDepth() =>
        Layers.OrderBy(l => l.Depth).ToList();
}

/// <summary>单层 Grid 快照（撤销/重做用）。</summary>
internal sealed class GridSnapshot
{
    public EditorLayer LayerReference { get; }
    private readonly int _cols;
    private readonly int _rows;
    private readonly int[,] _data;

    public GridSnapshot(EditorLayer layer)
    {
        LayerReference = layer;
        _cols = layer.Grid.Cols;
        _rows = layer.Grid.Rows;
        _data = new int[_cols, _rows];
        for (int x = 0; x < _cols; x++)
        for (int y = 0; y < _rows; y++)
            _data[x, y] = layer.Grid[x, y];
    }

    public void ApplyTo(EditorLayer layer)
    {
        // 若尺寸变化，先 resize（保留已有数据）
        if (layer.Grid.Cols != _cols || layer.Grid.Rows != _rows)
            layer.Grid.Resize(_cols, _rows);
        for (int x = 0; x < _cols; x++)
        for (int y = 0; y < _rows; y++)
            layer.Grid[x, y] = _data[x, y];
    }
}
