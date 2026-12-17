using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using StoneEngine.TilemapEditor.Models;

namespace StoneEngine.TilemapEditor.UI;

/// <summary>
///  瓦片地图编辑画布：网格绘制 + 多工具涂画 + 滚轮缩放 + 中键平移 + 游戏预览。
///  <para>逻辑坐标 = 瓦片索引 (col, row)；屏幕坐标由 zoom 与 panOffset 决定。</para>
/// </summary>
public sealed class TileCanvasControl : UserControl
{
    private EditorTileMap? _map;
    private EditorLayer? _activeLayer;
    private EditorTile? _selectedTile;

    private float _zoom = 1.0f;
    private PointF _panOffset = PointF.Empty; // 屏幕像素偏移

    // —— 工具状态 ——
    private TileEditTool _tool = TileEditTool.Brush;
    private int _brushRadius;       // 0 = 单格, 1 = 3x3, 以此类推
    private BrushShape _brushShape = BrushShape.Circle;

    // —— 拖拽/涂画状态 ——
    private bool _isPainting;
    private Point _lastPaintCell = new(-1, -1);
    private bool _isPanning;
    private Point _panStart;
    private PointF _panOrigin;
    private Point _hoverCell = new(-1, -1);

    // 矩形/直线/选区/填充 共用拖拽起点
    private Point _dragStartCell = new(-1, -1);
    private Point _dragCurrentCell = new(-1, -1);
    private bool _isDraggingShape;

    // 选区工具
    private TileSelection? _selection;
    private TileSelection? _clipboard;
    private bool _isSelecting;
    private bool _isMovingSelection;
    private Point _selectionMoveStartCell;
    private Point _selectionOriginAtMoveStart;
    private bool _selectionLifted;                                  // 本次拖拽是否已"抬起"内容离网格
    private Point _selectionLastAppliedOrigin = new(-1, -1);         // 上一帧已落盘的选区原点（用于清除旧位置）

    // —— 动画预览：Stopwatch 校准真毫秒推进 ——
    private readonly System.Windows.Forms.Timer _animTimer = new();
    private readonly Stopwatch _animStopwatch = new();
    private long _animLastTickTs;
    private long _animTickAccumulatorMs;
    private bool _anyAnimated;

    // —— 游戏预览模式 ——
    private bool _isPreviewMode;
    private GamePreviewParameters? _preview;
    private PointF[]? _previewLayerCenters;
    private PointF _previewWholeMapCenter;

    /// <summary>涂画/修改后触发（用于脏标记 + 状态栏更新）。</summary>
    public event Action? CellPainted;

    /// <summary>悬停格子变化时触发（用于状态栏坐标显示）。</summary>
    public event Action<int, int>? HoverCellChanged;

    /// <summary>吸管吸取瓦片 id。</summary>
    public event EventHandler<int>? TilePicked;

    /// <summary>选区变更（清空/创建/修改）。</summary>
    public event EventHandler? SelectionChanged;

    public TileCanvasControl()
    {
        DoubleBuffered = true;
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(64, 64, 64);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);

