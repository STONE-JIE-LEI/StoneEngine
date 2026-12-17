using System.Drawing;
using System.Text;
using System.Windows.Forms;
using StoneEngine.Tilemap;
using StoneEngine.TilemapEditor.Models;

namespace StoneEngine.TilemapEditor.UI;

/// <summary>
///  右侧图层列表面板：
///    · 增删图层（底部按钮 + 右键菜单）
///    · 拖拽 ListBox 项目调整顺序（释放后 Depth 同步按 0..N 重编号）
///    · 右键菜单：新建图层、删除、锁定/解锁、置顶、置底
///    · 项左侧可见性图标 + 锁定图标（owner-draw 绘制）
/// </summary>
public sealed class LayerListPanel : UserControl
{
    private readonly ListBox _list;
    private readonly Button _btnAdd;
    private readonly Button _btnDel;
    private readonly Button _btnUp;
    private readonly Button _btnDown;
    private readonly ContextMenuStrip _ctx;

    private List<EditorLayer> _layers = new();
    private EditorLayer? _active;

    public event Action<EditorLayer?>? ActiveLayerChanged;
    public event Action? LayersChanged;

    public LayerListPanel()
    {
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(45, 45, 48);

        // —— ListBox（OwnerDrawVariable → 图标+名+lock 绘制；支持拖拽）
        _list = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(30, 30, 30),
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 9F),
            BorderStyle = BorderStyle.None,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 26,
            AllowDrop = true,      // 允许作为拖拽目标
        };
        _list.MouseDoubleClick += (s, e) =>
        {
            int idx = _list.IndexFromPoint(e.Location);
            if (idx >= 0 && idx < _layers.Count)
            {
                _active = _layers[idx];
                RenameActive();
            }
        };
        _list.SelectedIndexChanged += (s, e) =>
        {
            _active = _list.SelectedIndex >= 0 && _list.SelectedIndex < _layers.Count
                ? _layers[_list.SelectedIndex]
                : null;
            // 强制整表重绘，让上一个选中项立刻变灰、当前选中项立刻变蓝（避免等到鼠标移入才刷新）
            _list.Invalidate();
            ActiveLayerChanged?.Invoke(_active);
            _list.Invalidate();  // 立即重绘整表，避免选中色等到下一次焦点/鼠标事件才刷新
            UpdateCtxEnabled();
        };
        _list.DrawItem += OnDrawItem;
        _list.MouseDown  += OnListMouseDown;   // 右键 / 拖拽起点
        _list.MouseMove  += OnListMouseMove;   // DoDragDrop 触发
        _list.DragEnter  += OnListDragEnter;   // 接受 Move 类型
        _list.DragOver   += OnListDragOver;    // 实时绘制插入位置提示
        _list.DragDrop   += OnListDragDrop;    // 完成重排
        _list.MouseUp    += OnListMouseUp;     // 点击可见/锁定图标

        // —— 底部按钮条
        var bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 36, BackColor = Color.FromArgb(37, 37, 38) };
        void ApplyBtnStyle(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.ForeColor = Color.White;
            b.BackColor = Color.FromArgb(0, 122, 204);
            b.FlatAppearance.BorderSize = 0;
            b.Font = new Font("Microsoft YaHei UI", 9F);
            b.Margin = new Padding(1);
        }
        _btnAdd  = new Button { Text = "+",  Dock = DockStyle.Left, Width = 36 };
        _btnDel  = new Button { Text = "-",  Dock = DockStyle.Left, Width = 36 };
        _btnUp   = new Button { Text = "▲", Dock = DockStyle.Right, Width = 36 };
        _btnDown = new Button { Text = "▼", Dock = DockStyle.Right, Width = 36 };
        ApplyBtnStyle(_btnAdd); ApplyBtnStyle(_btnDel); ApplyBtnStyle(_btnUp); ApplyBtnStyle(_btnDown);

        _btnAdd.Click  += (s, e) => AddLayer();
        _btnDel.Click  += (s, e) => DeleteActive();
        _btnUp.Click   += (s, e) => MoveUp(_active);
        _btnDown.Click += (s, e) => MoveDown(_active);

        bottomBar.Controls.Add(_btnUp);
        bottomBar.Controls.Add(_btnDown);
        bottomBar.Controls.Add(_btnAdd);
        bottomBar.Controls.Add(_btnDel);

        // —— 右键菜单
        _ctx = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new DarkColorTable()),
            BackColor = Color.FromArgb(37, 37, 38),
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 9F),
        };
        var miNew      = new ToolStripMenuItem("新建图层",   null, (s, e) => AddLayer());
        var miRename   = new ToolStripMenuItem("重命名图层", null, (s, e) => RenameActive());
        var miVisible  = new ToolStripMenuItem("可见/隐藏",  null, (s, e) => ToggleVisible());
        var miOffset   = new ToolStripMenuItem("偏移 (Offset)…", null, (s, e) => EditOffset());
        var miMask     = new ToolStripMenuItem("图层掩码…", null, (s, e) => EditMask());
        var miUserTag  = new ToolStripMenuItem("自定义标签 (UserTag)…", null, (s, e) => EditUserTag());
        var miDelete   = new ToolStripMenuItem("删除图层",   null, (s, e) => DeleteActive());
        var miLock     = new ToolStripMenuItem("锁定/解锁",  null, (s, e) => ToggleLock());
        var miTop      = new ToolStripMenuItem("置顶",       null, (s, e) => MoveToTop(_active));
        var miBottom   = new ToolStripMenuItem("置底",       null, (s, e) => MoveToBottom(_active));
        miNew.Name = "ctxNew";
        miRename.Name = "ctxRename";
        miVisible.Name = "ctxVisible";
        miOffset.Name = "ctxOffset";
        miMask.Name = "ctxMask";
        miUserTag.Name = "ctxUserTag";
        miDelete.Name = "ctxDelete";
        miLock.Name = "ctxLock";
        miTop.Name = "ctxTop";
        miBottom.Name = "ctxBottom";
        _ctx.Items.Add(miNew);
        _ctx.Items.Add(miRename);
        _ctx.Items.Add(miVisible);
        _ctx.Items.Add(miOffset);
        _ctx.Items.Add(miMask);
        _ctx.Items.Add(miUserTag);
        _ctx.Items.Add(new ToolStripSeparator());
        _ctx.Items.Add(miDelete);
        _ctx.Items.Add(miLock);
        _ctx.Items.Add(new ToolStripSeparator());
        _ctx.Items.Add(miTop);
        _ctx.Items.Add(miBottom);

        _list.ContextMenuStrip = _ctx;
        _ctx.Opening += (s, e) => UpdateCtxEnabled();

        Controls.Add(_list);
        Controls.Add(bottomBar);
    }

    public void SetLayers(List<EditorLayer> layers)
    {
        _layers = layers;
        _active = layers.FirstOrDefault();
        RebuildList();
    }

    public EditorLayer? ActiveLayer => _active;

    public void SetActive(EditorLayer? layer)
    {
        _active = layer;
        int idx = layer != null ? _layers.IndexOf(layer) : -1;
        if (idx >= 0 && _list.SelectedIndex != idx)
            _list.SelectedIndex = idx;
        _list.Invalidate();
    }

    // ——————————————————————————————————
    // 图层操作（内部同时保持 depth 顺序化）
    // ——————————————————————————————————

    private void AddLayer()
    {
        int nextDepth = _layers.Count == 0 ? 0 : _layers.Max(l => l.Depth) + 1;
        var layer = new EditorLayer
        {
            Name = "Tile Layer" + (_layers.Count + 1),
            Depth = nextDepth,
            Origin = "(0,0)",
            GridWidth = 16,
            GridHeight = 16,
            Grid = new EditorTileGrid(12, 12),
        };
        _layers.Add(layer);
        RebuildList();
        _active = layer;
        _list.SelectedIndex = _layers.IndexOf(layer);
        RenumberDepth();
        LayersChanged?.Invoke();
        ActiveLayerChanged?.Invoke(_active);
    }

    private void DeleteActive()
    {
        if (_active == null) return;
        if (_layers.Count <= 1)
        {
            MessageBox.Show(this, "至少保留一个图层", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (MessageBox.Show(this, $"删除图层「{_active.Name}」？所有瓦片数据将丢失。", "确认删除",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;

        int idx = _layers.IndexOf(_active);
        _layers.Remove(_active);
        _active = _layers[Math.Min(idx, _layers.Count - 1)];
        RebuildList();
        RenumberDepth();
        LayersChanged?.Invoke();
        ActiveLayerChanged?.Invoke(_active);
    }

    private void ToggleLock()
    {
        if (_active == null) return;
        _active.Locked = !_active.Locked;
        _list.Invalidate();
        LayersChanged?.Invoke();
    }

    private void ToggleVisible()
    {
        if (_active == null) return;
        _active.Visible = !_active.Visible;
        _list.Invalidate();
        LayersChanged?.Invoke();
    }

    /// <summary>打开图层中心偏移编辑对话框（OffsetX / OffsetY 浮点）。确认后写回 <see cref="EditorLayer.Origin"/> 字符串。</summary>
    private void EditOffset()
    {
        if (_active == null) return;
        using var dlg = new OffsetEditDialog(_active.OffsetX, _active.OffsetY, _active.OffsetUnit, _active.GridWidth, _active.GridHeight);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _active.OffsetUnit = dlg.Unit;
            _active.OffsetX = dlg.OffsetX;
            _active.OffsetY = dlg.OffsetY;
            _list.Invalidate();
            LayersChanged?.Invoke();
        }
    }

    /// <summary>打开图层掩码编辑对话框（勾选位标志）。确认后仅修改 <see cref="EditorLayer.Mask"/>，不影响 UserTag。</summary>
    private void EditMask()
    {
        if (_active == null) return;
        using var dlg = new LayerMaskDialog(_active.Mask);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _active.Mask = dlg.Result;   // 仅修改掩码，UserTag 保持不变
            _list.Invalidate();
            LayersChanged?.Invoke();
        }
    }

    /// <summary>打开用户自定义字符串标签 (UserTag) 编辑对话框。确认后仅修改 <see cref="EditorLayer.Tag"/>，不影响掩码。</summary>
    private void EditUserTag()
    {
        if (_active == null) return;
        using var dlg = new UserTagDialog(_active.Tag ?? "");
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _active.Tag = (dlg.Result ?? "").Trim();   // 仅修改 UserTag，掩码保持不变
            _list.Invalidate();
            LayersChanged?.Invoke();
        }
    }

    private void RenameActive()
    {
        if (_active == null) return;
        using var dlg = new RenameDialog(_active.Name);
        if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.ResultName))
        {
            _active.Name = dlg.ResultName.Trim();
            RebuildList();
            if (_active != null) _list.SelectedIndex = _layers.IndexOf(_active);
            LayersChanged?.Invoke();
        }
    }

    private void MoveUp(EditorLayer? layer)
    {
        if (layer == null) return;
        int idx = _layers.IndexOf(layer);
        if (idx <= 0) return;
        _layers.RemoveAt(idx);
        _layers.Insert(idx - 1, layer);
        RebuildList();
        _list.SelectedIndex = idx - 1;
        RenumberDepth();
        LayersChanged?.Invoke();
    }

    private void MoveDown(EditorLayer? layer)
    {
        if (layer == null) return;
        int idx = _layers.IndexOf(layer);
        if (idx < 0 || idx >= _layers.Count - 1) return;
        _layers.RemoveAt(idx);
        _layers.Insert(idx + 1, layer);
        RebuildList();
        _list.SelectedIndex = idx + 1;
        RenumberDepth();
        LayersChanged?.Invoke();
    }

    private void MoveToTop(EditorLayer? layer)
    {
        if (layer == null) return;
        int idx = _layers.IndexOf(layer);
        if (idx <= 0) return;
        _layers.RemoveAt(idx);
        _layers.Insert(0, layer);
        RebuildList();
        _list.SelectedIndex = 0;
        RenumberDepth();
        LayersChanged?.Invoke();
    }

    private void MoveToBottom(EditorLayer? layer)
    {
        if (layer == null) return;
        int idx = _layers.IndexOf(layer);
        if (idx < 0 || idx >= _layers.Count - 1) return;
        _layers.RemoveAt(idx);
        _layers.Add(layer);
        RebuildList();
        _list.SelectedIndex = _layers.Count - 1;
        RenumberDepth();
        LayersChanged?.Invoke();
    }

    /// <summary>任何顺序变化后，统一把 depth 重设为 0,1,2,...（保证导出顺序= UI 顺序）</summary>
    private void RenumberDepth()
    {
        for (int i = 0; i < _layers.Count; i++)
            _layers[i].Depth = i;
    }

    private void RebuildList()
    {
        _list.SuspendLayout();
        _list.Items.Clear();
        foreach (var l in _layers) _list.Items.Add(l);
        if (_active != null && _layers.Contains(_active))
            _list.SelectedIndex = _layers.IndexOf(_active);
        else if (_layers.Count > 0)
            _list.SelectedIndex = 0;
        _list.ResumeLayout();
        _list.Invalidate();
    }

    // ——————————————————————————————————
    // Owner-Draw 项目
    // ——————————————————————————————————

    private void OnDrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _layers.Count) return;
        var layer = _layers[e.Index];
        var g = e.Graphics;

        // 背景：只用 _active 引用判断（WinForms OwnerDrawFixed 的 DrawItemState.Selected
        // 对每个即将绘制的项都会置位，不能作为真实选中依据，否则所有项都会被画成蓝色）
        bool isActive = ReferenceEquals(layer, _active);
        Color bg = isActive ? Color.FromArgb(0, 122, 204) : Color.FromArgb(45, 45, 48);
        using (var bgBrush = new SolidBrush(bg))
            g.FillRectangle(bgBrush, e.Bounds);
        // 前景：选中白底清晰，未选中浅灰柔和
        Color fg = isActive ? Color.White : Color.LightGray;

        int x = e.Bounds.Left + 4;
        int y = e.Bounds.Top;
        int h = e.Bounds.Height;

        // 可见性（眼睛）图标位：宽 14px，点击区域
        var eyeRect = new Rectangle(x, y + (h - 12) / 2, 12, 12);
        using (var eyePen = new Pen(layer.Visible ? Color.LightGreen : Color.Gray, 1.5f))
        {
            g.DrawEllipse(eyePen, eyeRect);
            if (!layer.Visible)
                g.DrawLine(eyePen, eyeRect.Left, eyeRect.Top, eyeRect.Right, eyeRect.Bottom);
        }
        x += eyeRect.Width + 4;

        // 锁定图标位：宽 14px
        var lockRect = new Rectangle(x, y + (h - 12) / 2, 12, 12);
        if (layer.Locked)
        {
            using var lockPen = new Pen(Color.Orange, 1.5f);
            // 简易锁形：矩形 + 上半圆
            g.DrawRectangle(lockPen, lockRect.Left + 2, lockRect.Top + 4, 8, 8);
            g.DrawArc(lockPen, lockRect.Left + 3, lockRect.Top, 6, 6, 180, 180);
        }
        x += lockRect.Width + 4;

        // 名称 + depth（主文本）+ 掩码缩写 + 用户标签（浅蓝后缀）
        string main = layer.Name + " [d:" + layer.Depth + "]";
        string suffix = MaskShortLabel(layer.Mask) + TagLabel(layer.Tag);
        using var font = new Font("Microsoft YaHei UI", 9F);
        using var txtBrush = new SolidBrush(fg);
        var sf = new StringFormat
        {
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisPath,
            FormatFlags = StringFormatFlags.LineLimit,
        };
        var txtRect = new Rectangle(x, e.Bounds.Top, e.Bounds.Right - x - 4, h);
        g.DrawString(main, font, txtBrush, txtRect, sf);
        if (suffix.Length > 0)
        {
            int mainW = (int)Math.Ceiling(g.MeasureString(main, font).Width);
            var sfxRect = new Rectangle(x + mainW, e.Bounds.Top, Math.Max(0, e.Bounds.Right - x - 4 - mainW), h);
            using var sfxBrush = new SolidBrush(Color.FromArgb(170, 205, 255));
            g.DrawString(suffix, font, sfxBrush, sfxRect, sf);
        }

        e.DrawFocusRectangle();
    }

    /// <summary>用户标签 → 行内显示（如 「boss_area」；空则返回空串）。</summary>
    private static string TagLabel(string tag) =>
        string.IsNullOrWhiteSpace(tag) ? "" : " 「" + tag.Trim() + "」";

    /// <summary>掩码 → 行内缩写（如 "  〄C,G,W"）。仅默认 Render 时返回空串，保持行简洁。</summary>
    private static string MaskShortLabel(TileLayerMask mask)
    {
        if (mask == TileLayerMask.Render) return "";
        var sb = new StringBuilder("  〄");
        void Add(char c, TileLayerMask f)
        {
            if ((mask & f) == f)
            {
                if (sb.Length > 3) sb.Append(',');
                sb.Append(c);
            }
        }
        Add('R', TileLayerMask.Render);
        Add('C', TileLayerMask.Collision);
        Add('E', TileLayerMask.Event);
        Add('O', TileLayerMask.Object);
        Add('S', TileLayerMask.Shadow);
        Add('1', TileLayerMask.Custom1);
        Add('2', TileLayerMask.Custom2);
        Add('3', TileLayerMask.Custom3);
        return sb.ToString();
    }

    // ——————————————————————————————————
    // 鼠标：图标点击切换可见/锁定 + 右键菜单定位 + 拖拽
    // ——————————————————————————————————

    // 拖拽开始检测：记录鼠标按下项索引与位置
    private int _dragStartIdx = -1;
    private Point _dragStartPos;
    private bool _dragBegan;

    private void OnListMouseDown(object? sender, MouseEventArgs e)
    {
        int idx = _list.IndexFromPoint(e.Location);
        if (idx < 0 || idx >= _layers.Count) return;

        if (e.Button == MouseButtons.Right)
        {
            // 右键：先选中该项，再由 ContextMenuStrip 自动弹出
            _list.SelectedIndex = idx;
        }
        else if (e.Button == MouseButtons.Left)
        {
            // 点击图标区域 = 直接切换，不启动拖拽
            int h = _list.ItemHeight;
            int rowTop = idx * h;
            // 可见性图标列：4..18
            if (e.X >= 4 && e.X < 18)
            {
                _layers[idx].Visible = !_layers[idx].Visible;
                _list.Invalidate();
                LayersChanged?.Invoke();
                return;
            }
            // 锁定图标列：20..34
            if (e.X >= 20 && e.X < 34)
            {
                _layers[idx].Locked = !_layers[idx].Locked;
                _list.Invalidate();
                LayersChanged?.Invoke();
                return;
            }

            // 文本点击：记录为拖拽起点
            _dragStartIdx = idx;
            _dragStartPos = e.Location;
            _dragBegan = false;
        }
    }

    private void OnListMouseMove(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || _dragStartIdx < 0 || _dragBegan) return;

        // 拖拽阈值（SystemInformation.DragSize）
        Size dragSize = SystemInformation.DragSize;
        if (Math.Abs(e.X - _dragStartPos.X) > dragSize.Width / 2 ||
            Math.Abs(e.Y - _dragStartPos.Y) > dragSize.Height / 2)
        {
            _dragBegan = true;
            var layer = _layers[_dragStartIdx];
            _list.DoDragDrop(new LayerDragData { Layer = layer, FromIndex = _dragStartIdx }, DragDropEffects.Move);
        }
    }

    private void OnListDragEnter(object? sender, DragEventArgs e)
    {
        e.Effect = e.Data?.GetDataPresent(typeof(LayerDragData)) == true
            ? DragDropEffects.Move
            : DragDropEffects.None;
    }

    // —— 拖拽插入位置高亮通过 DrawItem 中的 e.State 不够用，这里简单用一个字段标记在索引上方插入
    private int _insertAt = -1;

    private void OnListDragOver(object? sender, DragEventArgs e)
    {
        Point client = _list.PointToClient(new Point(e.X, e.Y));
        int idx = _list.IndexFromPoint(client);
        if (idx < 0)
        {
            _insertAt = _layers.Count;
            return;
        }
        // 判定在该项上半部 / 下半部
        Rectangle itemRect = _list.GetItemRectangle(idx);
        _insertAt = client.Y < itemRect.Top + itemRect.Height / 2 ? idx : idx + 1;
    }

    private void OnListDragDrop(object? sender, DragEventArgs e)
    {
        var data = e.Data?.GetData(typeof(LayerDragData)) as LayerDragData;
        if (data == null || data.Layer == null) return;

        int fromIdx = _layers.IndexOf(data.Layer);
        if (fromIdx < 0) return;

        int toIdx = _insertAt;
        if (toIdx < 0) toIdx = fromIdx;
        // 目标索引若是 self 之后，去掉 self 的位移
        if (toIdx > fromIdx) toIdx--;
        toIdx = Math.Clamp(toIdx, 0, _layers.Count - 1);

        if (toIdx != fromIdx)
        {
            _layers.RemoveAt(fromIdx);
            _layers.Insert(toIdx, data.Layer);
            RenumberDepth();
            RebuildList();
            _list.SelectedIndex = toIdx;
            _active = data.Layer;
            LayersChanged?.Invoke();
            ActiveLayerChanged?.Invoke(_active);
            _list.Invalidate();  // 立即重绘整表，避免选中色等到下一次焦点/鼠标事件才刷新
        }

        _insertAt = -1;
        _dragStartIdx = -1;
        _dragBegan = false;
    }

    private void OnListMouseUp(object? sender, MouseEventArgs e)
    {
        _dragStartIdx = -1;
        _dragBegan = false;
    }

    private void UpdateCtxEnabled()
    {
        bool hasActive = _active != null;
        if (_ctx.Items["ctxDelete"] is ToolStripMenuItem d) d.Enabled = hasActive && _layers.Count > 1;
        if (_ctx.Items["ctxLock"]   is ToolStripMenuItem l) l.Enabled = hasActive;
        if (_ctx.Items["ctxRename"] is ToolStripMenuItem rn) rn.Enabled = hasActive;
        if (_ctx.Items["ctxVisible"] is ToolStripMenuItem v)  v.Enabled = hasActive;
        if (_ctx.Items["ctxOffset"] is ToolStripMenuItem o)  o.Enabled = hasActive;
        if (_ctx.Items["ctxMask"]   is ToolStripMenuItem m)  m.Enabled = hasActive;
        if (_ctx.Items["ctxUserTag"] is ToolStripMenuItem ut) ut.Enabled = hasActive;
        if (_ctx.Items["ctxTop"]    is ToolStripMenuItem t) t.Enabled = hasActive && _layers.Count > 1;
        if (_ctx.Items["ctxBottom"] is ToolStripMenuItem b) b.Enabled = hasActive && _layers.Count > 1;
    }
}

