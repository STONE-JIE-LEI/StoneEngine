using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using StoneEngine.TilemapEditor.Models;

namespace StoneEngine.TilemapEditor.UI;

/// <summary>
///  左侧瓦片调色板面板：顶部导入按钮 / 中部瓦片缩略图 / 底部信息 Label。
///  动画相关扩展：
///  - 瓦片缩略图左上角显示"▶"动画角标（Tile.IsAnimated=true 时）
///  - 右键菜单：编辑动画帧 / 清除动画 / 重命名瓦片 / 浏览纹理
///  - 选中瓦片底部 info 显示：帧数 / 总时长 / 类型（StaticTile or AnimatedTile）
/// </summary>
public sealed class TilePalettePanel : UserControl
{
    private readonly FlowLayoutPanel _flow;
    private readonly Label _lblInfo;
    private readonly Panel _infoPanel;
    private readonly Panel _topBar;
    private readonly Button _btnImport;

    private List<EditorTile> _tiles = new();
    private EditorLayer? _currentLayer;   // 动画编辑要在同 layer 内找帧瓦片
    private EditorTile? _selected;
    private int _nextId = 1;
    private bool _immersive;              // 沉浸式模式：极简单列瓦片视图，导入功能整合到右键菜单

    /// <summary>调色板中单个瓦片图像的格子尺寸（像素）。沉浸式模式下左侧瓦片栏宽度 = 此值 + 15。</summary>
    public const int TileCellSize = 48;

    public event Action<EditorTile?>? SelectedTileChanged;
    public event Action? TilesChanged;

