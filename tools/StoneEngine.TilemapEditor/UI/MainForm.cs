using System.ComponentModel;
using System.Drawing;
using StoneEngine.TilemapEditor.IO;
using StoneEngine.TilemapEditor.Models;

namespace StoneEngine.TilemapEditor.UI;

/// <summary>
///  主窗体：三栏布局（左调色板 / 中画布 / 右图层+属性），菜单栏 + 状态栏。
///  协调子控件同步，处理文件操作（新建/打开/保存/导出 .setmx）。
/// </summary>
public sealed class MainForm : Form
{
    private EditorTileMap _map = EditorTileMap.CreateNew();
    private string? _currentFilePath;

    private readonly TileCanvasControl _canvas;
    private readonly TilePalettePanel _palette;
    private readonly ToolsPanel _tools;
    private readonly LayerListPanel _layers;
    private readonly MapPropertiesPanel _props;
    private readonly TabControl _rightTabs;
    private readonly ImmersiveLayerBar _immersiveBar;
    private SplitContainer _rightSplit = null!;   // 右侧分栏（Panel2 在沉浸式模式切换为极简面板）
    private SplitContainer _leftSplit = null!;    // 左侧分栏（Panel1 = 瓦片栏，沉浸式模式固定宽度且不可调）
    private int _immersiveLeftSavedWidth;          // 进入沉浸式前保存的左侧栏原始宽度（退出时还原）
    private bool _immersive;                       // 沉浸式编辑模式开关
    private ToolStripMenuItem? _miImmersive;       // 视图菜单：沉浸式编辑开关
    private GamePreviewParameters? _currentPreviewParams;  // 游戏预览参数（跨对话框保持）
    private ToolStripMenuItem? _miCopy;
    private ToolStripMenuItem? _miCut;
    private ToolStripMenuItem? _miPaste;
    private ToolStripMenuItem? _miDeleteSel;
    private ToolStripMenuItem? _miClearSel;

    private readonly ToolStripStatusLabel _lblStatus;
    private readonly ToolStripStatusLabel _lblZoom;
    private readonly ToolStripStatusLabel _lblCoord;
    private readonly ToolStripStatusLabel _lblDirty;

    public MainForm()
    {
        Text = "StoneEngine 瓦片地图编辑器";
        KeyPreview = true;   // 让窗体级 OnKeyDown 优先接收 Esc（预览模式退出），再下发到聚焦控件
        ClientSize = new Size(1200, 800);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = Color.FromArgb(45, 45, 48);

        // —— 子控件 ——
        _canvas = new TileCanvasControl();
        _palette = new TilePalettePanel();
        _tools = new ToolsPanel();
        _layers = new LayerListPanel();
        _props = new MapPropertiesPanel();
        _immersiveBar = new ImmersiveLayerBar();

        _rightTabs = new TabControl
        {
            Dock = DockStyle.Fill,
            Appearance = TabAppearance.Normal,
        };
        var tabLayers = new TabPage("图层") { BackColor = Color.FromArgb(45, 45, 48) };
        tabLayers.Controls.Add(_layers);
        var tabProps = new TabPage("属性") { BackColor = Color.FromArgb(45, 45, 48) };
        tabProps.Controls.Add(_props);
        _rightTabs.TabPages.Add(tabLayers);
        _rightTabs.TabPages.Add(tabProps);

        // —— 布局：SplitContainer 三栏 ——
        _leftSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            BackColor = Color.FromArgb(30, 30, 30),
            BorderStyle = BorderStyle.Fixed3D,
        };