/// <summary>图层重命名输入对话框。</summary>
internal sealed class RenameDialog : Form
{
    public string ResultName { get; private set; } = "";

    public RenameDialog(string currentName)
    {
        Text = "重命名图层";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(340, 120);
        Font = new Font("Microsoft YaHei UI", 9F);

        var lbl = new Label { Text = "图层名称:", Left = 16, Top = 20, Width = 80 };
        var txt = new TextBox { Left = 96, Top = 18, Width = 220, Text = currentName ?? "" };
        var btnOk = new Button { Text = "确定", DialogResult = DialogResult.OK, Left = 170, Top = 70, Width = 70, Height = 35 };
        var btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Left = 250, Top = 70, Width = 70, Height = 35 };

        btnOk.Click += (s, e) => ResultName = txt.Text;

        Controls.AddRange(new Control[] { lbl, txt, btnOk, btnCancel });
        AcceptButton = btnOk;
        CancelButton = btnCancel;
    }
}

/// <summary>图层拖拽携带的数据。</summary>
[Serializable]
internal sealed class LayerDragData
{
    public EditorLayer? Layer { get; set; }
    public int FromIndex { get; set; }
}

/// <summary>
///  图层掩码编辑对话框：勾选位标志（渲染 / 碰撞 / 事件 / 对象 / 自定义位 1-3）。
///  掩码写入 XML 独立的 <c>mask</c> 属性，引擎 <c>XmlMapLoader.ParseMask</c> 从 <c>mask</c> 读取（.setmx 导出自动携带）。
/// </summary>
internal sealed class LayerMaskDialog : Form
{
    /// <summary>用户确认后的掩码（全不勾选 → <see cref="TileLayerMask.Render"/>，与引擎语义一致）。</summary>
    public TileLayerMask Result { get; private set; }

