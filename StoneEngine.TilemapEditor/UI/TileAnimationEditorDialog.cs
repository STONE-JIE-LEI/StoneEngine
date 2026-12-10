using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using StoneEngine.Components;
using StoneEngine.TilemapEditor.Models;

namespace StoneEngine.TilemapEditor.UI;

/// <summary>
///  动画编辑对话框：为某个"主控瓦片"配置帧序列（目标瓦片 + 持续毫秒），并支持实时预览。
///  使用方式：传入当前层（找可用帧瓦片候选集合）以及当前瓦片 EditorTile；
///  点「确定」把 Frames/Animation 写回原瓦片并自动将 TileType 标记为 AnimatedTile。
/// </summary>
public sealed class TileAnimationEditorDialog : Form
{
    private readonly EditorLayer _layer;
    private readonly EditorTile _masterTile;
    private readonly EditorTileAnimation _editing;    // 工作副本（点取消不回写）

    private readonly PictureBox _masterThumb = new() { SizeMode = PictureBoxSizeMode.Zoom, Size = new(80, 80), BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(45, 45, 48), Location = new(10, 10) };
    private readonly Label _masterInfo = new() { AutoSize = true, ForeColor = Color.White, Location = new(100, 14), Font = new Font("Microsoft YaHei UI", 9, FontStyle.Bold), MaximumSize = new Size(500, 0) };
    private readonly DataGridView _grid = new() { Location = new(10, 100), Size = new(580, 260), BackgroundColor = Color.FromArgb(37, 37, 38), ForeColor = Color.White, GridColor = Color.FromArgb(60, 60, 64), BorderStyle = BorderStyle.FixedSingle, RowHeadersVisible = false, AllowUserToAddRows = false, AllowUserToResizeRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
    private readonly Button _btnAdd = new() { Text = "添加帧", Size = new(96, 30), BackColor = Color.FromArgb(62, 62, 66), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Location = new(10, 370) };
    private readonly Button _btnUp  = new() { Text = "升序", Size = new(80, 30), BackColor = Color.FromArgb(62, 62, 66), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Location = new(116, 370) };
    private readonly Button _btnDown = new() { Text = "降序", Size = new(80, 30), BackColor = Color.FromArgb(62, 62, 66), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Location = new(206, 370) };
    private readonly Button _btnDel = new() { Text = "删除帧", Size = new(96, 30), BackColor = Color.FromArgb(120, 40, 40), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Location = new(296, 370) };
    private readonly Button _btnReset = new() { Text = "重置为默认间隔", Size = new(200, 30), BackColor = Color.FromArgb(62, 62, 66), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Location = new(402, 370) };

    private readonly PictureBox _preview = new() { SizeMode = PictureBoxSizeMode.Zoom, Size = new(200, 200), BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(45, 45, 48), Location = new(610, 100) };
    private readonly Label _previewLabel = new() { AutoSize = false, Size = new Size(200, 25), Text = "预览", ForeColor = Color.White, Location = new(610, 61), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Label _previewInfo  = new() { AutoSize = false, Size = new Size(250, 25), ForeColor = Color.LightGray, Location = new(610, 304), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };

    private readonly Button _btnOk = new() { Text = "确定", Size = new(100, 34), BackColor = Color.FromArgb(0, 122, 204), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.OK, Anchor = AnchorStyles.Bottom | AnchorStyles.Right, Location = new(630, 410) };
    private readonly Button _btnCancel = new() { Text = "取消", Size = new(100, 34), BackColor = Color.FromArgb(62, 62, 66), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Bottom | AnchorStyles.Right, Location = new(740, 410) };

    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly Stopwatch _previewStopwatch = new();
    private long _previewLastTickTs;
    private long _previewElapsedMs;      // 预览时间轴：Stopwatch 校准真 ms 累加（与引擎/gameTime 同口径）
    private int _previewFrameIdx;        // 当前算出的帧索引（保留供 ApplyPreviewFrame 显示信息用）

    public TileAnimationEditorDialog(EditorLayer layer, EditorTile master)
    {
        _layer = layer ?? throw new ArgumentNullException(nameof(layer));
        _masterTile = master ?? throw new ArgumentNullException(nameof(master));
        _editing = master.Animation?.Clone() ?? new EditorTileAnimation();
        if (_editing.Frames.Count == 0)
            _editing.Frames.Add(new EditorTileAnimationFrame { TileId = master.Id, DurationMs = 200 });

        Text = "动画编辑: " + master.Name + " (id=" + master.Id + ")";
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft YaHei UI", 9f);
        ClientSize = new Size(860, 460);
        BackColor = Color.FromArgb(30, 30, 30);
        ForeColor = Color.White;
        MinimizeBox = false; MaximizeBox = false; ShowIcon = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AcceptButton = _btnOk; CancelButton = _btnCancel;

        BuildUi();
        BindGrid();
        RefreshPreviewInfo();
        StartPreviewIfAny();
        _btnOk.Click += (_, _) => ApplyChanges();
    }

    private void BuildUi()
    {
        if (_masterTile.Thumbnail != null) _masterThumb.Image = (Bitmap)_masterTile.Thumbnail.Clone();
        _masterInfo.Text = "首帧: " + _masterTile.Name + " (id=" + _masterTile.Id + ")\r\n当前层级瓦片总数: " + _layer.Tiles.Count;
        Controls.Add(_masterThumb);
        Controls.Add(_masterInfo);

        _grid.Columns.Add(new DataGridViewImageColumn { Name = "ColThumb", HeaderText = $"当前帧", Width = 90, ImageLayout = DataGridViewImageCellLayout.Zoom });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColTile", HeaderText = "目标瓦片 (名称 / ID)", FillWeight = 55, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColDur",  HeaderText = "持续时长 (ms)", FillWeight = 25 });
        _grid.DefaultCellStyle.BackColor = Color.FromArgb(45,45,48);
        _grid.DefaultCellStyle.ForeColor = Color.White;
        _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(0,122,204);
        _grid.CellValueChanged += Grid_CellValueChanged;
        _grid.CellClick += Grid_CellClick;
        _grid.CellDoubleClick += Grid_CellDoubleClick;
        Controls.Add(_grid);

        foreach (var b in new[] { _btnAdd, _btnUp, _btnDown, _btnDel, _btnReset }) { b.FlatAppearance.BorderSize = 0; Controls.Add(b); }
        _btnAdd.Click += (_, _) => AddNewFrame();
        _btnUp.Click += (_, _) => MoveSelection(-1);
        _btnDown.Click += (_, _) => MoveSelection(+1);
        _btnDel.Click += (_, _) => DeleteSelected();
        _btnReset.Click += (_, _) => ResetDuration200();

        Controls.Add(_previewLabel);
        Controls.Add(_preview);
        Controls.Add(_previewInfo);
        Controls.Add(_btnOk);
        Controls.Add(_btnCancel);

        FormClosing += (_, _) => { _timer.Stop(); _timer.Dispose(); };
    }