    public TilePalettePanel()
    {
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(45, 45, 48);

                _topBar = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Color.FromArgb(37, 37, 38) };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Color.FromArgb(37, 37, 38), Padding = new Padding(2) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35F));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35F));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));

        var tip = new ToolTip { AutoPopDelay = 6000, InitialDelay = 300 };

        _btnImport = new Button
        {
            Text = "导入纹理 (静态)",
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = Color.FromArgb(0, 122, 204),
            Font = new Font("Microsoft YaHei UI", 9F),
            Margin = new Padding(1),
        };
        _btnImport.FlatAppearance.BorderSize = 0;
        _btnImport.Click += OnImportClick;
        tip.SetToolTip(_btnImport, "导入静态瓦片纹理（PNG / JPG / BMP，可多选）");

        var btnImportAtlas = new Button
        {
            Text = "导入图集 (动画)",
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = Color.FromArgb(163, 73, 164),
            Font = new Font("Microsoft YaHei UI", 9F),
            Margin = new Padding(1),
        };
        btnImportAtlas.FlatAppearance.BorderSize = 0;
        btnImportAtlas.Click += OnImportAtlasClick;
        tip.SetToolTip(btnImportAtlas, "导入图集：PNG 按网格切割，或 GIF 逐帧提取，自动生成动画瓦片");

        var btnRemoveAll = new Button
        {
            Text = "移除全部",
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = Color.FromArgb(196, 43, 28),
            Font = new Font("Microsoft YaHei UI", 9F),
            Margin = new Padding(1),
        };
        btnRemoveAll.FlatAppearance.BorderSize = 0;
        btnRemoveAll.Click += (_, _) => RemoveAllTiles();
        tip.SetToolTip(btnRemoveAll, "移除当前图层全部瓦片（地图网格引用一并清空，需确认）");

        table.Controls.Add(_btnImport, 0, 0);
        table.Controls.Add(btnImportAtlas, 1, 0);
        table.Controls.Add(btnRemoveAll, 2, 0);
        _topBar.Controls.Add(table);


        _flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Color.FromArgb(30, 30, 30),
            WrapContents = true,
            Padding = new Padding(4),
            ContextMenuStrip = BuildFlowContextMenu(),
        };

        _infoPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.FromArgb(37, 37, 38),
        };
        _lblInfo = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            ForeColor = Color.LightGray,
            BackColor = Color.FromArgb(37, 37, 38),
            Font = new Font("Consolas", 8F),
            Padding = new Padding(8),
            Text = "无选中瓦片",
        };
        _infoPanel.Controls.Add(_lblInfo);

        Controls.Add(_flow);
        Controls.Add(_topBar);
        Controls.Add(_infoPanel);
    }

    /// <summary>设置瓦片集合（和当前所属 Layer，动画编辑会用到）。</summary>
    public void SetTiles(List<EditorTile> tiles, EditorLayer? currentLayer = null)
    {
        _tiles = tiles;
        _currentLayer = currentLayer;
        _nextId = tiles.Count == 0 ? 1 : tiles.Max(t => t.Id) + 1;
        _selected = null;
        RebuildButtons();
        UpdateInfo();
        SelectedTileChanged?.Invoke(null);
    }

    public EditorTile? SelectedTile => _selected;

    /// <summary>当前瓦片图像格子的宽度（像素），供沉浸式模式下固定左侧栏宽度使用。</summary>
    public int CellWidth => TileCellSize;

    /// <summary>
    ///  按瓦片 Id 选中瓦片（吸管回显调用）。
    ///  若 id=-1 或未找到对应瓦片，则清空选中。
    /// </summary>
    public void SetSelectedTileById(int id)
    {
        if (id < 0)
        {
            SelectTile(null);
            return;
        }
        var tile = _tiles.FirstOrDefault(t => t.Id == id);
        SelectTile(tile);
    }

    private void SelectTile(EditorTile? tile)
    {
        _selected = tile;
        foreach (var c in _flow.Controls.OfType<TileButton>())
            c.IsSelected = ReferenceEquals(c.Tile, _selected);
        _flow.Invalidate(true);
        UpdateInfo();
        SelectedTileChanged?.Invoke(_selected);
    }

    /// <summary>
    /// 切换沉浸式模式。
    /// 开启：隐藏顶部导入/移除按钮条与底部信息栏，瓦片流改为单列（TopDown）竖向滚动的极简视图；
    ///       原导入/移除功能通过右键菜单提供（见 <see cref="BuildFlowContextMenu"/>）。
    /// 关闭：恢复多列网格布局与完整工具栏。
    /// </summary>
    public void SetImmersive(bool on)
    {
        _immersive = on;
        _topBar.Visible = !on;     // 顶部导入/移除按钮条
        _infoPanel.Visible = !on; // 底部信息栏
        _flow.WrapContents = !on; // 沉浸式：不换行 → 单列
        _flow.FlowDirection = on ? FlowDirection.TopDown : FlowDirection.LeftToRight;
        _flow.Invalidate(true);
    }

    // —— 菜单项字段：在 Opening 事件里按静态/动画瓦片切换可见性 ——
    private ToolStripMenuItem? _miCreateAnim;    // StaticTile：创建动画合成瓦片（新增一个独立条目）
    private ToolStripMenuItem? _miEditAnim;      // AnimatedTile：编辑当前动画帧
    private ToolStripMenuItem? _miClearAnim;     // AnimatedTile：清除动画，变回普通静态瓦片
    private ToolStripMenuItem? _miDeleteTile;    // AnimatedTile（合成瓦片）：直接删除该瓦片
    private ToolStripMenuItem? _miRemoveAll;     // 任意：一键移除当前图层全部瓦片
    private ToolStripMenuItem? _miEditTile;      // 两种瓦片都有：重命名/改纹理
    private ToolStripMenuItem? _miImportStatic;  // 沉浸式模式入口：导入静态纹理
    private ToolStripMenuItem? _miImportAtlas;   // 沉浸式模式入口：导入图集（动画）
    private ToolStripSeparator? _miPaletteSep;   // 调色板级（导入/移除）与瓦片级的分隔
    private ToolStripSeparator? _sep1, _sep2;

    private ContextMenuStrip BuildFlowContextMenu()
    {
        var cms = new ContextMenuStrip { Renderer = new PaletteDarkMenuRenderer(), BackColor = Color.FromArgb(37,37,38), ForeColor = Color.White };

        _miCreateAnim = new ToolStripMenuItem("以该静态瓦片为模板，创建新的动画合成瓦片") { ForeColor = Color.White };
        _miCreateAnim.Click += (_, _) => { if (_selected != null && _currentLayer != null) CreateNewAnimationTileFrom(_selected); };

        _miEditAnim = new ToolStripMenuItem("编辑动画帧序列") { ForeColor = Color.White };
        _miEditAnim.Click += (_, _) => { if (_selected != null && _currentLayer != null) OpenAnimationEditor(_selected); };

        _miClearAnim = new ToolStripMenuItem("清除动画（此瓦片还原为静态瓦片）") { ForeColor = Color.White };
        _miClearAnim.Click += (_, _) => { if (_selected != null && _currentLayer != null) ClearAnimation(_selected); };

        _miDeleteTile = new ToolStripMenuItem("从图层排除该瓦片（含联动清空网格引用）") { ForeColor = Color.FromArgb(255, 140, 140) };
        _miDeleteTile.Click += (_, _) => { if (_selected != null && _currentLayer != null) DeleteTile(_selected); };

        _miRemoveAll = new ToolStripMenuItem("移除所有瓦片（当前图层全部清空）") { ForeColor = Color.FromArgb(255, 110, 110) };
        _miRemoveAll.Click += (_, _) => RemoveAllTiles();

        _miEditTile = new ToolStripMenuItem("重命名/更改纹理") { ForeColor = Color.White };
        _miEditTile.Click += (_, _) => { if (_selected != null) EditTile(_selected); };

        // —— 调色板级入口（沉浸式模式的主操作；普通模式隐藏）——
        _miImportStatic = new ToolStripMenuItem("导入纹理 (静态)") { ForeColor = Color.White };
        _miImportStatic.Click += (_, _) => OnImportClick(this, EventArgs.Empty);
        _miImportAtlas = new ToolStripMenuItem("导入图集 (动画)") { ForeColor = Color.White };
        _miImportAtlas.Click += (_, _) => OnImportAtlasClick(this, EventArgs.Empty);
        _miPaletteSep = new ToolStripSeparator();

        _sep1 = new ToolStripSeparator();
        _sep2 = new ToolStripSeparator();

        // 顺序：调色板级（导入/移除）→ 分隔 → 瓦片级
        cms.Items.Add(_miImportStatic);
        cms.Items.Add(_miImportAtlas);
        cms.Items.Add(_miRemoveAll);
        cms.Items.Add(_miPaletteSep);
        cms.Items.Add(_miCreateAnim);
        cms.Items.Add(_miEditAnim);
        cms.Items.Add(_miClearAnim);
        cms.Items.Add(_miDeleteTile);
        cms.Items.Add(_sep1);
        cms.Items.Add(_miEditTile);
        cms.Items.Add(_sep2);

        cms.Opening += (_, args) =>
        {
            bool hasTile = _selected != null && _currentLayer != null;
            bool isAnimated = hasTile && _selected!.IsAnimated;
            bool immer = _immersive;

            // 调色板级入口：仅在沉浸式模式显示（普通模式由顶部工具栏提供）
            if (_miImportStatic != null) _miImportStatic.Visible = immer;
            if (_miImportAtlas  != null) _miImportAtlas.Visible  = immer;
            if (_miRemoveAll    != null) _miRemoveAll.Visible    = _currentLayer != null && _tiles.Count > 0; // 两种模式都提供
            if (_miPaletteSep   != null) _miPaletteSep.Visible   = immer || hasTile;

            // 按当前选中瓦片类型切换瓦片级菜单
            if (_miCreateAnim != null) _miCreateAnim.Visible = hasTile && !isAnimated;   // 仅静态瓦片可"创建新合成"
            if (_miEditAnim   != null) _miEditAnim.Visible   = hasTile && isAnimated;    // 仅动画瓦片可"编辑帧"
            if (_miClearAnim  != null) _miClearAnim.Visible  = hasTile && isAnimated;    // 仅动画瓦片可"清动画"
            if (_miDeleteTile != null) _miDeleteTile.Visible = hasTile;                 // 所有瓦片都能排除（StaticTile/AnimatedTile/Atlas）
            if (_sep1         != null) _sep1.Visible         = hasTile;
            if (_miEditTile   != null) _miEditTile.Visible   = hasTile;
            if (_sep2         != null) _sep2.Visible         = false;                   // 末尾分隔符默认隐藏

            // 取消条件：既无选中瓦片、又非沉浸式（沉浸式下导入入口始终可用）
            if (!hasTile && !immer) args.Cancel = true;
        };
        return cms;
    }

    /// <summary>以静态瓦片 baseTile 为模板，在瓦片列表末尾新增一个独立的动画合成瓦片（原静态瓦片完全不被修改）。</summary>
    private void CreateNewAnimationTileFrom(EditorTile baseTile)
    {
        if (_currentLayer == null) return;
        // 选一个新的 Id（保证不与现有 tiles 任何 Id 冲突）
        int newId = _currentLayer.Tiles.Count == 0 ? 1 : (_currentLayer.Tiles.Max(t => t.Id) + 1);
        var animTile = new EditorTile
        {
            Id = newId,
            Name = baseTile.Name + "_anim",
            TileType = "AnimatedTile",
            TexturePath = baseTile.TexturePath,   // 缩略图和原图 = 第一帧默认外观（用户可以在动画编辑器里改帧）
        };
        // 克隆缩略图
        if (baseTile.Thumbnail != null) animTile.Thumbnail = (Bitmap)baseTile.Thumbnail.Clone();
        animTile.Animation = new EditorTileAnimation();
        // 初始默认：1 帧（自身引用静态瓦片 id=baseTile.Id），200ms。用户在动画编辑器里再加其他帧
        animTile.Animation.Frames.Add(new EditorTileAnimationFrame { TileId = baseTile.Id, DurationMs = 200 });

        _currentLayer.Tiles.Add(animTile);
        _tiles = _currentLayer.Tiles;
        _nextId = newId + 1;

        // 选中新瓦片并打开动画编辑器（用户可以继续加帧/改时长）
        _selected = animTile;
        RebuildButtons();
        UpdateInfo();
        SelectedTileChanged?.Invoke(_selected);
        TilesChanged?.Invoke();
        OpenAnimationEditor(animTile);
    }

    /// <summary>从图层瓦片列表里删除一个瓦片（仅动画合成瓦片能点这个入口；静态瓦片删除风险太大暂不开放）。</summary>
    /// <summary>
    ///  从图层瓦片列表里排除（删除）一个瓦片：支持任意类型（静态/动画合成/图集）。
    ///  操作流程：
    ///   1. 统计 Grid 中引用该 tile.Id 的格子数；统计其他合成瓦片 Animation 帧引用
    ///   2. 弹窗提示所有影响 + 确认
    ///   3. 用户确认后：Grid 引用该 id 全部置空 -1；从 layer.Tiles 移除 tile；释放缩略图
    /// </summary>
    private void DeleteTile(EditorTile tile)
    {
        if (_currentLayer == null) return;

        // Step 1: 仅统计，不动数据
        int gridRefs = 0;
        var grid = _currentLayer.Grid;
        for (int y = 0; y < grid.Rows; y++)
        for (int x = 0; x < grid.Cols; x++)
            if (grid[x, y] == tile.Id) gridRefs++;

        int animFrameRefs = 0;
        foreach (var t in _currentLayer.Tiles)
        {
            if (ReferenceEquals(t, tile) || !t.IsAnimated) continue;
            foreach (var f in t.Animation!.Frames)
                if (f.TileId == tile.Id) animFrameRefs++;
        }

        string typeLabel = tile.IsAtlasBased ? "图集瓦片" : (tile.IsAnimated ? "动画合成瓦片" : "静态瓦片");
        string warn = $"确定要从图层【{_currentLayer.Name}】中排除 {typeLabel} id={tile.Id} ({tile.Name}) 吗？\n\n";
        if (gridRefs > 0)      warn += $"⚠ 地图网格中有 {gridRefs} 个格子引用此 id —— 会自动清空为空(-1)。\n";
        if (animFrameRefs > 0) warn += $"⚠ 另有 {animFrameRefs} 处动画帧引用此瓦片 —— 那些帧会退化为紫色占位叉（仍可保存/加载）。\n";
        if (gridRefs == 0 && animFrameRefs == 0) warn += "（未发现任何引用，可安全移除。）\n";
        warn += "\n是否继续？";
        if (MessageBox.Show(this, warn, "确认：从图层排除瓦片", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;

        // Step 2: 真正修改数据
        // 2a) 清空 Grid 所有引用（刚才只统计没改）
        
        for (int y = 0; y < grid.Rows; y++)
        for (int x = 0; x < grid.Cols; x++)
            if (grid[x, y] == tile.Id) grid[x, y] = -1;

        // 2b) 从瓦片列表里移除并释放资源
        _currentLayer.Tiles.Remove(tile);
        tile.DisposeThumbnail();
        _tiles = _currentLayer.Tiles;
        if (ReferenceEquals(_selected, tile)) _selected = null;
        RebuildButtons();
        UpdateInfo();
        SelectedTileChanged?.Invoke(_selected);
        TilesChanged?.Invoke();
    }

    /// <summary>
    ///  一键移除当前图层全部瓦片：
    ///   1. 确认弹窗（统计网格引用数量提示影响）
    ///   2. 清空 Grid 所有格子为 -1
    ///   3. 释放全部瓦片缩略图并从 layer.Tiles 清空
    /// </summary>
    private void RemoveAllTiles()
    {
        if (_currentLayer == null)
        {
            MessageBox.Show(this, "请先创建/选择一个图层后再移除。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (_currentLayer.Tiles.Count == 0)
        {
            MessageBox.Show(this, "当前图层没有可移除的瓦片。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // 统计网格引用（仅提示用，不动数据）
        int gridRefs = 0;
        var grid = _currentLayer.Grid;
        for (int y = 0; y < grid.Rows; y++)
        for (int x = 0; x < grid.Cols; x++)
            if (grid[x, y] >= 0) gridRefs++;

        string warn = $"确定要移除当前图层【{_currentLayer.Name}】的全部 {_currentLayer.Tiles.Count} 个瓦片吗？\n\n";
        warn += gridRefs > 0
            ? $"⚠ 地图网格中有 {gridRefs} 个格子引用了这些瓦片 —— 将一并清空为空(-1)。\n"
            : "（网格中未发现引用，可安全移除。）\n";
        warn += "此操作不可撤销，是否继续？";
        if (MessageBox.Show(this, warn, "确认：移除所有瓦片", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;

        // 清空网格引用
        grid.Clear();
        // 释放全部缩略图后清空瓦片列表
        foreach (var t in _currentLayer.Tiles) t.DisposeThumbnail();
        _currentLayer.Tiles.Clear();
        _tiles = _currentLayer.Tiles;
        _selected = null;
        _nextId = 1;
        RebuildButtons();
        UpdateInfo();
        SelectedTileChanged?.Invoke(null);
        TilesChanged?.Invoke();
    }


    private void RebuildButtons()
    {
        _flow.SuspendLayout();
        _flow.Controls.Clear();
        foreach (var tile in _tiles)
        {
            var btn = new TileButton(tile)
            {
                Size = new Size(TileCellSize, TileCellSize),
                Margin = new Padding(2),
                ContextMenuStrip = _flow.ContextMenuStrip,
            };
            btn.Click += (s, e) =>
            {
                SelectTile(tile);
            };
            btn.DoubleClick += (s, e) =>
            {
                if (_currentLayer == null) { EditTile(tile); return; }
                if (tile.IsAnimated)
                    OpenAnimationEditor(tile);      // 动画瓦片双击 = 编辑帧序列
                else
                    CreateNewAnimationTileFrom(tile); // 静态瓦片双击 = 基于该瓦片创建新的动画合成瓦片（不修改原静态）
            };
            // 右键先选中被点击的瓦片
            btn.MouseUp += (s, me) =>
            {
                if (me.Button == MouseButtons.Right)
                {
                    SelectTile(tile);
                }
            };
            _flow.Controls.Add(btn);
        }
        _flow.ResumeLayout();
    }

    private void UpdateInfo()
    {
        if (_selected == null)
        {
            _lblInfo.Text = "无选中瓦片";
        }
        else
        {
            string animInfo = _selected.IsAnimated
                ? "anim: " + _selected.Animation!.Frames.Count + "f / " + _selected.Animation.TotalDurationMs + "ms"
                : "type: " + _selected.TileType;
            string atlasInfo = _selected.IsAtlasBased
                ? ("\natlas: " + Path.GetFileName(_selected.AtlasSourcePath) + "  " + _selected.AtlasTileWidth + "x" + _selected.AtlasTileHeight + "px, spacing=" + _selected.AtlasSpacing + ", interval=" + _selected.AtlasIntervalMs + "ms")
                : "";
            _lblInfo.Text =
                "id: "   + _selected.Id   + "\n" +
                "name: " + _selected.Name + "\n" +
                "path: " + Path.GetFileName(_selected.TexturePath) + "\n" +
                animInfo +
                atlasInfo;
        }
        _infoPanel.PerformLayout();
        PerformLayout();
    }

    private void EditTile(EditorTile tile)
    {
        using var dlg = new TileEditDialog(tile);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            RebuildButtons();
            UpdateInfo();
            TilesChanged?.Invoke();
        }
    }

    private void OpenAnimationEditor(EditorTile tile)
    {
        if (_currentLayer == null)
        {
            MessageBox.Show(this, "请先创建或加载图层后再编辑动画。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var dlg = new TileAnimationEditorDialog(_currentLayer, tile);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            RebuildButtons();
            UpdateInfo();
            TilesChanged?.Invoke();
        }
    }

    private void ClearAnimation(EditorTile tile)
    {
        if (!tile.IsAnimated) { MessageBox.Show(this, "该瓦片没有动画定义。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        if (MessageBox.Show(this, "确定要清除该瓦片的动画定义并恢复为静态瓦片吗？", "确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        tile.Animation = null;
        tile.TileType = "StaticTile";
        RebuildButtons();
        UpdateInfo();
        TilesChanged?.Invoke();
    }

    private void OnImportClick(object? sender, EventArgs e)
    {
        using var ofd = new OpenFileDialog
        {
            Filter = "PNG 纹理|*.png|所有图片|*.png;*.jpg;*.bmp",
            Multiselect = true,
            Title = "选择瓦片纹理文件",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        foreach (var file in ofd.FileNames)
        {
            var tile = new EditorTile
            {
                Id = _nextId++,
                Name = Path.GetFileNameWithoutExtension(file),
                TileType = "StaticTile",
                TexturePath = Path.GetFullPath(file),
            };
            tile.EnsureThumbnailLoaded();
            _tiles.Add(tile);
        }
        RebuildButtons();
        TilesChanged?.Invoke();
    }

    /// <summary>导入图集：PNG 走 AtlasSlicer 网格切割；GIF 走 GifFrameExtractor 逐帧提取。统一生成 N 个静态帧瓦片 + 1 个 AnimatedTile 合成瓦片（IsAtlasBased=true）。</summary>
    private void OnImportAtlasClick(object? sender, EventArgs e)
    {
        if (_currentLayer == null)
        {
            MessageBox.Show(this, "请先创建/选择一个图层后再导入。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var dlg = new AtlasImportDialog();
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        string atlasPath = System.IO.Path.GetFullPath(dlg.AtlasPngPath);
        string baseName = System.IO.Path.GetFileNameWithoutExtension(atlasPath);
        string sliceDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(atlasPath) ?? "", "atlas_" + baseName + "_tiles");
        string prefix = baseName + "_tile";
        bool isGif = atlasPath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);

        // 1) 执行切割/提取
        List<AtlasSliceResult> slices;
        if (isGif)
        {
            slices = GifFrameExtractor.ExtractFrames(atlasPath, dlg.MaxTotalFrames, sliceDir, prefix);
        }
        else
        {
            slices = AtlasSlicer.Slice(atlasPath, dlg.TileWidth, dlg.TileHeight, dlg.Spacing, dlg.MaxWidth, dlg.MaxHeight, dlg.ForceCols, dlg.ForceRows, dlg.MaxTotalFrames, sliceDir, prefix);
        }
        if (slices.Count == 0)
        {
            MessageBox.Show(this, "提取后没有任何帧（可能参数错了？），请调整。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // 2) 每一切片 → 新 EditorTile（StaticTile）加入 layer.Tiles
        int idStart = _tiles.Count == 0 ? 1 : (_tiles.Max(t => t.Id) + 1);
        var firstId = idStart;
        var firstThumb = slices[0].Thumbnail;
        foreach (var s in slices)
        {
            var tile = new EditorTile
            {
                Id = idStart++,
                Name = prefix + "_" + s.Index.ToString("D4"),
                TileType = "StaticTile",
                TexturePath = s.SlicePngPath,
                Thumbnail = s.Thumbnail,
            };
            _tiles.Add(tile);
        }
        int lastId = idStart - 1;
        _nextId = idStart;

        // 3) 新增一个 AnimatedTile 合成瓦片（IsAtlasBased=true，带图集来源参数 + Animation=全部切片按帧时长播放）
        int animId = _nextId++;
        var animTile = new EditorTile
        {
            Id = animId,
            Name = baseName + "_atlas",
            TileType = "AnimatedTile",
            TexturePath = slices[0].SlicePngPath,
            Thumbnail = firstThumb != null ? (Bitmap)firstThumb.Clone() : null,
            IsAtlasBased = true,
            AtlasSourcePath = atlasPath,
            AtlasTileWidth = dlg.TileWidth,
            AtlasTileHeight = dlg.TileHeight,
            AtlasSpacing = dlg.Spacing,
            AtlasIntervalMs = dlg.IntervalMs,
            Animation = new EditorTileAnimation(),
        };
        for (int i = 0; i < slices.Count; i++)
            animTile.Animation.Frames.Add(new EditorTileAnimationFrame
            {
                TileId = firstId + i,
                // GIF：优先用文件内 delay；PNG：用对话框间隔。均兜底 [1, 600000]ms
                DurationMs = slices[i].DurationMs > 0 ? Math.Clamp(slices[i].DurationMs, 1, 600000) : Math.Clamp(dlg.IntervalMs, 1, 600000),
            });
        _tiles.Add(animTile);

        // 4) 选中合成瓦片，重建 UI
        _selected = animTile;
        RebuildButtons();
        UpdateInfo();
        SelectedTileChanged?.Invoke(_selected);
        TilesChanged?.Invoke();
        string kind = isGif ? "GIF 动画" : "图集";
        MessageBox.Show(this, "已导入" + kind + " " + baseName + "：\n・静态帧瓦片：id " + firstId + " ~ " + lastId + "（共 " + slices.Count + " 张）\n・动画合成瓦片：id " + animId + "（" + baseName + "_atlas，可直接用来绘制）",
            "导入完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}

/// <summary>Dark 主题下拉菜单渲染（避免 ToolStripMenuItem 默认浅白色底）。</summary>
internal sealed class PaletteDarkMenuRenderer : ToolStripProfessionalRenderer
{
    public PaletteDarkMenuRenderer() : base(new PaletteDarkColorTable()) { }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Selected ? Color.White : Color.FromArgb(240, 240, 240);
        base.OnRenderItemText(e);
    }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (e.Item.Selected)
        {
            using var br = new SolidBrush(Color.FromArgb(0, 122, 204));
            e.Graphics.FillRectangle(br, new Rectangle(Point.Empty, e.Item.Size));
        }
    }
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var br = new SolidBrush(Color.FromArgb(37, 37, 38));
        e.Graphics.FillRectangle(br, e.AffectedBounds);
    }
}

internal sealed class PaletteDarkColorTable : ProfessionalColorTable
{
    public override Color MenuItemSelected => Color.FromArgb(0, 122, 204);
    public override Color MenuBorder => Color.FromArgb(60, 60, 64);
    public override Color SeparatorDark => Color.FromArgb(60, 60, 64);
    public override Color SeparatorLight => Color.FromArgb(60, 60, 64);
    public override Color ImageMarginGradientBegin => Color.FromArgb(37, 37, 38);
    public override Color ImageMarginGradientMiddle => Color.FromArgb(37, 37, 38);
    public override Color ImageMarginGradientEnd => Color.FromArgb(37, 37, 38);
    public override Color ToolStripDropDownBackground => Color.FromArgb(37, 37, 38);
}

/// <summary>调色板中的瓦片缩略图按钮：自定义 Paint 绘制缩略图 + 选中边框 + id 编号 + 动画角标。</summary>
internal sealed class TileButton : Control
{
    public EditorTile Tile { get; }
    public bool IsSelected { get; set; }

    public TileButton(EditorTile tile)
    {
        Tile = tile;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(50, 50, 50);
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = ClientRectangle;
        rect.Inflate(-1, -1);

        using var bg = new SolidBrush(BackColor);
        g.FillRectangle(bg, rect);

        if (Tile.Thumbnail != null)
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(Tile.Thumbnail, rect);
        }
        else
        {
            using var redPen = new Pen(Color.DarkRed, 2f);
            g.DrawLine(redPen, rect.Left, rect.Top, rect.Right, rect.Bottom);
            g.DrawLine(redPen, rect.Right, rect.Top, rect.Left, rect.Bottom);
        }

        if (IsSelected)
        {
            using var pen = new Pen(Color.Gold, 2f);
            g.DrawRectangle(pen, rect.Left, rect.Top, rect.Width - 1, rect.Height - 1);
        }
        else
        {
            using var pen = new Pen(Color.FromArgb(80, 80, 80), 1f);
            g.DrawRectangle(pen, rect.Left, rect.Top, rect.Width - 1, rect.Height - 1);
        }

        using var font = new Font("Consolas", 7F);
        using var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Far };
        using var txtBg = new SolidBrush(Color.FromArgb(180, 0, 0, 0));
        using var txtFg = new SolidBrush(Color.White);
        var txtRect = new Rectangle(rect.Right - 22, rect.Bottom - 12, 22, 12);
        g.FillRectangle(txtBg, txtRect);
        g.DrawString(Tile.Id.ToString(), font, txtFg, txtRect, sf);

        // 动画角标：左上角橙黄色 ▶ play 三角 + 背景
        if (Tile.IsAnimated)
        {
            var badgeRect = new Rectangle(rect.Left + 2, rect.Top + 2, 14, 12);
            using var badgeBg = new SolidBrush(Color.FromArgb(240, 160, 30));
            g.FillRoundedRectangle(badgeBg, badgeRect, 2);
            using var playBrush = new SolidBrush(Color.White);
            var play = new PointF[]
            {
                new PointF(badgeRect.X + 3.5f, badgeRect.Y + 2.5f),
                new PointF(badgeRect.X + 3.5f, badgeRect.Y + badgeRect.Height - 2.5f),
                new PointF(badgeRect.X + badgeRect.Width - 3, badgeRect.Y + badgeRect.Height / 2f),
            };
            g.FillPolygon(playBrush, play);
        }
        // 图集角标：右上角淡紫色 + 小 ▦（3x3 栅格）
        if (Tile.IsAtlasBased)
        {
            var badgeRect = new Rectangle(rect.Right - 16, rect.Top + 2, 14, 12);
            using var badgeBg = new SolidBrush(Color.FromArgb(163, 73, 164));
            g.FillRoundedRectangle(badgeBg, badgeRect, 2);
            using var gridPen = new Pen(Color.White, 0.8f);
            // 九宫格轮廓：外框 + 一横 + 一竖
            g.DrawRectangle(gridPen, badgeRect.X + 2, badgeRect.Y + 2, badgeRect.Width - 4, badgeRect.Height - 4);
            int midX = badgeRect.X + badgeRect.Width / 2;
            int midY = badgeRect.Y + badgeRect.Height / 2;
            g.DrawLine(gridPen, midX, badgeRect.Y + 2, midX, badgeRect.Bottom - 2);
            g.DrawLine(gridPen, badgeRect.X + 2, midY, badgeRect.Right - 2, midY);
        }
    }
}

/// <summary>Graphics 辅助：圆角矩形填充。</summary>
internal static class TilePaletteGraphicsExtensions
{
    public static void FillRoundedRectangle(this Graphics g, Brush brush, Rectangle rect, int radius)
    {
        using var gp = new GraphicsPath();
        gp.AddRoundedRect(rect, radius);
        g.FillPath(brush, gp);
    }
    private static void AddRoundedRect(this GraphicsPath gp, Rectangle r, int radius)
    {
        int d = radius * 2;
        gp.AddArc(r.X, r.Y, d, d, 180, 90);
        gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        gp.CloseFigure();
    }
}

/// <summary>瓦片编辑对话框（修改 id / 名称 / 纹理路径）。</summary>
internal sealed class TileEditDialog : Form
{
    public TileEditDialog(EditorTile tile)
    {
        Text = "编辑瓦片";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(560, 180);
        Font = new Font("Microsoft YaHei UI", 9F);

        const int leftMargin = 16;
        const int rowStep    = 36;
        const int lblInputGap = 8;

        // —— 行 1：ID ——
        const int row1Y = 16;
        var lblId = new Label { Text = "ID:", AutoSize = true, Left = leftMargin, Top = row1Y, ForeColor = Color.Black };
        var numId = new NumericUpDown
        {
            Left = leftMargin + 70, Top = row1Y - 3, Width = 100,
            Minimum = 1, Maximum = int.MaxValue, Value = tile.Id,
        };

        // —— 行 2：名称 ——
        int row2Y = row1Y + rowStep;
        var lblName = new Label { Text = "名称:", AutoSize = true, Left = leftMargin, Top = row2Y, ForeColor = Color.Black };
        var txtName = new TextBox
        {
            Left = leftMargin + 70, Top = row2Y - 3, Width = 460, Text = tile.Name,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
        };

        // —— 行 3：纹理路径 + 浏览 ——
        int row3Y = row2Y + rowStep;
        var lblPath = new Label { Text = "路径:", AutoSize = true, Left = leftMargin, Top = row3Y, ForeColor = Color.Black };
        var txtPath = new TextBox
        {
            Left = leftMargin + 70, Top = row3Y - 3, Width = 380, Text = tile.TexturePath,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
        };
        var btnBrowse = new Button
        {
            Text = "浏览...", Left = leftMargin + 70 + 380 + lblInputGap, Top = row3Y - 4, Width = 70, Height = 30,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };

        // —— 行 4：底部按钮（锚定 Bottom|Right，自动贴底） ——
        var btnOk     = new Button { Text = "确定", DialogResult = DialogResult.OK,     Width = 80, Height = 30, Anchor = AnchorStyles.Bottom | AnchorStyles.Right, Location = new Point(ClientSize.Width - 16 - 80 - 8 - 80, ClientSize.Height - 16 - 30) };
        var btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Width = 80, Height = 30, Anchor = AnchorStyles.Bottom | AnchorStyles.Right, Location = new Point(ClientSize.Width - 16 - 80,             ClientSize.Height - 16 - 30) };

        btnBrowse.Click += (s, e) =>
        {
            using var ofd = new OpenFileDialog { Filter = "PNG|*.png|所有图片|*.png;*.jpg;*.bmp" };
            if (ofd.ShowDialog() == DialogResult.OK)
                txtPath.Text = Path.GetFullPath(ofd.FileName);
        };
        btnOk.Click += (s, e) =>
        {
            tile.Id = (int)numId.Value;
            tile.Name = txtName.Text;
            tile.TexturePath = txtPath.Text;
            tile.DisposeThumbnail();
            tile.EnsureThumbnailLoaded();
        };

        Controls.AddRange(new Control[] { lblId, numId, lblName, txtName, lblPath, txtPath, btnBrowse, btnOk, btnCancel });
        AcceptButton = btnOk;
        CancelButton = btnCancel;
    }
}