    public LayerMaskDialog(TileLayerMask current)
    {
        Text = "图层掩码（用途标签）";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(372, 420);
        BackColor = Color.FromArgb(45, 45, 48);
        ForeColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 9F);

        // —— 顶部提示（5 行文字 → 高度 96px；先放标签，再按其底部推算复选框 Y，避免重叠） ——
        var lblHint = new Label
        {
            Text = "掩码标识图层用途，与用户自定义标签彼此独立、互不干扰。\n四个主要掩码：渲染 / 碰撞 / 事件 / 对象；其余为自定义位。",
            AutoSize = false,
            Size = new Size(340, 96),
            Location = new Point(16, 12),
            ForeColor = Color.LightGray,
        };
        Controls.Add(lblHint);

        // —— 复选框组（位于标签下方 12px 间隔；步长 28px，7 行 ≈ 196px） ——
        const int chkStartY = 12 + 96 + 12;   // 120
        const int chkStep   = 28;

        var chkList = new (TileLayerMask Flag, string Zh)[]
        {
            (TileLayerMask.Render,     "渲染（参与画面绘制）"),
            (TileLayerMask.Collision,  "碰撞（参与碰撞检测）"),
            (TileLayerMask.Event,      "事件（触发器/交互区域）"),
            (TileLayerMask.Object,     "对象（装饰/道具）"),
            (TileLayerMask.Custom1,    "自定义位 1"),
            (TileLayerMask.Custom2,    "自定义位 2"),
            (TileLayerMask.Custom3,    "自定义位 3"),
        };