    private void BindGrid()
    {
        _grid.Rows.Clear();
        foreach (var f in _editing.Frames)
        {
            var tile = FindTileById(f.TileId);
            object? name = tile == null ? "MISSING id=" + f.TileId : tile.Name + " (id=" + tile.Id + ")";
            _grid.Rows.Add(tile?.Thumbnail, name, f.DurationMs);
        }
        _grid.ClearSelection();
    }

    private EditorTile? FindTileById(int id)
    {
        foreach (var t in _layer.Tiles)
            if (t.Id == id) return t;
        return null;
    }

    private void AddNewFrame()
    {
        using var picker = new TilePickerDialog(_layer, "选择瓦片帧", _masterTile.Id);
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        var sel = picker.SelectedTile!;
        int dur = _editing.Frames.Count > 0 ? _editing.Frames[^1].DurationMs : 200;
        _editing.Frames.Add(new EditorTileAnimationFrame { TileId = sel.Id, DurationMs = dur });
        BindGrid(); RefreshPreviewInfo(); StartPreviewIfAny();
    }

    private void DeleteSelected()
    {
        int idx = _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Index : -1;
        if (idx < 0) { MessageBox.Show("请先选择至少一行", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        if (_editing.Frames.Count <= 1) { MessageBox.Show("至少需要1帧", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        _editing.Frames.RemoveAt(idx);
        BindGrid(); RefreshPreviewInfo();
    }

    private void MoveSelection(int delta)
    {
        int idx = _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Index : -1;
        int newIdx = idx + delta;
        if (idx < 0 || newIdx < 0 || newIdx >= _editing.Frames.Count) return;
        (_editing.Frames[idx], _editing.Frames[newIdx]) = (_editing.Frames[newIdx], _editing.Frames[idx]);
        BindGrid();
        _grid.Rows[newIdx].Selected = true;
        RefreshPreviewInfo();
    }

    private void ResetDuration200()
    {
        if (MessageBox.Show("确认要将所有帧设置为200ms？", "确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        foreach (var f in _editing.Frames) f.DurationMs = 200;
        BindGrid(); RefreshPreviewInfo();
    }

    private void Grid_CellValueChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0) return;
        if (_grid.Columns[e.ColumnIndex].Name == "ColDur")
        {
            var raw = _grid[e.ColumnIndex, e.RowIndex].Value?.ToString();
            if (int.TryParse(raw, out int v))
            {
                int dur = Math.Clamp(v, 1, 60000);
                _editing.Frames[e.RowIndex].DurationMs = dur;
                if (dur.ToString() != raw) _grid[e.ColumnIndex, e.RowIndex].Value = dur;
                RefreshPreviewInfo();
            }
            else
            {
                _grid[e.ColumnIndex, e.RowIndex].Value = _editing.Frames[e.RowIndex].DurationMs;
            }
        }
    }

    private void Grid_CellClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0) return;
        // 单击选中；双击换帧走 CellDoubleClick
    }

    private void Grid_CellDoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0) return;
        if (_grid.Columns[e.ColumnIndex].Name == "ColTile")
        {
            using var picker = new TilePickerDialog(_layer, "更改目标帧", _editing.Frames[e.RowIndex].TileId);
            if (picker.ShowDialog(this) == DialogResult.OK)
            {
                _editing.Frames[e.RowIndex].TileId = picker.SelectedTile!.Id;
                BindGrid(); RefreshPreviewInfo(); StartPreviewIfAny();
            }
        }
    }