        _animTimer.Interval = 16;
        _animStopwatch.Start();
        _animLastTickTs = _animStopwatch.ElapsedMilliseconds;
        _animTimer.Tick += (_, _) =>
        {
            if (!_anyAnimated) return;
            long now = _animStopwatch.ElapsedMilliseconds;
            long delta = now - _animLastTickTs;
            _animLastTickTs = now;
            if (delta <= 0) return;
            if (delta > 250) delta = 250;
            _animTickAccumulatorMs += delta;
            Invalidate();
        };
        _animTimer.Start();
        Disposed += (_, _) => { _animStopwatch.Stop(); _animTimer.Stop(); _animTimer.Dispose(); };
    }

    // —— 公共工具接口 ——

    public TileEditTool Tool => _tool;
    public int BrushRadius => _brushRadius;
    public BrushShape BrushShape => _brushShape;
    public TileSelection? Selection => _selection;
    public TileSelection? Clipboard => _clipboard;
    public bool HasSelection => _selection != null;

    public void SetTool(TileEditTool tool)
    {
        _tool = tool;
        // 切换工具时取消正在进行的拖拽/涂画
        _isPainting = false;
        _isDraggingShape = false;
        _isSelecting = false;
        _isMovingSelection = false;
        _lastPaintCell = new Point(-1, -1);
        _dragStartCell = new Point(-1, -1);
        _dragCurrentCell = new Point(-1, -1);
        // 光标样式
        Cursor = tool switch
        {
            TileEditTool.Fill => Cursors.Cross,
            TileEditTool.Rectangle => Cursors.Cross,
            TileEditTool.Line => Cursors.Cross,
            TileEditTool.Eyedropper => Cursors.Hand,
            TileEditTool.Select => Cursors.SizeAll,
            _ => (_selectedTile != null ? Cursors.Cross : Cursors.Default),
        };
        Invalidate();
    }

    public void SetBrush(int radius, BrushShape shape)
    {
        _brushRadius = Math.Clamp(radius, 0, 31);
        _brushShape = shape;
        Invalidate();
    }

    public void SetBrushRadius(int radius)
    {
        _brushRadius = Math.Clamp(radius, 0, 31);
        Invalidate();
    }

    public void SetBrushShape(BrushShape shape)
    {
        _brushShape = shape;
        Invalidate();
    }

    public void SetClipboard(TileSelection? sel)
    {
        _clipboard = sel;
    }

    public TileSelection? GetSelection() => _selection;

    public void ClearSelection()
    {
        if (_selection == null) return;
        _selection = null;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    public void CutSelection()
    {
        if (_selection == null || _activeLayer == null || _map == null) return;
        if (_activeLayer.Locked) return;
        _clipboard = _selection.Clone();
        _map.PushUndo(_activeLayer);
        BoundingBox bb = new(_selection.OriginCol, _selection.OriginRow,
            _selection.Width, _selection.Height);
        WriteTileRect(bb, -1);
        _map.IsDirty = true;
        var r = BoundingRectOf(bb);
        r.Inflate(2, 2);
        Invalidate(r);
        CellPainted?.Invoke();
        _selection = null;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void DeleteSelection()
    {
        if (_selection == null || _activeLayer == null || _map == null) return;
        if (_activeLayer.Locked) return;
        _map.PushUndo(_activeLayer);
        BoundingBox bb = new(_selection.OriginCol, _selection.OriginRow,
            _selection.Width, _selection.Height);
        WriteTileRect(bb, -1);
        _map.IsDirty = true;
        var r = BoundingRectOf(bb);
        r.Inflate(2, 2);
        Invalidate(r);
        CellPainted?.Invoke();
        _selection = null;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void PasteClipboardAt(int col, int row, bool asNewSelection)
    {
        if (_clipboard == null || _activeLayer == null || _map == null) return;
        if (_activeLayer.Locked) return;
        int w = _clipboard.Width;
        int h = _clipboard.Height;
        int originCol = Math.Clamp(col, 0, Math.Max(0, _activeLayer.Grid.Cols - w));
        int originRow = Math.Clamp(row, 0, Math.Max(0, _activeLayer.Grid.Rows - h));
        _map.PushUndo(_activeLayer);
        BoundingBox bb = new(originCol, originRow, w, h);
        WriteSelection(bb, _clipboard);
        _map.IsDirty = true;
        var r = BoundingRectOf(bb);
        r.Inflate(2, 2);
        Invalidate(r);
        CellPainted?.Invoke();
        if (asNewSelection)
        {
            _selection = new TileSelection(originCol, originRow, _clipboard.Data);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// 在鼠标当前悬停的格子处粘贴剪贴板，并生成一个新的可移动缓存选区（需求2）。
    /// 悬停无效时回退到网格中心。替代之前固定在 (0,0) 的粘贴。
    /// </summary>
    public void PasteAtHover()
    {
        if (_clipboard == null || _activeLayer == null || _map == null) return;
        int col = _hoverCell.X;
        int row = _hoverCell.Y;
        if (col < 0 || row < 0 || col >= _activeLayer.Grid.Cols || row >= _activeLayer.Grid.Rows)
        {
            col = _activeLayer.Grid.Cols / 2;
            row = _activeLayer.Grid.Rows / 2;
        }
        PasteClipboardAt(col, row, asNewSelection: true);
    }

    // —— 基础接口 ——

    public void SetMap(EditorTileMap map)
    {
        _map = map;
        _activeLayer = map.ActiveLayer;
        _selection = null;
        _clipboard = null;
        RefreshAnimPresence();
        Invalidate();
    }

    public void SetActiveLayer(EditorLayer? layer)
    {
        _activeLayer = layer;
        RefreshAnimPresence();
        Invalidate();
    }

    public void SetSelectedTile(EditorTile? tile)
    {
        _selectedTile = tile;
        if (_tool == TileEditTool.Brush || _tool == TileEditTool.Eraser)
            Cursor = tile != null ? Cursors.Cross : Cursors.Default;
    }

    internal void RefreshAnimPresence()
    {
        bool any = false;
        if (_map != null)
        {
            foreach (var layer in _map.Layers)
            {
                foreach (var tile in layer.Tiles)
                {
                    if (tile.IsAnimated) { any = true; break; }
                }
                if (any) break;
            }
        }
        _anyAnimated = any;
    }

    private static EditorTile? ResolveAnimatedTile(EditorLayer layer, EditorTile tile, long totalElapsedMs)
    {
        if (!tile.IsAnimated || tile.Animation!.Frames.Count == 0) return tile;
        long total = Math.Max(1L, tile.Animation.TotalDurationMs);
        long modulo = totalElapsedMs - ((totalElapsedMs / total) * total);
        if (modulo < 0) modulo += total;
        long acc = 0L;
        for (int i = 0; i < tile.Animation.Frames.Count; i++)
        {
            var frame = tile.Animation.Frames[i];
            acc += Math.Max(1L, frame.DurationMs);
            if (modulo < acc)
            {
                var picked = layer.FindTile(frame.TileId);
                return picked ?? tile;
            }
        }
        return tile;
    }

    public void SetZoom(float zoom)
    {
        _zoom = Math.Clamp(zoom, 0.1f, 8f);
        Invalidate();
    }

    public void ZoomIn() => AdjustZoom(1.2f, PointToClient(Cursor.Position));
    public void ZoomOut() => AdjustZoom(0.8f, PointToClient(Cursor.Position));

    public void ResetZoom()
    {
        _zoom = 1.0f;
        _panOffset = PointF.Empty;
        Invalidate();
    }

    public void FitToWindow()
    {
        if (_map == null || _activeLayer == null) return;
        if (_activeLayer.Locked) return;
        int tw = _activeLayer.GridWidth;
        int th = _activeLayer.GridHeight;
        int cols = _activeLayer.Grid.Cols;
        int rows = _activeLayer.Grid.Rows;
        if (cols <= 0 || rows <= 0) return;
        float zoomX = (float)ClientSize.Width / (cols * tw);
        float zoomY = (float)ClientSize.Height / (rows * th);
        _zoom = Math.Clamp(Math.Min(zoomX, zoomY) * 0.9f, 0.1f, 8f);
        _panOffset = PointF.Empty;
        Invalidate();
    }

    // —— 坐标转换 ——

    private (int col, int row) ScreenToCell(int screenX, int screenY)
    {
        if (_activeLayer == null) return (-1, -1);
        int tw = Math.Max(1, _activeLayer.GridWidth);
        int th = Math.Max(1, _activeLayer.GridHeight);
        float cellW = tw * _zoom;
        float cellH = th * _zoom;
        int col = (int)Math.Floor((screenX - _panOffset.X) / cellW);
        int row = (int)Math.Floor((screenY - _panOffset.Y) / cellH);
        return (col, row);
    }

    private Rectangle CellToScreenRect(int col, int row)
    {
        if (_activeLayer == null) return Rectangle.Empty;
        int tw = Math.Max(1, _activeLayer.GridWidth);
        int th = Math.Max(1, _activeLayer.GridHeight);
        float cellW = tw * _zoom;
        float cellH = th * _zoom;
        int x = (int)(col * cellW + _panOffset.X);
        int y = (int)(row * cellH + _panOffset.Y);
        int w = (int)Math.Ceiling(cellW);
        int h = (int)Math.Ceiling(cellH);
        return new Rectangle(x, y, w, h);
    }

    private Rectangle CellsToScreenRect(int col0, int row0, int col1, int row1)
    {
        if (_activeLayer == null) return Rectangle.Empty;
        int tw = Math.Max(1, _activeLayer.GridWidth);
        int th = Math.Max(1, _activeLayer.GridHeight);
        float cellW = tw * _zoom;
        float cellH = th * _zoom;
        int minC = Math.Min(col0, col1);
        int maxC = Math.Max(col0, col1);
        int minR = Math.Min(row0, row1);
        int maxR = Math.Max(row0, row1);
        int x = (int)Math.Floor(minC * cellW + _panOffset.X);
        int y = (int)Math.Floor(minR * cellH + _panOffset.Y);
        int w = (int)Math.Ceiling((maxC - minC + 1) * cellW);
        int h = (int)Math.Ceiling((maxR - minR + 1) * cellH);
        return new Rectangle(x, y, w, h);
    }

    // —— 渲染 ——

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_isPreviewMode) { PaintPreview(e); return; }
        var g = e.Graphics;
        g.Clear(Color.FromArgb(64, 64, 64));

        if (_map == null || _activeLayer == null)
        {
            using var font = new Font("Microsoft YaHei UI", 12F);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var b = new SolidBrush(Color.LightGray);
            g.DrawString("无活跃图层", font, b, new RectangleF(0, 0, Width, Height), sf);
            return;
        }

        int tw = Math.Max(1, _activeLayer.GridWidth);
        int th = Math.Max(1, _activeLayer.GridHeight);
        int cols = _activeLayer.Grid.Cols;
        int rows = _activeLayer.Grid.Rows;
        float cellW = tw * _zoom;
        float cellH = th * _zoom;

        var firstCell = ScreenToCell(0, 0);
        var lastCell = ScreenToCell(Width, Height);
        int minCol = Math.Max(0, firstCell.col);
        int minRow = Math.Max(0, firstCell.row);
        int maxCol = Math.Min(cols - 1, lastCell.col);
        int maxRow = Math.Min(rows - 1, lastCell.row);

        var mapRect = new RectangleF(
            _panOffset.X, _panOffset.Y,
            cols * cellW, rows * cellH);
        using var mapBg = new SolidBrush(Color.FromArgb(80, 80, 80));
        g.FillRectangle(mapBg, mapRect);

        g.InterpolationMode = _zoom >= 2f ? InterpolationMode.NearestNeighbor : InterpolationMode.Default;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        var layersOrdered = _map.Layers.OrderBy(l => l.Depth).ToList();
        foreach (var layer in layersOrdered)
        {
            if (!layer.Visible) continue;
            bool isActive = ReferenceEquals(layer, _activeLayer);

            for (int row = minRow; row <= maxRow; row++)
            for (int col = minCol; col <= maxCol; col++)
            {
                int tileId = layer.Grid[col, row];
                if (tileId == -1) continue;

                var tile = layer.FindTile(tileId);
                if (tile != null)
                    tile = ResolveAnimatedTile(layer, tile, _animTickAccumulatorMs);
                var dst = CellToScreenRect(col, row);
                if (dst.IsEmpty) continue;

                if (tile?.Thumbnail != null)
                {
                    g.DrawImage(tile.Thumbnail, dst);
                }
                else
                {
                    using var purple = new SolidBrush(Color.Purple);
                    g.FillRectangle(purple, dst);
                    using var pen = new Pen(Color.White, 1f);
                    g.DrawLine(pen, dst.Left, dst.Top, dst.Right, dst.Bottom);
                    g.DrawLine(pen, dst.Right, dst.Top, dst.Left, dst.Bottom);
                }

                if (isActive)
                {
                    using var activePen = new Pen(Color.FromArgb(60, 0, 122, 204), 1.2f);
                    var rectEdge = dst;
                    rectEdge.Inflate(-1, -1);
                    g.DrawRectangle(activePen, rectEdge);
                }
            }
        }

        // 网格线
        if (_zoom >= 0.5f)
        {
            using var gridPen = new Pen(Color.FromArgb(60, 0, 0, 0), 1f);
            for (int col = minCol; col <= maxCol + 1; col++)
            {
                float x = col * cellW + _panOffset.X;
                g.DrawLine(gridPen, x, Math.Max(0, minRow * cellH + _panOffset.Y), x, Math.Min(Height, (maxRow + 1) * cellH + _panOffset.Y));
            }
            for (int row = minRow; row <= maxRow + 1; row++)
            {
                float y = row * cellH + _panOffset.Y;
                g.DrawLine(gridPen, Math.Max(0, minCol * cellW + _panOffset.X), y, Math.Min(Width, (maxCol + 1) * cellW + _panOffset.X), y);
            }
        }

        // 地图边界
        using var borderPen = new Pen(Color.Red, 2f);
        g.DrawRectangle(borderPen, mapRect.X, mapRect.Y, mapRect.Width - 1, mapRect.Height - 1);

        // 选区 overlay（先于悬停/工具预览绘制，作为底图之上的第一层叠加）
        PaintSelectionOverlay(g, minCol, minRow, maxCol, maxRow);

        // 悬停高亮
        if (_hoverCell.X >= 0 && _hoverCell.Y >= 0 &&
            _hoverCell.X < cols && _hoverCell.Y < rows)
        {
            var hover = CellToScreenRect(_hoverCell.X, _hoverCell.Y);
            using var hoverPen = new Pen(Color.Gold, 2f);
            hover.Inflate(-1, -1);
            g.DrawRectangle(hoverPen, hover);
        }

        // 工具预览层
        PaintToolPreview(g, minCol, minRow, maxCol, maxRow);
    }

    private void PaintSelectionOverlay(Graphics g, int minCol, int minRow, int maxCol, int maxRow)
    {
        if (_selection == null) return;
        int x0 = _selection.OriginCol;
        int y0 = _selection.OriginRow;
        int x1 = _selection.OriginCol + _selection.Width - 1;
        int y1 = _selection.OriginRow + _selection.Height - 1;
        if (x1 < minCol || x0 > maxCol || y1 < minRow || y0 > maxRow) return;

        using var dim = new SolidBrush(Color.FromArgb(70, 0, 0, 0));
        for (int r = minRow; r <= maxRow; r++)
        {
            for (int c = minCol; c <= maxCol; c++)
            {
                bool inSel = c >= x0 && c <= x1 && r >= y0 && r <= y1;
                if (inSel) continue;
                // 选区外的瓦片在当前图层上变暗
                int id = _activeLayer!.Grid[c, r];
                if (id == -1) continue;
                var tile = _activeLayer.FindTile(id);
                if (tile?.Thumbnail == null) continue;
                var dst = CellToScreenRect(c, r);
                g.FillRectangle(dim, dst);
            }
        }

        // 选区内：在原始瓦片之上绘制半透明 tint（已复制到剪贴板）
        using var highlight = new SolidBrush(Color.FromArgb(80, 0, 122, 204));
        for (int r = Math.Max(minRow, y0); r <= Math.Min(maxRow, y1); r++)
        {
            for (int c = Math.Max(minCol, x0); c <= Math.Min(maxCol, x1); c++)
            {
                var dst = CellToScreenRect(c, r);
                g.FillRectangle(highlight, dst);
            }
        }

        var rect = CellsToScreenRect(x0, y0, x1, y1);
        using var dashed = new Pen(Color.FromArgb(220, 255, 255, 0), 2f) { DashStyle = DashStyle.Dash };
        g.DrawRectangle(dashed, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
    }

    private void PaintToolPreview(Graphics g, int minCol, int minRow, int maxCol, int maxRow)
    {
        if (_activeLayer == null) return;

        // 拖拽形状预览
        if (_isDraggingShape && _dragStartCell.X >= 0)
        {
            switch (_tool)
            {
                case TileEditTool.Rectangle:
                    PaintRectanglePreview(g);
                    break;
                case TileEditTool.Line:
                    PaintLinePreview(g);
                    break;
            }
            return;
        }

        if (_hoverCell.X < 0) return;

        switch (_tool)
        {
            case TileEditTool.Brush:
                PaintBrushGhost(g, _hoverCell.X, _hoverCell.Y);
                break;
            case TileEditTool.Eraser:
                PaintBrushGhost(g, _hoverCell.X, _hoverCell.Y);
                break;
            case TileEditTool.Fill:
                PaintFillPreview(g, _hoverCell.X, _hoverCell.Y);
                break;
            case TileEditTool.Eyedropper:
                PaintEyedropperPreview(g, _hoverCell.X, _hoverCell.Y);
                break;
        }
    }

    private void PaintBrushGhost(Graphics g, int centerCol, int centerRow)
    {
        using var fill = new SolidBrush(Color.FromArgb(60, 0, 180, 255));
        using var border = new Pen(Color.FromArgb(180, 0, 180, 255), 1.5f);
        foreach (var (c, r) in EnumerateBrushCells(centerCol, centerRow))
        {
            if (c < 0 || r < 0 || c >= _activeLayer!.Grid.Cols || r >= _activeLayer.Grid.Rows) continue;
            var rect = CellToScreenRect(c, r);
            g.FillRectangle(fill, rect);
            g.DrawRectangle(border, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
        }
    }

    private void PaintFillPreview(Graphics g, int col, int row)
    {
        var layer = _activeLayer!;
        if (col < 0 || row < 0 || col >= layer.Grid.Cols || row >= layer.Grid.Rows) return;
        int oldId = layer.Grid[col, row];
        if (oldId == -1 && _selectedTile == null) return;
        int newId = _selectedTile?.Id ?? -1;
        if (oldId == newId) return;

        var region = FloodFillRegion(layer, col, row);
        using var fill = new SolidBrush(Color.FromArgb(70, 255, 215, 0));
        using var border = new Pen(Color.FromArgb(200, 255, 215, 0), 1f);
        foreach (var (c, r) in region)
        {
            if (!IsWriteAllowed(c, r)) continue;   // 预览也裁剪到选区
            var rect = CellToScreenRect(c, r);
            g.FillRectangle(fill, rect);
        }
    }

    private void PaintRectanglePreview(Graphics g)
    {
        if (_dragStartCell.X < 0 || _dragCurrentCell.X < 0) return;
        int x0 = _dragStartCell.X;
        int y0 = _dragStartCell.Y;
        int x1 = _dragCurrentCell.X;
        int y1 = _dragCurrentCell.Y;
        using var fill = new SolidBrush(Color.FromArgb(80, 0, 122, 204));
        using var border = new Pen(Color.FromArgb(220, 0, 122, 204), 1.5f) { DashStyle = DashStyle.Dash };
        foreach (var (c, r) in EnumerateRectangleCells(x0, y0, x1, y1))
        {
            if (c < 0 || r < 0 || c >= _activeLayer!.Grid.Cols || r >= _activeLayer.Grid.Rows) continue;
            g.FillRectangle(fill, CellToScreenRect(c, r));
        }
        var rect = CellsToScreenRect(x0, y0, x1, y1);
        g.DrawRectangle(border, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
    }

    private void PaintLinePreview(Graphics g)
    {
        if (_dragStartCell.X < 0 || _dragCurrentCell.X < 0) return;
        using var fill = new SolidBrush(Color.FromArgb(80, 255, 0, 122));
        using var border = new Pen(Color.FromArgb(220, 255, 0, 122), 1.5f) { DashStyle = DashStyle.Dash };
        foreach (var (c, r) in Bresenham(_dragStartCell.X, _dragStartCell.Y, _dragCurrentCell.X, _dragCurrentCell.Y))
        {
            if (c < 0 || r < 0 || c >= _activeLayer!.Grid.Cols || r >= _activeLayer.Grid.Rows) continue;
            g.FillRectangle(fill, CellToScreenRect(c, r));
        }
    }

    private void PaintEyedropperPreview(Graphics g, int col, int row)
    {
        var layer = _activeLayer!;
        if (col < 0 || row < 0 || col >= layer.Grid.Cols || row >= layer.Grid.Rows) return;
        var rect = CellToScreenRect(col, row);
        int id = layer.Grid[col, row];
        string info = id >= 0 ? $"#{id}" : "空";
        using var pen = new Pen(Color.FromArgb(220, 255, 215, 0), 2f) { DashStyle = DashStyle.Dash };
        g.DrawRectangle(pen, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
        using var font = new Font("Segoe UI", 8F);
        using var brush = new SolidBrush(Color.FromArgb(255, 215, 0));
        var lblRect = new Rectangle(rect.Right + 4, rect.Top - 4, 80, 16);
        g.DrawString("瓦片: " + info, font, brush, lblRect);
    }

    // —— 鼠标事件 ——

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (_map == null) return;
        Focus();

        if (e.Button == MouseButtons.Middle)
        {
            _isPanning = true;
            _panStart = e.Location;
            _panOrigin = _panOffset;
            Cursor = Cursors.SizeAll;
            return;
        }

        if (_isPreviewMode)
        {
            // 预览模式禁用所有编辑工具
            return;
        }

        // 右键：若已有选区则直接解除（不受当前工具限制）
        if (e.Button == MouseButtons.Right && _selection != null)
        {
            ClearSelection();
            return;
        }

        var (col, row) = ScreenToCell(e.X, e.Y);
        bool valid = col >= 0 && row >= 0 && _activeLayer != null &&
                     col < _activeLayer.Grid.Cols && row < _activeLayer.Grid.Rows;

        switch (_tool)
        {
            case TileEditTool.Brush:
                if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
                {
                    if (!valid) return;
                    _isPainting = true;
                    _brushUndoPushed = false;
                    _lastPaintCell = new Point(-1, -1);
                    int tileId = e.Button == MouseButtons.Left
                        ? (_selectedTile?.Id ?? -1)
                        : -1;
                    PaintBrushAt(col, row, tileId);
                }
                break;

            case TileEditTool.Eraser:
                if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
                {
                    if (!valid) return;
                    _isPainting = true;
                    _brushUndoPushed = false;
                    _lastPaintCell = new Point(-1, -1);
                    PaintBrushAt(col, row, -1);
                }
                break;

            case TileEditTool.Fill:
                if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
                {
                    if (!valid) return;
                    // 选区限制：填充起点必须在选区内，否则不填充、不压栈
                    if (_selection != null && !PointInSelection(col, row)) return;
                    int newId = e.Button == MouseButtons.Left
                        ? (_selectedTile?.Id ?? -1)
                        : -1;
                    if (_activeLayer!.Locked) return;
                    _map.PushUndo(_activeLayer);
                    int oldId = _activeLayer.Grid[col, row];
                    if (oldId != newId)
                    {
                        DoFloodFill(_activeLayer, col, row, newId);
                        _map.IsDirty = true;
                        Invalidate();
                        CellPainted?.Invoke();
                    }
                }
                break;

            case TileEditTool.Rectangle:
            case TileEditTool.Line:
                if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
                {
                    if (!valid) return;
                    _dragStartCell = new Point(col, row);
                    _dragCurrentCell = new Point(col, row);
                    _isDraggingShape = true;
                }
                break;

            case TileEditTool.Eyedropper:
                if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
                {
                    if (!valid) return;
                    int id = _activeLayer!.Grid[col, row];
                    TilePicked?.Invoke(this, id);
                }
                break;

            case TileEditTool.Select:
                if (e.Button == MouseButtons.Left)
                {
                    if (!valid) return;
                    // 若已有选区且点击在选区内，则进入"平移选区"模式
                    if (_selection != null && PointInSelection(col, row))
                    {
                        _isMovingSelection = true;
                        _selectionMoveStartCell = new Point(col, row);
                        _selectionOriginAtMoveStart = new Point(_selection.OriginCol, _selection.OriginRow);
                        _selectionLifted = false;
                        _selectionLastAppliedOrigin = new Point(-1, -1);
                    }
                    else
                    {
                        _isSelecting = true;
                        _dragStartCell = new Point(col, row);
                        _dragCurrentCell = new Point(col, row);
                    }
                }
                else if (e.Button == MouseButtons.Right)
                {
                    // 右键清空选区
                    ClearSelection();
                }
                break;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_map == null) return;

        if (_isPanning)
        {
            _panOffset = new PointF(_panOrigin.X + (e.X - _panStart.X), _panOrigin.Y + (e.Y - _panStart.Y));
            Invalidate();
            return;
        }

        var (col, row) = ScreenToCell(e.X, e.Y);
        if (col != _hoverCell.X || row != _hoverCell.Y)
        {
            _hoverCell = new Point(col, row);
            HoverCellChanged?.Invoke(col, row);
            Invalidate();
        }

        // 正在进行的操作按工具分派
        if (_isPainting && _activeLayer != null &&
            (col != _lastPaintCell.X || row != _lastPaintCell.Y))
        {
            if (col >= 0 && row >= 0 && col < _activeLayer.Grid.Cols && row < _activeLayer.Grid.Rows)
            {
                int tileId = (_tool == TileEditTool.Eraser) || ((_tool == TileEditTool.Brush) && ((e.Button & MouseButtons.Right) != 0))
                    ? -1
                    : (_selectedTile?.Id ?? -1);
                PaintBrushAt(col, row, tileId);
            }
        }

        if (_isDraggingShape)
        {
            _dragCurrentCell = new Point(col, row);
            Invalidate();
        }

        if (_isSelecting)
        {
            _dragCurrentCell = new Point(col, row);
            Invalidate();
        }

        if (_isMovingSelection && _selection != null)
        {
            int dx = col - _selectionMoveStartCell.X;
            int dy = row - _selectionMoveStartCell.Y;
            int newOriginCol = _selectionOriginAtMoveStart.X + dx;
            int newOriginRow = _selectionOriginAtMoveStart.Y + dy;
            // 约束到网格内
            int maxCol = Math.Max(0, _activeLayer!.Grid.Cols - _selection.Width);
            int maxRow = Math.Max(0, _activeLayer.Grid.Rows - _selection.Height);
            newOriginCol = Math.Clamp(newOriginCol, 0, maxCol);
            newOriginRow = Math.Clamp(newOriginRow, 0, maxRow);

            if (newOriginCol == _selection.OriginCol && newOriginRow == _selection.OriginRow)
                return; // 整数格对齐后无位移，不动网格

            int w = _selection.Width;
            int h = _selection.Height;

            if (!_selectionLifted)
            {
                // 首次位移：把选区内容从实时网格抬起（快照），并清空原区域
                _map!.PushUndo(_activeLayer);
                int oldCol = _selection.OriginCol;
                int oldRow = _selection.OriginRow;
                int[,] snap = new int[w, h];
                for (int r = 0; r < h; r++)
                    for (int c = 0; c < w; c++)
                        snap[c, r] = _activeLayer.Grid[oldCol + c, oldRow + r];
                _selection = new TileSelection(oldCol, oldRow, snap);
                WriteTileRect(new BoundingBox(oldCol, oldRow, w, h), -1);
                _selectionLifted = true;
            }
            else
            {
                // 清掉上一帧已落盘的选区位置（内容随之"挪走"）
                WriteTileRect(new BoundingBox(_selectionLastAppliedOrigin.X, _selectionLastAppliedOrigin.Y, w, h), -1);
            }

            // 在新原点落盘选区内容（整数格原点 = 网格对齐）
            WriteSelection(new BoundingBox(newOriginCol, newOriginRow, w, h), _selection);
            _selection.OriginCol = newOriginCol;
            _selection.OriginRow = newOriginRow;
            _selectionLastAppliedOrigin = new Point(newOriginCol, newOriginRow);
            _map!.IsDirty = true;
            Invalidate();
            CellPainted?.Invoke();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Middle)
        {
            _isPanning = false;
            Cursor = (_tool == TileEditTool.Brush || _tool == TileEditTool.Eraser) && _selectedTile != null
                ? Cursors.Cross : Cursors.Default;
        }

        if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right) return;

        if (_isPainting)
        {
            _isPainting = false;
            _brushUndoPushed = false;
            _lastPaintCell = new Point(-1, -1);
        }

        if (_isDraggingShape && _map != null && _activeLayer != null)
        {
            try
            {
                if (!_activeLayer.Locked)
                {
                    bool leftBtn = e.Button == MouseButtons.Left;
                    int tileId = leftBtn
                        ? (_selectedTile?.Id ?? -1)
                        : -1;

                    int x0 = _dragStartCell.X;
                    int y0 = _dragStartCell.Y;
                    int x1 = _dragCurrentCell.X;
                    int y1 = _dragCurrentCell.Y;
                    if (x0 < 0 || x1 < 0 || y0 < 0 || y1 < 0) return;

                    var bb = new BoundingBox(
                        Math.Min(x0, x1), Math.Min(y0, y1),
                        Math.Abs(x1 - x0) + 1, Math.Abs(y1 - y0) + 1);

                    if (_tool == TileEditTool.Rectangle)
                    {
                        _map.PushUndo(_activeLayer);
                        WriteTileRect(bb, tileId, clipToSelection: true);
                        _map.IsDirty = true;
                        var r = BoundingRectOf(bb);
                        r.Inflate(2, 2);
                        Invalidate(r);
                        CellPainted?.Invoke();
                    }
                    else if (_tool == TileEditTool.Line)
                    {
                        _map.PushUndo(_activeLayer);
                        bool shift = ModifierKeys.HasFlag(Keys.Shift);
                        IEnumerable<(int, int)> cells;
                        if (shift)
                            cells = BresenhamConstrained(x0, y0, x1, y1);
                        else
                            cells = Bresenham(x0, y0, x1, y1);
                        WriteLine(cells, tileId, clipToSelection: true);
                        _map.IsDirty = true;
                        var r = BoundingRectOf(bb);
                        r.Inflate(2, 2);
                        Invalidate(r);
                        CellPainted?.Invoke();
                    }
                }
            }
            finally
            {
                _isDraggingShape = false;
                _dragStartCell = new Point(-1, -1);
                _dragCurrentCell = new Point(-1, -1);
            }
        }

        if (_isSelecting && _activeLayer != null)
        {
            try
            {
                int x0 = _dragStartCell.X;
                int y0 = _dragStartCell.Y;
                int x1 = _dragCurrentCell.X;
                int y1 = _dragCurrentCell.Y;
                if (x0 >= 0 && y0 >= 0 && x1 >= 0 && y1 >= 0)
                {
                    int minC = Math.Min(x0, x1);
                    int minR = Math.Min(y0, y1);
                    int maxC = Math.Max(x0, x1);
                    int maxR = Math.Max(y0, y1);
                    int w = maxC - minC + 1;
                    int h = maxR - minR + 1;
                    if (w > 0 && h > 0)
                    {
                        int[,] data = new int[w, h];
                        for (int c = 0; c < w; c++)
                            for (int r = 0; r < h; r++)
                                data[c, r] = _activeLayer.Grid[minC + c, minR + r];
                        _selection = new TileSelection(minC, minR, data);
                        SelectionChanged?.Invoke(this, EventArgs.Empty);
                        Invalidate();
                    }
                }
            }
            finally
            {
                _isSelecting = false;
                _dragStartCell = new Point(-1, -1);
                _dragCurrentCell = new Point(-1, -1);
            }
        }

        if (_isMovingSelection)
        {
            _isMovingSelection = false;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (_map == null) return;
        float factor = e.Delta > 0 ? 1.15f : 0.87f;
        AdjustZoom(factor, e.Location);
    }

    private void AdjustZoom(float factor, Point center)
    {
        if (_isPreviewMode) return;
        if (_activeLayer == null) return;
        int tw = Math.Max(1, _activeLayer.GridWidth);
        int th = Math.Max(1, _activeLayer.GridHeight);

        float oldCellW = tw * _zoom;
        float oldCellH = th * _zoom;
        float cellX = (center.X - _panOffset.X) / oldCellW;
        float cellY = (center.Y - _panOffset.Y) / oldCellH;

        float newZoom = Math.Clamp(_zoom * factor, 0.1f, 8f);
        if (Math.Abs(newZoom - _zoom) < 0.001f) return;
        _zoom = newZoom;

        float newCellW = tw * _zoom;
        float newCellH = th * _zoom;
        _panOffset = new PointF(center.X - cellX * newCellW, center.Y - cellY * newCellH);
        Invalidate();
    }

    // —— 原 PaintCell：单格写入，保留以兼容笔刷单格场景 ——

    private void PaintCell(int col, int row, int tileId)
    {
        if (_map == null || _activeLayer == null) return;
        if (_activeLayer.Locked) return;
        if ((uint)col >= (uint)_activeLayer.Grid.Cols) return;
        if ((uint)row >= (uint)_activeLayer.Grid.Rows) return;
        if (_activeLayer.Grid[col, row] == tileId) return;

        _map.PushUndo(_activeLayer);
        _activeLayer.Grid[col, row] = tileId;
        _lastPaintCell = new Point(col, row);
        _map.IsDirty = true;

        var rect = CellToScreenRect(col, row);
        rect.Inflate(2, 2);
        Invalidate(rect);
        CellPainted?.Invoke();
    }

    // —— 高级工具核心：按"一次操作一次 undo"写入 ——

    private bool _brushUndoPushed; // 当前笔触是否已 PushUndo（用于合并拖拽为一次撤销）

    private void PaintBrushAt(int col, int row, int tileId)
    {
        if (_map == null || _activeLayer == null) return;
        if (_activeLayer.Locked) return;
        if ((uint)col >= (uint)_activeLayer.Grid.Cols || (uint)row >= (uint)_activeLayer.Grid.Rows) return;

        bool anyChanged = false;
        foreach (var (c, r) in EnumerateBrushCells(col, row))
        {
            if ((uint)c >= (uint)_activeLayer.Grid.Cols || (uint)r >= (uint)_activeLayer.Grid.Rows) continue;
            if (!IsWriteAllowed(c, r)) continue;   // 选区限制：选区外格子不写入
            if (_activeLayer.Grid[c, r] != tileId)
            {
                if (!_brushUndoPushed)
                {
                    _map.PushUndo(_activeLayer);
                    _brushUndoPushed = true;
                }
                _activeLayer.Grid[c, r] = tileId;
                anyChanged = true;
            }
        }
        if (!anyChanged) return;

        _lastPaintCell = new Point(col, row);
        _map.IsDirty = true;

        // 刷新受影响区域
        var rect = BoundingRectOfBrush(col, row);
        rect.Inflate(2, 2);
        Invalidate(rect);
        CellPainted?.Invoke();
    }

    private void DoFloodFill(EditorLayer layer, int startCol, int startRow, int newId)
    {
        int oldId = layer.Grid[startCol, startRow];
        if (oldId == newId) return;
        var stack = new Stack<(int c, int r)>();
        stack.Push((startCol, startRow));
        int minC = startCol, maxC = startCol, minR = startRow, maxR = startRow;
        while (stack.Count > 0)
        {
            var (c, r) = stack.Pop();
            if (c < 0 || r < 0 || c >= layer.Grid.Cols || r >= layer.Grid.Rows) continue;
            if (!IsWriteAllowed(c, r)) continue;   // 选区边界：不填充、不向选区外扩散
            if (layer.Grid[c, r] != oldId) continue;
            layer.Grid[c, r] = newId;
            if (c < minC) minC = c;
            if (c > maxC) maxC = c;
            if (r < minR) minR = r;
            if (r > maxR) maxR = r;
            stack.Push((c + 1, r));
            stack.Push((c - 1, r));
            stack.Push((c, r + 1));
            stack.Push((c, r - 1));
        }
    }

    private IEnumerable<(int, int)> FloodFillRegion(EditorLayer layer, int startCol, int startRow)
    {
        int oldId = layer.Grid[startCol, startRow];
        var visited = new HashSet<(int, int)>();
        var stack = new Stack<(int c, int r)>();
        stack.Push((startCol, startRow));
        while (stack.Count > 0)
        {
            var (c, r) = stack.Pop();
            if (c < 0 || r < 0 || c >= layer.Grid.Cols || r >= layer.Grid.Rows) continue;
            if (layer.Grid[c, r] != oldId) continue;
            if (!visited.Add((c, r))) continue;
            yield return (c, r);
            stack.Push((c + 1, r));
            stack.Push((c - 1, r));
            stack.Push((c, r + 1));
            stack.Push((c, r - 1));
        }
    }

    private void WriteTileRect(BoundingBox bb, int tileId, bool clipToSelection = false)
    {
        for (int r = bb.Row; r < bb.Row + bb.Height; r++)
            for (int c = bb.Col; c < bb.Col + bb.Width; c++)
            {
                if (clipToSelection && !IsWriteAllowed(c, r)) continue;
                _activeLayer!.Grid[c, r] = tileId;
            }
    }

    private void WriteLine(IEnumerable<(int, int)> cells, int tileId, bool clipToSelection = false)
    {
        foreach (var (c, r) in cells)
        {
            if (clipToSelection && !IsWriteAllowed(c, r)) continue;
            _activeLayer!.Grid[c, r] = tileId;
        }
    }

    private void WriteSelection(BoundingBox bb, TileSelection src)
    {
        int srcX = 0, srcY = 0;
        for (int r = bb.Row; r < bb.Row + bb.Height; r++)
        {
            srcX = 0;
            for (int c = bb.Col; c < bb.Col + bb.Width; c++)
            {
                if (srcX < src.Width && srcY < src.Height)
                {
                    int v = src.Data[srcX, srcY];
                    // 仅写入非空瓦片：选区内空单元格(-1)不得覆盖/擦除目标已有内容
                    if (v != -1)
                        _activeLayer!.Grid[c, r] = v;
                }
                srcX++;
            }
            srcY++;
        }
    }

    // —— 几何算法 ——

    private IEnumerable<(int, int)> EnumerateBrushCells(int centerCol, int centerRow)
    {
        if (_brushRadius <= 0)
        {
            yield return (centerCol, centerRow);
            yield break;
        }
        int r = _brushRadius;
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (_brushShape == BrushShape.Circle && dx * dx + dy * dy > r * r) continue;
            yield return (centerCol + dx, centerRow + dy);
        }
    }

    private static IEnumerable<(int, int)> EnumerateRectangleCells(int x0, int y0, int x1, int y1)
    {
        int minC = Math.Min(x0, x1);
        int maxC = Math.Max(x0, x1);
        int minR = Math.Min(y0, y1);
        int maxR = Math.Max(y0, y1);
        for (int r = minR; r <= maxR; r++)
            for (int c = minC; c <= maxC; c++)
                yield return (c, r);
    }

    private static IEnumerable<(int, int)> Bresenham(int x0, int y0, int x1, int y1)
    {
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;
        while (true)
        {
            yield return (x0, y0);
            if (x0 == x1 && y0 == y1) yield break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    private static IEnumerable<(int, int)> BresenhamConstrained(int x0, int y0, int x1, int y1)
    {
        // Shift 约束：取 dx 或 dy 较大者，强制另一维度跟随（水平/垂直/45°）
        int dx = Math.Abs(x1 - x0);
        int dy = Math.Abs(y1 - y0);
        if (dx >= dy)
        {
            int stepX = x1 >= x0 ? 1 : -1;
            int targetY = y0;
            int n = dx;
            for (int i = 0; i <= n; i++)
            {
                yield return (x0 + i * stepX, targetY);
                int desiredY = y0 + (int)Math.Round((double)(y1 - y0) * i / Math.Max(1, n));
                if (desiredY != targetY) targetY = desiredY;
            }
        }
        else
        {
            int stepY = y1 >= y0 ? 1 : -1;
            int targetX = x0;
            int n = dy;
            for (int i = 0; i <= n; i++)
            {
                yield return (targetX, y0 + i * stepY);
                int desiredX = x0 + (int)Math.Round((double)(x1 - x0) * i / Math.Max(1, n));
                if (desiredX != targetX) targetX = desiredX;
            }
        }
    }

    private bool PointInSelection(int col, int row)
    {
        if (_selection == null) return false;
        return col >= _selection.OriginCol && col < _selection.OriginCol + _selection.Width &&
               row >= _selection.OriginRow && row < _selection.OriginRow + _selection.Height;
    }

    /// <summary>
    /// 写入许可：无选区时一律放行；有选区时仅允许选区内格子。
    /// 用于把画笔/填充/矩形/直线等所有编辑操作约束在选区内（需求3）。
    /// </summary>
    private bool IsWriteAllowed(int col, int row)
    {
        if (_selection == null) return true;
        return PointInSelection(col, row);
    }

    private Rectangle BoundingRectOf(BoundingBox bb)
    {
        if (_activeLayer == null) return Rectangle.Empty;
        int tw = Math.Max(1, _activeLayer.GridWidth);
        int th = Math.Max(1, _activeLayer.GridHeight);
        float cellW = tw * _zoom;
        float cellH = th * _zoom;
        int x = (int)Math.Floor(bb.Col * cellW + _panOffset.X);
        int y = (int)Math.Floor(bb.Row * cellH + _panOffset.Y);
        int w = (int)Math.Ceiling(bb.Width * cellW);
        int h = (int)Math.Ceiling(bb.Height * cellH);
        return new Rectangle(x, y, w, h);
    }

    private Rectangle BoundingRectOfBrush(int centerCol, int centerRow)
    {
        if (_activeLayer == null) return Rectangle.Empty;
        int r = _brushRadius;
        return BoundingRectOf(new BoundingBox(centerCol - r, centerRow - r, 2 * r + 1, 2 * r + 1));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoverCell = new Point(-1, -1);
        _dragCurrentCell = new Point(-1, -1);
        HoverCellChanged?.Invoke(-1, -1);
        Invalidate();
        base.OnMouseLeave(e);
    }

    // ==================== 游戏预览模式 ====================

    public void SetPreviewMode(bool on, GamePreviewParameters? parameters)
    {
        _isPreviewMode = on;
        _preview = parameters;
        if (on)
        {
            _zoom = 1.0f;
            _panOffset = PointF.Empty;
            RecomputePreviewCenters();
            Focus();
        }
        Invalidate();
    }

    public bool IsPreviewMode => _isPreviewMode;
    public GamePreviewParameters? PreviewParameters => _preview;

    private void RecomputePreviewCenters()
    {
        if (_map == null) { _previewLayerCenters = null; return; }
        var (centers, whole) = CenterMathHelper.Recompute(_map);
        _previewLayerCenters = centers;
        _previewWholeMapCenter = whole;
    }

    private PointF WorldToCanvas(float worldX, float worldY)
    {
        if (_preview == null) return PointF.Empty;
        var origin = _preview.OriginInPixels;
        float cx = Width * 0.5f + _panOffset.X;
        float cy = Height * 0.5f + _panOffset.Y;
        float gameScreenX = origin.X + (worldX - _preview.CameraX) * _preview.CameraZoom;
        float gameScreenY = origin.Y + (worldY - _preview.CameraY) * _preview.CameraZoom;
        return new PointF(cx + gameScreenX - origin.X, cy + gameScreenY - origin.Y);
    }

    private PointF GameScreenToCanvas(float screenX, float screenY)
    {
        if (_preview == null) return PointF.Empty;
        var origin = _preview.OriginInPixels;
        float cx = Width * 0.5f + _panOffset.X;
        float cy = Height * 0.5f + _panOffset.Y;
        return new PointF(cx + screenX - origin.X, cy + screenY - origin.Y);
    }

    private (float wx, float wy) CanvasToWorld(float canvasX, float canvasY)
    {
        if (_preview == null) return (0, 0);
        var origin = _preview.OriginInPixels;
        float cx = Width * 0.5f + _panOffset.X;
        float cy = Height * 0.5f + _panOffset.Y;
        float gameScreenX = canvasX - cx + origin.X;
        float gameScreenY = canvasY - cy + origin.Y;
        return (_preview.CameraX + (gameScreenX - origin.X) / _preview.CameraZoom,
                _preview.CameraY + (gameScreenY - origin.Y) / _preview.CameraZoom);
    }

    private void PaintPreview(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Color.FromArgb(20, 20, 20));

        if (_map == null || _preview == null || _previewLayerCenters == null)
        {
            using var font = new Font("Microsoft YaHei UI", 12F);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var b = new SolidBrush(Color.LightGray);
            g.DrawString("无地图数据", font, b, new RectangleF(0, 0, Width, Height), sf);
            return;
        }

        float cameraZoom = _preview.CameraZoom;
        var originPx = _preview.OriginInPixels;
        int vpW = _preview.ViewportW;
        int vpH = _preview.ViewportH;

        var vpTopLeft = GameScreenToCanvas(0, 0);
        var vpBottomRight = GameScreenToCanvas(vpW, vpH);
        var vpRectOnCanvas = RectangleF.FromLTRB(
            Math.Min(vpTopLeft.X, vpBottomRight.X),
            Math.Min(vpTopLeft.Y, vpBottomRight.Y),
            Math.Max(vpTopLeft.X, vpBottomRight.X),
            Math.Max(vpTopLeft.Y, vpBottomRight.Y));

        bool overflow = _preview.ShowOverflow;

        float worldMinX, worldMaxX, worldMinY, worldMaxY;
        if (overflow)
        {
            var wc0 = CanvasToWorld(0, 0);
            var wc1 = CanvasToWorld(Width, Height);
            worldMinX = Math.Min(wc0.wx, wc1.wx);
            worldMaxX = Math.Max(wc0.wx, wc1.wx);
            worldMinY = Math.Min(wc0.wy, wc1.wy);
            worldMaxY = Math.Max(wc0.wy, wc1.wy);
        }
        else
        {
            worldMinX = _preview.CameraX + (0 - originPx.X) / cameraZoom;
            worldMaxX = _preview.CameraX + (vpW - originPx.X) / cameraZoom;
            worldMinY = _preview.CameraY + (0 - originPx.Y) / cameraZoom;
            worldMaxY = _preview.CameraY + (vpH - originPx.Y) / cameraZoom;
        }
        if (worldMinX > worldMaxX) (worldMinX, worldMaxX) = (worldMaxX, worldMinX);
        if (worldMinY > worldMaxY) (worldMinY, worldMaxY) = (worldMaxY, worldMinY);

        g.InterpolationMode = cameraZoom >= 2f ? InterpolationMode.NearestNeighbor : InterpolationMode.Default;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        var oldClip = g.Clip;
        g.SetClip(overflow ? new RectangleF(0, 0, Width, Height) : vpRectOnCanvas, CombineMode.Replace);

        var layersOrdered = _map.Layers.OrderBy(l => l.Depth).ToList();
        for (int li = 0; li < layersOrdered.Count; li++)
        {
            var layer = layersOrdered[li];
            if (!layer.Visible) continue;

            int tw = Math.Max(1, layer.GridWidth);
            int th = Math.Max(1, layer.GridHeight);

            int mapLi = _map.Layers.IndexOf(layer);
            var layerOrigin = CenterMathHelper.GetLayerOrigin(layer, _map, _previewLayerCenters, _previewWholeMapCenter, mapLi);

            int minCol = (int)Math.Floor((worldMinX - layerOrigin.X) / tw);
            int maxCol = (int)Math.Ceiling((worldMaxX - layerOrigin.X) / tw) - 1;
            int minRow = (int)Math.Floor((worldMinY - layerOrigin.Y) / th);
            int maxRow = (int)Math.Ceiling((worldMaxY - layerOrigin.Y) / th) - 1;
            minCol = Math.Max(0, minCol);
            maxCol = Math.Min(layer.Grid.Cols - 1, maxCol);
            minRow = Math.Max(0, minRow);
            maxRow = Math.Min(layer.Grid.Rows - 1, maxRow);
            if (minCol > maxCol || minRow > maxRow) continue;

            float tileScreenW = tw * cameraZoom;
            float tileScreenH = th * cameraZoom;

            for (int row = minRow; row <= maxRow; row++)
            for (int col = minCol; col <= maxCol; col++)
            {
                int tileId = layer.Grid[col, row];
                if (tileId == -1) continue;

                var tile = layer.FindTile(tileId);
                if (tile != null)
                    tile = ResolveAnimatedTile(layer, tile, _animTickAccumulatorMs);

                float worldX = layerOrigin.X + col * tw;
                float worldY = layerOrigin.Y + row * th;
                var screen = WorldToCanvas(worldX, worldY);

                var dst = new RectangleF(screen.X, screen.Y, tileScreenW, tileScreenH);

                if (tile?.Thumbnail != null)
                {
                    g.DrawImage(tile.Thumbnail, dst);
                }
                else
                {
                    using var purple = new SolidBrush(Color.Purple);
                    g.FillRectangle(purple, dst);
                }
            }
        }

        g.Clip = oldClip;
        PaintPreviewOverlays(g, originPx, cameraZoom, vpRectOnCanvas);
    }

    private void PaintPreviewOverlays(Graphics g, PointF originPx, float effZoom, RectangleF vpRectOnCanvas)
    {
        if (_preview == null) return;
        int vpW = _preview.ViewportW;
        int vpH = _preview.ViewportH;

        if (_preview.ShowViewportFrame)
        {
            using var pen = new Pen(Color.Cyan, 2f) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(pen, vpRectOnCanvas.X, vpRectOnCanvas.Y, vpRectOnCanvas.Width, vpRectOnCanvas.Height);

            using var font = new Font("Microsoft YaHei UI", 8F);
            using var brush = new SolidBrush(Color.Cyan);
            g.DrawString($"Viewport {vpW}x{vpH}", font, brush, vpRectOnCanvas.X + 4, vpRectOnCanvas.Y + 2);
        }

        if (_preview.ShowCenterCross)
        {
            var cx = GameScreenToCanvas(originPx.X, 0);
            var cx2 = GameScreenToCanvas(originPx.X, vpH);
            var cy = GameScreenToCanvas(0, originPx.Y);
            var cy2 = GameScreenToCanvas(vpW, originPx.Y);
            using var pen = new Pen(Color.Magenta, 1.5f) { DashStyle = DashStyle.Dash };
            g.DrawLine(pen, cx.X, cx.Y, cx2.X, cx2.Y);
            g.DrawLine(pen, cy.X, cy.Y, cy2.X, cy2.Y);
        }

        if (_preview.ShowGameGrid)
        {
            using var pen = new Pen(Color.FromArgb(30, 255, 255, 255), 0.5f);
            for (int x = 0; x <= vpW; x += 100)
            {
                var p1 = GameScreenToCanvas(x, 0);
                var p2 = GameScreenToCanvas(x, vpH);
                g.DrawLine(pen, p1.X, p1.Y, p2.X, p2.Y);
            }
            for (int y = 0; y <= vpH; y += 100)
            {
                var p1 = GameScreenToCanvas(0, y);
                var p2 = GameScreenToCanvas(vpW, y);
                g.DrawLine(pen, p1.X, p1.Y, p2.X, p2.Y);
            }
        }

        using var hudFont = new Font("Microsoft YaHei UI", 8F);
        using var hudBrush = new SolidBrush(Color.LightGray);
        string hud = $"VP: {_preview.ViewportW}x{_preview.ViewportH}  Cam: ({_preview.CameraX:F0}, {_preview.CameraY:F0})  Zoom: {_preview.CameraZoom:F1}  Origin: ({_preview.OriginX:F2}, {_preview.OriginY:F2}){(_preview.ShowOverflow ? "  [全貌]" : "")}";
        g.DrawString(hud, hudFont, hudBrush, 8, 8);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_isPreviewMode && _preview != null)
        {
            float step = e.Shift ? 32f : 8f;
            switch (e.KeyCode)
            {
                case System.Windows.Forms.Keys.W:
                case System.Windows.Forms.Keys.Up:
                    _preview.CameraY -= step; e.Handled = true; break;
                case System.Windows.Forms.Keys.S:
                case System.Windows.Forms.Keys.Down:
                    _preview.CameraY += step; e.Handled = true; break;
                case System.Windows.Forms.Keys.A:
                case System.Windows.Forms.Keys.Left:
                    _preview.CameraX -= step; e.Handled = true; break;
                case System.Windows.Forms.Keys.D:
                case System.Windows.Forms.Keys.Right:
                    _preview.CameraX += step; e.Handled = true; break;
            }
            if (e.Handled) Invalidate();
            return;
        }

        // 工具快捷键
        switch (e.KeyCode)
        {
            case Keys.B: SetTool(TileEditTool.Brush); e.Handled = true; break;
            case Keys.E: SetTool(TileEditTool.Eraser); e.Handled = true; break;
            case Keys.G: SetTool(TileEditTool.Fill); e.Handled = true; break;
            case Keys.R: SetTool(TileEditTool.Rectangle); e.Handled = true; break;
            case Keys.L: SetTool(TileEditTool.Line); e.Handled = true; break;
            case Keys.I: SetTool(TileEditTool.Eyedropper); e.Handled = true; break;
            case Keys.S: SetTool(TileEditTool.Select); e.Handled = true; break;
        }

        if (e.Control)
        {
            switch (e.KeyCode)
            {
                case Keys.C:
                    if (_selection != null)
                    {
                        _clipboard = _selection.Clone();
                        e.Handled = true;
                    }
                    break;
                case Keys.X:
                    if (_selection != null)
                    {
                        CutSelection();
                        e.Handled = true;
                    }
                    break;
                case Keys.V:
                    if (_clipboard != null && _hoverCell.X >= 0)
                    {
                        PasteClipboardAt(_hoverCell.X, _hoverCell.Y, asNewSelection: true);
                        e.Handled = true;
                    }
                    break;
            }
        }
        else
        {
            switch (e.KeyCode)
            {
                case Keys.Delete:
                    if (_selection != null)
                    {
                        DeleteSelection();
                        e.Handled = true;
                    }
                    break;
                case Keys.Oem4:
                    SetBrushRadius(_brushRadius - 1);
                    e.Handled = true;
                    break;
                case Keys.Oem6:
                    SetBrushRadius(_brushRadius + 1);
                    e.Handled = true;
                    break;
            }
        }
    }

    // —— 辅助结构 ——

    private readonly struct BoundingBox
    {
        public int Col { get; }
        public int Row { get; }
        public int Width { get; }
        public int Height { get; }

        public BoundingBox(int col, int row, int width, int height)
        {
            Col = col;
            Row = row;
            Width = width;
            Height = height;
        }
    }
}