        var checks = new List<CheckBox>(chkList.Length);
        for (int i = 0; i < chkList.Length; i++)
        {
            var chk = new CheckBox
            {
                Text = chkList[i].Flag + "　" + chkList[i].Zh,
                Checked = (current & chkList[i].Flag) == chkList[i].Flag,
                AutoSize = true,
                ForeColor = Color.White,
                Location = new Point(20, chkStartY + i * chkStep),
            };
            checks.Add(chk);
            Controls.Add(chk);
        }

        // —— 底部按钮（锚定 Bottom|Right，自动贴底） ——
        var btnCancel = new Button
        {
            Text = "取消",
            DialogResult = DialogResult.Cancel,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(62, 62, 66),
            ForeColor = Color.White,
            Size = new Size(80, 30),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Location = new Point(ClientSize.Width - 16 - 80, ClientSize.Height - 16 - 30),
        };
        btnCancel.FlatAppearance.BorderSize = 0;
        var btnOk = new Button
        {
            Text = "确定",
            DialogResult = DialogResult.OK,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 122, 204),
            ForeColor = Color.White,
            Size = new Size(80, 30),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Location = new Point(btnCancel.Left - 8 - 80, btnCancel.Top),
        };
        btnOk.FlatAppearance.BorderSize = 0;
        btnOk.Click += (_, _) =>
        {
            TileLayerMask m = TileLayerMask.None;
            for (int i = 0; i < checks.Count; i++)
                if (checks[i].Checked) m |= chkList[i].Flag;
            Result = m == TileLayerMask.None ? TileLayerMask.Render : m;   // 与引擎 ParseMask 一致
        };
        Controls.Add(btnOk);
        Controls.Add(btnCancel);
        AcceptButton = btnOk;
        CancelButton = btnCancel;
    }
}