        // Panel1 = 横向容器：左侧 TilePalettePanel + 右侧 ToolsPanel（窄版竖向工具栏）
        var leftStack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.FromArgb(30, 30, 30),
        };
        leftStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));         // Palette 填充剩余宽度
        leftStack.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ToolsPanel.PreferredWidth));  // ToolsPanel 固定宽度
        leftStack.Controls.Add(_palette, 0, 0);
        leftStack.Controls.Add(_tools, 1, 0);
        _leftSplit.Panel1.Controls.Add(leftStack);

        var split2 = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            BackColor = Color.FromArgb(30, 30, 30),
        };
        _rightSplit = split2;
        split2.Panel1.Controls.Add(_canvas);
        split2.Panel2.Controls.Add(_rightTabs);
        _leftSplit.Panel2.Controls.Add(split2);

        // —— 状态栏 ——
        var status = new StatusStrip { BackColor = Color.FromArgb(37, 37, 38) };
        _lblStatus = new ToolStripStatusLabel { ForeColor = Color.LightGray, Text = "就绪" };
        _lblZoom = new ToolStripStatusLabel { ForeColor = Color.LightGray, Text = "缩放: 100%", Spring = true, TextAlign = ContentAlignment.MiddleRight };
        _lblCoord = new ToolStripStatusLabel { ForeColor = Color.LightGray, Text = "坐标: (-,-)", Spring = true, TextAlign = ContentAlignment.MiddleRight };
        _lblDirty = new ToolStripStatusLabel { ForeColor = Color.OrangeRed, Text = "" };
        status.Items.Add(_lblStatus);
        status.Items.Add(new ToolStripSeparator());
        status.Items.Add(_lblZoom);
        status.Items.Add(new ToolStripSeparator());
        status.Items.Add(_lblCoord);
        status.Items.Add(new ToolStripSeparator());
        status.Items.Add(_lblDirty);

        Controls.Add(_leftSplit);
        Controls.Add(status);
        var ms = BuildMenuStrip();
        MainMenuStrip = ms;
        Controls.Add(ms);
        BuildMenu();

        // —— 事件接线 ——
        _palette.SelectedTileChanged += tile =>
        {
            _canvas.SetSelectedTile(tile);
            if (tile != null)
                _lblStatus.Text = "选中瓦片: " + tile.Name + " (id=" + tile.Id + ")";
            else
                _lblStatus.Text = "就绪";
        };
        _palette.TilesChanged += () => { _map.IsDirty = true; UpdateDirty(); _canvas.RefreshAnimPresence(); _canvas.Invalidate(); };

        _layers.ActiveLayerChanged += layer =>
        {
            _map.ActiveLayer = layer;
            _canvas.SetActiveLayer(layer);
            if (layer != null)
                _palette.SetTiles(layer.Tiles, layer);
            _props.RefreshFromMap();
            _immersiveBar.SetActive(layer);
            _lblStatus.Text = "活跃图层: " + (layer?.Name ?? "(无)");
            _canvas.Invalidate();  // 活跃层切换 → 立即重绘蓝框 & 确认编辑目标
        };
        _layers.LayersChanged += () => { _map.IsDirty = true; UpdateDirty(); ;
            _canvas.Invalidate(); // 图层可见/锁定/顺序变更 → 立即重绘画布
        };

        _props.MapChanged += () =>
        {
            _canvas.Invalidate();
            UpdateDirty();
        };

        _immersiveBar.LayerAction += () =>
        {
            _canvas.Invalidate();   // 可见/锁定变更 → 立即重绘画布
            UpdateDirty();
        };

        _canvas.CellPainted += () =>
        {
            UpdateDirty();
            if (_activeLayerForStatus != null)
                _lblStatus.Text = "涂画: " + _activeLayerForStatus.Name;
        };
        _canvas.HoverCellChanged += (col, row) =>
        {
            _lblCoord.Text = "坐标: (" + (col >= 0 ? col.ToString() : "-") + "," + (row >= 0 ? row.ToString() : "-") + ")";
        };

        // —— 高级工具事件 ——
        _tools.ToolChanged += (_, tool) =>
        {
            _canvas.SetTool(tool);
            _lblStatus.Text = "工具: " + tool.ToString();
        };
        _tools.BrushSizeChanged += (_, size) => _canvas.SetBrushRadius(size);
        _tools.BrushShapeChanged += (_, shape) => _canvas.SetBrushShape(shape);
        _tools.ClearSelectionRequested += (_, _) => _canvas.ClearSelection();

        _canvas.TilePicked += (_, id) =>
        {
            _palette.SetSelectedTileById(id);
            _lblStatus.Text = id >= 0
                ? $"吸管吸取: id={id}"
                : "吸管吸取: 空瓦片";
        };
        _canvas.SelectionChanged += (_, _) =>
        {
            _tools.SetSelectionHasContent(_canvas.HasSelection);
            UpdateSelectionMenuState();
        };

        // 初始化：刷新所有面板
        _canvas.SetMap(_map);
        _layers.SetLayers(_map.Layers);
        _layers.SetActive(_map.ActiveLayer);
        _palette.SetTiles(_map.ActiveLayer?.Tiles ?? new List<EditorTile>(), _map.ActiveLayer);
        _props.SetMap(_map);
        UpdateTitle();
    }

    private EditorLayer? _activeLayerForStatus => _map.ActiveLayer;

    // —— 菜单 ——

    private MenuStrip BuildMenuStrip()
    {
        var ms = new MenuStrip { BackColor = Color.FromArgb(37, 37, 38), ForeColor = Color.White };
        return ms;
    }

    private void BuildMenu()
    {
        var ms = (MenuStrip)Controls.OfType<MenuStrip>().FirstOrDefault();
        if (ms == null) return;
        ms.Items.Clear();

        // 文件菜单
        var miFile = new ToolStripMenuItem("文件(&F)");
        miFile.DropDownItems.Add(NewMenuItem("新建(&N)", Keys.Control | Keys.N, OnNew));
        miFile.DropDownItems.Add(NewMenuItem("打开 .xml(&O)...", Keys.Control | Keys.O, OnOpen));
        miFile.DropDownItems.Add(new ToolStripSeparator());
        miFile.DropDownItems.Add(NewMenuItem("保存 .xml(&S)", Keys.Control | Keys.S, OnSave, "_save"));
        miFile.DropDownItems.Add(NewMenuItem("另存为 .xml(&A)...", Keys.Control | Keys.Shift | Keys.S, OnSaveAs, "_saveAs"));
        miFile.DropDownItems.Add(new ToolStripSeparator());
        miFile.DropDownItems.Add(NewMenuItem("导出 .setmx(&E)...", Keys.Control | Keys.E, OnExportSetmx, "_export"));
        miFile.DropDownItems.Add(new ToolStripSeparator());
        miFile.DropDownItems.Add(NewMenuItem("退出(&X)", Keys.None, (s, e) => Close()));
        ms.Items.Add(miFile);

        // 编辑菜单
        var miEdit = new ToolStripMenuItem("编辑(&E)");
        miEdit.DropDownItems.Add(NewMenuItem("撤销(&U)", Keys.Control | Keys.Z, OnUndo, "_undo"));
        miEdit.DropDownItems.Add(NewMenuItem("重做(&Y)", Keys.Control | Keys.Y, OnRedo, "_redo"));
        miEdit.DropDownItems.Add(new ToolStripSeparator());
        miEdit.DropDownItems.Add(NewMenuItem("清空当前层", Keys.Control | Keys.Shift | Keys.Delete, OnClearLayer));
        ms.Items.Add(miEdit);

        // 视图菜单
        var miView = new ToolStripMenuItem("视图(&V)");
        miView.DropDownItems.Add(NewMenuItem("放大", Keys.Control | Keys.Add, (s, e) => _canvas.ZoomIn()));
        miView.DropDownItems.Add(NewMenuItem("缩小", Keys.Control | Keys.Subtract, (s, e) => _canvas.ZoomOut()));
        miView.DropDownItems.Add(NewMenuItem("重置缩放", Keys.Control | Keys.NumPad0, (s, e) => _canvas.ResetZoom()));
        miView.DropDownItems.Add(NewMenuItem("适配窗口", Keys.Control | Keys.F, (s, e) => _canvas.FitToWindow()));
        miView.DropDownItems.Add(new ToolStripSeparator());
        _miImmersive = NewMenuItem("沉浸式编辑(&I)", Keys.F11, (s, e) => SetImmersive(!_immersive));
        _miImmersive.CheckOnClick = false;
        miView.DropDownItems.Add(_miImmersive);
        miView.DropDownItems.Add(new ToolStripSeparator());
        miView.DropDownItems.Add(NewMenuItem("游戏预览(&P)...", Keys.Control | Keys.P, (s, e) => OpenGamePreview()));
        miView.DropDownItems.Add(NewMenuItem("退出预览模式 (Esc)", Keys.None, (s, e) => ExitGamePreview()));
        ms.Items.Add(miView);

        // 工具菜单
        var miTools = new ToolStripMenuItem("工具(&T)");
        miTools.DropDownItems.Add(NewMenuItem("画笔 (B)", Keys.None, (s, e) => _tools.SetTool(TileEditTool.Brush)));
        miTools.DropDownItems.Add(NewMenuItem("橡皮擦 (E)", Keys.None, (s, e) => _tools.SetTool(TileEditTool.Eraser)));
        miTools.DropDownItems.Add(NewMenuItem("油漆桶 (G)", Keys.None, (s, e) => _tools.SetTool(TileEditTool.Fill)));
        miTools.DropDownItems.Add(NewMenuItem("矩形填充 (R)", Keys.None, (s, e) => _tools.SetTool(TileEditTool.Rectangle)));
        miTools.DropDownItems.Add(NewMenuItem("直线 (L)", Keys.None, (s, e) => _tools.SetTool(TileEditTool.Line)));
        miTools.DropDownItems.Add(NewMenuItem("吸管 (I)", Keys.None, (s, e) => _tools.SetTool(TileEditTool.Eyedropper)));
        miTools.DropDownItems.Add(NewMenuItem("选区 (S)", Keys.None, (s, e) => _tools.SetTool(TileEditTool.Select)));
        miTools.DropDownItems.Add(new ToolStripSeparator());
        miTools.DropDownItems.Add(NewMenuItem("笔刷半径 - ( [ )", Keys.None, (s, e) => _canvas.SetBrushRadius(_canvas.BrushRadius - 1)));
        miTools.DropDownItems.Add(NewMenuItem("笔刷半径 + ( ] )", Keys.None, (s, e) => _canvas.SetBrushRadius(_canvas.BrushRadius + 1)));
        miTools.DropDownItems.Add(NewMenuItem("圆形笔刷", Keys.None, (s, e) => _tools.SetBrushShape(BrushShape.Circle)));
        miTools.DropDownItems.Add(NewMenuItem("方形笔刷", Keys.None, (s, e) => _tools.SetBrushShape(BrushShape.Square)));
        miTools.DropDownItems.Add(new ToolStripSeparator());
        _miCopy = NewMenuItem("复制选区 (Ctrl+C)", Keys.Control | Keys.C, (s, e) => _canvas.SetClipboard(_canvas.GetSelection()?.Clone()));
        _miCopy.Enabled = false;
        _miCut = NewMenuItem("剪切选区 (Ctrl+X)", Keys.Control | Keys.X, (s, e) => _canvas.CutSelection());
        _miCut.Enabled = false;
        _miPaste = NewMenuItem("粘贴剪贴板 (Ctrl+V)", Keys.Control | Keys.V, (s, e) =>
        {
            _canvas.PasteAtHover();
        });
        _miPaste.Enabled = false;
        _miDeleteSel = NewMenuItem("删除选区 (Delete)", Keys.Delete, (s, e) => _canvas.DeleteSelection());
        _miDeleteSel.Enabled = false;
        _miClearSel = NewMenuItem("清空选区", Keys.None, (s, e) => _canvas.ClearSelection());
        _miClearSel.Enabled = false;
        miTools.DropDownItems.Add(_miCopy);
        miTools.DropDownItems.Add(_miCut);
        miTools.DropDownItems.Add(_miPaste);
        miTools.DropDownItems.Add(_miDeleteSel);
        miTools.DropDownItems.Add(_miClearSel);
        ms.Items.Add(miTools);

        // 帮助菜单
        var miHelp = new ToolStripMenuItem("帮助(&H)");
        miHelp.DropDownItems.Add(NewMenuItem("关于", Keys.None, (s, e) =>
            MessageBox.Show(this, "StoneEngine 瓦片地图编辑器 v1.0\n静态瓦片编辑 + .xml/.setmx 导出", "关于", MessageBoxButtons.OK, MessageBoxIcon.Information)));
        ms.Items.Add(miHelp);
    }

    private static ToolStripMenuItem NewMenuItem(string text, Keys shortcut, EventHandler handler, string? name = null)
    {
        var item = new ToolStripMenuItem(text, null, handler, shortcut);
        if (name != null) item.Name = name;
        return item;
    }

    // —— 文件操作 ——

    private void OnNew(object? sender, EventArgs e)
    {
        if (!ConfirmDiscard()) return;
        _map = EditorTileMap.CreateNew();
        _currentFilePath = null;
        _canvas.SetMap(_map);
        _layers.SetLayers(_map.Layers);
        _layers.SetActive(_map.ActiveLayer);
        _palette.SetTiles(_map.ActiveLayer?.Tiles ?? new List<EditorTile>(), _map.ActiveLayer);
        _props.SetMap(_map);
        _immersiveBar.SetActive(_map.ActiveLayer);
        UpdateTitle();
        _lblStatus.Text = "已新建地图";
    }

    private void OnOpen(object? sender, EventArgs e)
    {
        if (!ConfirmDiscard()) return;
        using var ofd = new OpenFileDialog
        {
            Filter = "瓦片地图 XML|*.xml|所有文件|*.*",
            Title = "打开瓦片地图",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var map = TileMapXmlSerializer.Load(ofd.FileName);
            _map = map;
            _currentFilePath = ofd.FileName;
            _canvas.SetMap(_map);
            _layers.SetLayers(_map.Layers);
            _layers.SetActive(_map.ActiveLayer);
            _palette.SetTiles(_map.ActiveLayer?.Tiles ?? new List<EditorTile>(), _map.ActiveLayer);
            _props.SetMap(_map);
            _immersiveBar.SetActive(_map.ActiveLayer);
            UpdateTitle();
            _lblStatus.Text = "已打开: " + Path.GetFileName(ofd.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "打开失败: " + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnSave(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(_currentFilePath))
        {
            OnSaveAs(sender, e);
            return;
        }
        SaveTo(_currentFilePath);
    }

    private void OnSaveAs(object? sender, EventArgs e)
    {
        using var sfd = new SaveFileDialog
        {
            Filter = "瓦片地图 XML|*.xml|所有文件|*.*",
            Title = "保存瓦片地图",
            FileName = Path.GetFileNameWithoutExtension(_currentFilePath ?? "new_map") + ".xml",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        _currentFilePath = sfd.FileName;
        SaveTo(_currentFilePath);
    }

    private void SaveTo(string path)
    {
        try
        {
            TileMapXmlSerializer.Save(_map, path);
            _map.IsDirty = false;
            UpdateDirty();
            UpdateTitle();
            _lblStatus.Text = "已保存: " + Path.GetFileName(path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "保存失败: " + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnExportSetmx(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(_currentFilePath))
        {
            MessageBox.Show(this, "请先保存 .xml 文件（.setmx 导出需要 .xml 路径作为基目录）", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            OnSaveAs(sender, e);
            if (string.IsNullOrEmpty(_currentFilePath)) return;
        }
        using var sfd = new SaveFileDialog
        {
            Filter = "StoneEngine 运行时瓦片地图|*.setmx|所有文件|*.*",
            Title = "导出 .setmx",
            FileName = Path.GetFileNameWithoutExtension(_currentFilePath!) + ".setmx",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SetmxExporter.Export(_map, _currentFilePath!, sfd.FileName);
            _lblStatus.Text = "已导出: " + Path.GetFileName(sfd.FileName);
            MessageBox.Show(this, "导出成功: " + sfd.FileName, ".setmx 导出", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            // 依赖缺失（如 MonoGame.Framework 版本不一致）附加可操作提示，避免只看到一句"找不到文件"
            MessageBox.Show(this, "导出失败: " + DependencyDiagnostics.Describe(ex), "错误",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // —— 编辑操作 ——

    private void OnUndo(object? sender, EventArgs e)
    {
        if (_map.Undo())
        {
            _canvas.Invalidate();
            UpdateDirty();
            _lblStatus.Text = "撤销";
        }
    }

    private void OnRedo(object? sender, EventArgs e)
    {
        if (_map.Redo())
        {
            _canvas.Invalidate();
            UpdateDirty();
            _lblStatus.Text = "重做";
        }
    }

    private void OnClearLayer(object? sender, EventArgs e)
    {
        if (_map.ActiveLayer == null) return;
        if (MessageBox.Show(this, "确认清空当前层所有瓦片?", "清空当前层", MessageBoxButtons.OKCancel, MessageBoxIcon.Question)
            != DialogResult.OK) return;
        _map.PushUndo(_map.ActiveLayer);
        _map.ActiveLayer.Grid.Clear();
        _map.IsDirty = true;
        _canvas.Invalidate();
        UpdateDirty();
        _lblStatus.Text = "已清空当前层";
    }

    // —— 通用 ——

    private bool ConfirmDiscard()
    {
        if (!_map.IsDirty) return true;
        var r = MessageBox.Show(this, "当前地图未保存，是否保存?", "提示", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (r == DialogResult.Yes)
        {
            OnSave(this, EventArgs.Empty);
            return !_map.IsDirty;
        }
        return r == DialogResult.No;
    }

    private void UpdateTitle()
    {
        string name = _currentFilePath != null ? Path.GetFileName(_currentFilePath) : "新地图";
        Text = "StoneEngine 瓦片地图编辑器 - " + name + (_map.IsDirty ? " *" : "");
    }

    private void UpdateDirty()
    {
        _lblDirty.Text = _map.IsDirty ? "未保存 ●" : "";
        UpdateTitle();
    }

    // ==================== 游戏预览模式 ====================

    private void OpenGamePreview()
    {
        using var dlg = new GamePreviewDialog(_currentPreviewParams ?? GamePreviewParameters.Default);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _currentPreviewParams = dlg.Result;
            _canvas.SetPreviewMode(true, _currentPreviewParams);
            _lblStatus.Text = "游戏预览模式（WASD 移动相机 / Esc 退出）";
        }
    }

    private void ExitGamePreview()
    {
        if (!_canvas.IsPreviewMode) return;
        _canvas.SetPreviewMode(false, null);
        _lblStatus.Text = "已退出预览模式";
    }

    /// <summary>
    /// 切换沉浸式编辑模式：
    ///  · 开启：左侧瓦片栏变极简单列竖向滚动视图（导入功能移到右键菜单），且宽度固定为
    ///    「当前瓦片格子宽度 + 15」、分隔条锁定不可拖动；右侧属性栏替换为仅含
    ///    「可见/隐藏」「锁定/解锁」两个按钮的极简面板（作用于当前活跃图层）。
    ///  · 关闭：恢复原始三栏布局（左侧完整工具栏 + 右侧 图层/属性 选项卡），左侧栏宽度与可拖动性还原。
    /// </summary>
    private void SetImmersive(bool on)
    {
        if (on == _immersive) return;
        _immersive = on;

        // 左侧调色板：极简单列模式
        _palette.SetImmersive(on);

        // 左侧栏宽度：进入 immersive 时固定并锁定分隔条；退出时还原原始宽度并解锁
        // 固定宽度 = 工具面板宽 + 格子宽 + 15（居中预留） + 垂直滚动条宽。
        if (on)
        {
            _immersiveLeftSavedWidth = _leftSplit.SplitterDistance;            // 先保存原始宽度（此刻仍非 immersive）
            _leftSplit.SplitterDistance = ToolsPanel.PreferredWidth + _palette.CellWidth + 15 + System.Windows.Forms.SystemInformation.VerticalScrollBarWidth;
            _leftSplit.IsSplitterFixed = true;                                 // 不可再拖动
        }
        else
        {
            _leftSplit.IsSplitterFixed = false;                                // 恢复可拖动
            _leftSplit.SplitterDistance = _immersiveLeftSavedWidth;            // 还原原始宽度
        }

        // 右侧：沉浸式 → 两按钮极简面板；普通 → 恢复 图层/属性 选项卡
        if (on)
        {
            _rightSplit.Panel2.Controls.Remove(_rightTabs);
            _rightSplit.Panel2.Controls.Add(_immersiveBar);
            _immersiveBar.SetActive(_map.ActiveLayer);
        }
        else
        {
            _rightSplit.Panel2.Controls.Remove(_immersiveBar);
            _rightSplit.Panel2.Controls.Add(_rightTabs);
            _props.RefreshFromMap();
        }

        if (_miImmersive != null) _miImmersive.Checked = on;
        _lblStatus.Text = on ? "沉浸式编辑：已开启（左侧极简瓦片栏 / 右侧可见·锁定）" : "已退出沉浸式编辑";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!ConfirmDiscard())
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // 预览模式：Esc 退出（WinForms 不允许把 Keys.Escape 设为菜单 ShortcutKeys，故在此处理）
        if (_canvas.IsPreviewMode && e.KeyCode == Keys.Escape)
        {
            ExitGamePreview();
            e.Handled = true;
            return;
        }

        // 放大/缩小快捷键（Ctrl+= / Ctrl+-）
        if (e.Control && (e.KeyCode == Keys.OemMinus || e.KeyCode == Keys.Subtract))
        {
            _canvas.ZoomOut();
            e.Handled = true;
            return;
        }
        if (e.Control && (e.KeyCode == Keys.Oemplus || e.KeyCode == Keys.Add))
        {
            _canvas.ZoomIn();
            e.Handled = true;
            return;
        }

        // 选区剪贴板快捷键（当画布聚焦时优先路由到画布）
        if (_canvas.Focused)
        {
            if (e.Control && !e.Shift && !e.Alt)
            {
                switch (e.KeyCode)
                {
                    case Keys.C:
                        if (_canvas.HasSelection) { _canvas.SetClipboard(_canvas.GetSelection()?.Clone()); e.Handled = true; }
                        break;
                    case Keys.X:
                        if (_canvas.HasSelection) { _canvas.CutSelection(); e.Handled = true; }
                        break;
                    case Keys.V:
                        var cb = _canvas.Clipboard;
                        if (cb != null) { _canvas.PasteAtHover(); e.Handled = true; }
                        break;
                }
            }
            else if (!e.Control && !e.Shift && !e.Alt && e.KeyCode == Keys.Delete && _canvas.HasSelection)
            {
                _canvas.DeleteSelection();
                e.Handled = true;
            }
        }

        base.OnKeyDown(e);
    }

    private void UpdateSelectionMenuState()
    {
        bool hasSel = _canvas.HasSelection;
        bool hasCb = _canvas.Clipboard != null;
        if (_miCopy != null) _miCopy.Enabled = hasSel;
        if (_miCut != null) _miCut.Enabled = hasSel;
        if (_miPaste != null) _miPaste.Enabled = hasCb;
        if (_miDeleteSel != null) _miDeleteSel.Enabled = hasSel;
        if (_miClearSel != null) _miClearSel.Enabled = hasSel;
    }
}