    private void StartPreviewIfAny()
    {
        _timer.Stop();
        _timer.Tick -= PreviewTick;
        if (_editing.Frames.Count == 0) { _preview.Image = null; return; }
        _previewElapsedMs = 0;
        _previewStopwatch.Reset();
        _previewStopwatch.Start();                 // 启动真·时钟（对齐引擎 gameTime 实际流逝速度）
        _previewLastTickTs = _previewStopwatch.ElapsedMilliseconds;
        _timer.Interval = 16;                       // 每 16ms 触发一次刷新（视觉刷新频率；不用于时间累加）
        _timer.Tick += PreviewTick;
        ResolveAndApplyFrame();                     // 先应用一次首帧
        _timer.Start();
    }

    private void PreviewTick(object? sender, EventArgs e)
    {
        long now = _previewStopwatch.ElapsedMilliseconds;
        long delta = now - _previewLastTickTs;
        _previewLastTickTs = now;
        if (delta <= 0) return;
        if (delta > 250) delta = 250;         // 卡顿/断点保护：单次不跳 250ms 以上
        _previewElapsedMs += delta;
        ResolveAndApplyFrame();
    }

    /// <summary>按连续时间轴计算当前应该显示哪一帧，并应用到预览框。算法与 TileCanvasControl.ResolveAnimatedTile 完全一致。</summary>
    private void ResolveAndApplyFrame()
    {
        if (_editing.Frames.Count == 0) { _previewFrameIdx = 0; _preview.Image = null; return; }
        int totalDur = 0;
        foreach (var f in _editing.Frames) totalDur += Math.Max(1, f.DurationMs);
        if (totalDur <= 0) totalDur = 1;
        int t = (int)(_previewElapsedMs % totalDur);
        int acc = 0, idx = 0;
        for (int i = 0; i < _editing.Frames.Count; i++)
        {
            acc += Math.Max(1, _editing.Frames[i].DurationMs);
            if (t < acc) { idx = i; break; }
        }
        _previewFrameIdx = idx;
        ApplyPreviewFrame();
    }