/// <summary>
///  用户自定义字符串标签 (UserTag) 编辑对话框：任意字符串原样写入 XML 独立的 Tag 属性。
///  该字段与图层掩码（mask 属性）完全独立——引擎不会把 Tag 内容解析为掩码。
/// </summary>
internal sealed class UserTagDialog : Form
{
    /// <summary>用户确认后的标签字符串（未 Trim，调用方处理）。</summary>
    public string Result { get; private set; } = "";

    public UserTagDialog(string currentTag)
    {
        Text = "自定义标签 (UserTag)";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(392, 158);
        BackColor = Color.FromArgb(45, 45, 48);
        ForeColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 9F);

        var lblHint = new Label
        {
            Text = "用户自定义标签，与图层掩码完全独立。",
            AutoSize = false,
            Size = new Size(360, 42),
            Location = new Point(16, 12),
            ForeColor = Color.LightGray,
        };
        var txt = new TextBox
        {
            Text = currentTag ?? "",
            Location = new Point(16, 60),
            Width = 360,
            BackColor = Color.FromArgb(30, 30, 30),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
        };
        var btnCancel = new Button
        {
            Text = "取消",
            DialogResult = DialogResult.Cancel,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(62, 62, 66),
            ForeColor = Color.White,
            Size = new Size(80, 28),
            Location = new Point(ClientSize.Width - 16 - 80, ClientSize.Height - 16 - 28),
        };
        btnCancel.FlatAppearance.BorderSize = 0;
        var btnOk = new Button
        {
            Text = "确定",
            DialogResult = DialogResult.OK,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 122, 204),
            ForeColor = Color.White,
            Size = new Size(80, 28),
            Location = new Point(btnCancel.Left - 8 - 80, btnCancel.Top),
        };
        btnOk.FlatAppearance.BorderSize = 0;
        btnOk.Click += (_, _) => Result = txt.Text;
        Controls.AddRange(new Control[] { lblHint, txt, btnOk, btnCancel });
        AcceptButton = btnOk;
        CancelButton = btnCancel;
    }
}

/// <summary>
///  图层中心偏移编辑对话框：编辑 OffsetX / OffsetY，并可在「像素 / 瓦片倍数」两种单位间切换。
///  · 像素模式：OffsetX/OffsetY 即世界坐标像素。
///  · 瓦片倍数模式：OffsetX/OffsetY 为相对当前图层瓦片单格大小（GridWidth×GridHeight）的倍数；
///    实际像素 = (OffsetX × GridWidth, OffsetY × GridHeight)。
///  确认后由调用方写回 <see cref="EditorLayer.OffsetX"/> / <see cref="EditorLayer.OffsetY"/> /
///  <see cref="EditorLayer.OffsetUnit"/>（<see cref="EditorLayer.Origin"/> 始终保存解析后的像素，与引擎契约一致）。
/// </summary>
internal sealed class OffsetEditDialog : Form
{
    /// <summary>用户确认后的偏移 X（按所选单位）。</summary>
    public float OffsetX { get; private set; }

    /// <summary>用户确认后的偏移 Y（按所选单位）。</summary>
    public float OffsetY { get; private set; }

    /// <summary>用户确认后的偏移单位模式。</summary>
    public TileLayerOffsetUnit Unit { get; private set; }

    private readonly NumericUpDown _numX;
    private readonly NumericUpDown _numY;
    private readonly Label _lblUnitInfo;
    private readonly int _gridW;
    private readonly int _gridH;