    private void ApplyPreviewFrame()
    {
        var tile = FindTileById(_editing.Frames[_previewFrameIdx].TileId);
        _preview.Image?.Dispose();
        _preview.Image = tile?.Thumbnail != null ? (Bitmap)tile.Thumbnail.Clone() : null;
        _previewInfo.Text = (_previewFrameIdx + 1) + "/" + _editing.Frames.Count + "  id=" + _editing.Frames[_previewFrameIdx].TileId + " 间隔：" + _editing.Frames[_previewFrameIdx].DurationMs + "ms";
    }

    private void RefreshPreviewInfo()
    {
        int total = 0;
        foreach (var f in _editing.Frames) total += Math.Max(1, f.DurationMs);
        _previewLabel.Text = "预览: 一共 " + _editing.Frames.Count + " / " + total + "ms";
    }

    private void ApplyChanges()
    {
        // 新设计：动画合成瓦片是独立条目（与静态瓦片分离）。
        // 任何时候确认 → 直接写入 Animation + 标记 AnimatedTile。用户想要"移除动画"请用调色板右键菜单的"清除动画/删除合成瓦片"。
        _masterTile.Animation = _editing.Clone();
        _masterTile.TileType = "AnimatedTile";
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _masterThumb.Image?.Dispose();
            _preview.Image?.Dispose();
        }
    }
}

/// <summary>
///  简易帧瓦片选择器：显示当前层所有瓦片缩略图，点击后选一个。
/// </summary>
internal sealed class TilePickerDialog : Form
{
    public EditorTile? SelectedTile { get; private set; }
    private readonly FlowLayoutPanel _flow;

    public TilePickerDialog(EditorLayer layer, string title, int preselectId)
    {
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft YaHei UI", 9f);
        ClientSize = new Size(680, 520);
        BackColor = Color.FromArgb(30, 30, 30);
        MinimizeBox = false; MaximizeBox = false; ShowIcon = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;

        var lbl = new Label { Text = "为当前帧选择一个瓦片（点击卡片）:", AutoSize = true, ForeColor = Color.White, Location = new(10, 10) };
        Controls.Add(lbl);

        _flow = new FlowLayoutPanel
        {
            Location = new(10, 36), Size = new Size(660, 430),
            BackColor = Color.FromArgb(37, 37, 38), AutoScroll = true,
            WrapContents = true, FlowDirection = FlowDirection.LeftToRight,
            BorderStyle = BorderStyle.FixedSingle,
        };
        Controls.Add(_flow);

        var btnCancel = new Button { Text = "取消", Size = new(88, 30), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(62,62,66), ForeColor = Color.White, Location = new(582, 478), DialogResult = DialogResult.Cancel };
        btnCancel.FlatAppearance.BorderSize = 0;
        Controls.Add(btnCancel);
        CancelButton = btnCancel;

        const int TileSize = 72;
        foreach (var t in layer.Tiles)
        {
            var card = new Panel
            {
                Size = new Size(TileSize + 6, TileSize + 18),
                BackColor = t.Id == preselectId ? Color.FromArgb(0, 122, 204) : Color.FromArgb(45, 45, 48),
                Margin = new Padding(3),
            };
            var pic = new PictureBox
            {
                SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(TileSize, TileSize),
                Location = new Point(3, 3),
                Image = t.Thumbnail,
                BackColor = Color.FromArgb(45, 45, 48),
                Tag = t,
            };
            var name = new Label
            {
                AutoSize = false, Size = new Size(TileSize + 2, 14),
                Location = new Point(3, TileSize + 5),
                Text = "id=" + t.Id + " " + t.Name, ForeColor = Color.White,
                TextAlign = ContentAlignment.MiddleCenter,
                Tag = t,
            };
            pic.Click += (_, _) => { SelectedTile = t; DialogResult = DialogResult.OK; };
            name.Click += (_, _) => { SelectedTile = t; DialogResult = DialogResult.OK; };
            card.Controls.Add(pic);
            card.Controls.Add(name);
            _flow.Controls.Add(card);
        }
    }
}