    public OffsetEditDialog(float currentX, float currentY, TileLayerOffsetUnit currentUnit, int gridW, int gridH)
    {
        OffsetX = currentX;
        OffsetY = currentY;
        Unit = currentUnit;
        _gridW = gridW > 0 ? gridW : 16;
        _gridH = gridH > 0 ? gridH : 16;

        Text = "图层偏移 (Offset)";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(420, 248);
        BackColor = Color.FromArgb(45, 45, 48);
        ForeColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 9F);

        // —— 顶部提示（两行，宽度自适应；不再被裁） ——
        var lblHint = new Label
        {
            Text = "图层有效矩形边界中心相对世界原点 (0,0) 的偏移量。",
            AutoSize = false,
            Size = new Size(450, 42),
            Location = new Point(0, 12),
            ForeColor = Color.LightGray,
        };

        // —— 单位切换行（标签 AutoSize 自适应宽度，ComboBox 固定 160） ——
        const int row1Y = 64;
        var lblUnit = new Label
        {
            Text = "单位:",
            AutoSize = true,
            Location = new Point(16, row1Y),
            ForeColor = Color.LightGray,
        };
        var cmbUnit = new ComboBox
        {
            Left = lblUnit.Right + 8, Top = row1Y - 3, Width = 160,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(30, 30, 30),
            ForeColor = Color.White,
        };
        cmbUnit.Items.Add(new ComboItem<TileLayerOffsetUnit>(TileLayerOffsetUnit.Pixels, "像素 (px)"));
        cmbUnit.Items.Add(new ComboItem<TileLayerOffsetUnit>(TileLayerOffsetUnit.Tile, "瓦片倍数 (×格)"));
        cmbUnit.SelectedIndex = Unit == TileLayerOffsetUnit.Tile ? 1 : 0;

        _lblUnitInfo = new Label
        {
            AutoSize = true,
            Left = cmbUnit.Right + 12, Top = row1Y,
            ForeColor = Color.FromArgb(170, 205, 255),
        };

        // —— X / Y 数值行（标签 AutoSize，数值框固定 160） ——
        const int rowX_Y = 104;
        const int rowStep = 36;
        var lblX = new Label
        {
            Text = "X 偏移:",
            AutoSize = true,
            Location = new Point(16, rowX_Y),
            ForeColor = Color.LightGray,
        };
        _numX = new NumericUpDown
        {
            Left = lblX.Right + 8, Top = rowX_Y - 3, Width = 160,
            DecimalPlaces = 1, Increment = 1M, Minimum = -100000M, Maximum = 100000M,
            Value = (decimal)Math.Clamp(currentX, -100000f, 100000f),
        };

        int rowY_Y = rowX_Y + rowStep;
        var lblY = new Label
        {
            Text = "Y 偏移:",
            AutoSize = true,
            Location = new Point(16, rowY_Y),
            ForeColor = Color.LightGray,
        };
        _numY = new NumericUpDown
        {
            Left = lblY.Right + 8, Top = rowY_Y - 3, Width = 160,
            DecimalPlaces = 1, Increment = 1M, Minimum = -100000M, Maximum = 100000M,
            Value = (decimal)Math.Clamp(currentY, -100000f, 100000f),
        };

        // —— 实际像素预览（位于数值行下 12px，宽度自适应） ——
        var lblResolved = new Label
        {
            AutoSize = true,
            Location = new Point(16, rowY_Y + rowStep + 6),
            ForeColor = Color.LightGray,
        };

        // —— 底部按钮（锚定 Bottom|Right，自动贴底，永不压住上方预览） ——
        var btnCancel = new Button
        {
            Text = "取消",
            DialogResult = DialogResult.Cancel,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(62, 62, 66),
            ForeColor = Color.White,
            Size = new Size(80, 30),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Location = new Point(ClientSize.Width - 16 - 80, ClientSize.Height - 16 - 30),
        };
        btnCancel.FlatAppearance.BorderSize = 0;
        var btnOk = new Button
        {
            Text = "确定",
            DialogResult = DialogResult.OK,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 122, 204),
            ForeColor = Color.White,
            Size = new Size(80, 30),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Location = new Point(btnCancel.Left - 8 - 80, btnCancel.Top),
        };
        btnOk.FlatAppearance.BorderSize = 0;

        // 单位切换 / 数值变化：实时刷新"1 格 = ? px"提示与实际像素预览。
        // 数值框里的值即"当前单位下的值"；写回时由 EditorLayer 的 setter 自行换算为像素 Origin。
        void RefreshUnitInfo()
        {
            var u = cmbUnit.SelectedIndex == 1 ? TileLayerOffsetUnit.Tile : TileLayerOffsetUnit.Pixels;
            _lblUnitInfo.Text = u == TileLayerOffsetUnit.Tile
                ? $"1 格 = {_gridW}×{_gridH} px"
                : "直接像素";
            float px = u == TileLayerOffsetUnit.Tile
                ? (float)_numX.Value * _gridW
                : (float)_numX.Value;
            float py = u == TileLayerOffsetUnit.Tile
                ? (float)_numY.Value * _gridH
                : (float)_numY.Value;
            lblResolved.Text = $"实际像素 ≈ ({px:0.#}, {py:0.#})";
        }
        cmbUnit.SelectedIndexChanged += (_, _) => RefreshUnitInfo();
        _numX.ValueChanged += (_, _) => RefreshUnitInfo();
        _numY.ValueChanged += (_, _) => RefreshUnitInfo();

        btnOk.Click += (_, _) =>
        {
            Unit = cmbUnit.SelectedIndex == 1 ? TileLayerOffsetUnit.Tile : TileLayerOffsetUnit.Pixels;
            OffsetX = (float)_numX.Value;
            OffsetY = (float)_numY.Value;
        };

        Controls.AddRange(new Control[] { lblHint, lblUnit, cmbUnit, _lblUnitInfo, lblX, _numX, lblY, _numY, lblResolved, btnOk, btnCancel });
        AcceptButton = btnOk;
        CancelButton = btnCancel;
        RefreshUnitInfo();
    }
}

/// <summary>ComboBox 项包装：绑定一个枚举值 + 展示文案（避免直接用 ToString 丢失语义）。</summary>
internal sealed class ComboItem<T>
{
    public T Value { get; }
    public string Text { get; }
    public ComboItem(T value, string text) { Value = value; Text = text; }
    public override string ToString() => Text;
}

/// <summary>右键菜单深色配色（与窗体暗色主题一致）。</summary>
internal sealed class DarkColorTable : ProfessionalColorTable
{
    public override Color MenuItemSelected    => Color.FromArgb(0, 122, 204);
    public override Color MenuItemSelectedGradientBegin => Color.FromArgb(0, 122, 204);
    public override Color MenuItemSelectedGradientEnd   => Color.FromArgb(0, 122, 204);
    public override Color ToolStripDropDownBackground    => Color.FromArgb(37, 37, 38);
    public override Color MenuBorder                      => Color.FromArgb(80, 80, 80);
    public override Color SeparatorDark                   => Color.FromArgb(80, 80, 80);
    public override Color SeparatorLight                  => Color.FromArgb(80, 80, 80);
}