using System.Drawing;
using System.Windows.Forms;
using StoneEngine.Tilemap;
using StoneEngine.TilemapEditor.Models;

namespace StoneEngine.TilemapEditor.UI;

/// <summary>
///  右侧地图属性面板：编辑 grid 尺寸 / 地图尺寸。
///  <para>相机偏移/缩放已从 XML 移除：引擎默认锚点 (0.5,0.5) 居中，各层有效矩形中心默认对齐世界原点，
///  逐层偏移由图层 origin 属性控制（见 <see cref="Models.EditorLayer.Origin"/>）。</para>
///  使用 TableLayoutPanel 两列布局，列 0 = Label (AutoSize)，列 1 = NumericUpDown (Percent 填充剩余宽度)。
/// </summary>
public sealed class MapPropertiesPanel : UserControl
{
    private EditorTileMap? _map;

    private readonly NumericUpDown _numGridW;
    private readonly NumericUpDown _numGridH;
    private readonly NumericUpDown _numCols;
    private readonly NumericUpDown _numRows;

    private readonly ComboBox _cmbCenterRef;
    private readonly ComboBox _cmbCenterScope;

    private readonly TableLayoutPanel _table;
    private readonly Font _lblFont = new("Microsoft YaHei UI", 9F);
    private readonly Color _lblFore = Color.LightGray;
    private readonly Color _lblBg = Color.FromArgb(45, 45, 48);
    private readonly Color _sepBg = Color.FromArgb(37, 37, 38);
    private readonly Color _numBg = Color.FromArgb(30, 30, 30);

    private bool _suppress;

    public event Action? MapChanged;

    public MapPropertiesPanel()
    {
        Dock = DockStyle.Fill;
        BackColor = _lblBg;
        AutoScroll = true;
        Padding = new Padding(0);
        Margin = new Padding(0);

        // 外层包装 TableLayoutPanel：单行单列，让控件在 AutoScroll 容器中正确伸缩
        _table = new TableLayoutPanel
        {
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 0,
            Padding = new Padding(8, 8, 8, 8),
            MinimumSize = new Size(340, 0),  // 保证中文属性名 + 输入框基本宽度，防止 TabPage 过窄时截断
            BackColor = _lblBg,
        };
        // 列 0 = SizeType.AutoSize：配合 Label.AutoSize=true，中文文本宽度由 Table 自动测量，绝不截断
        // 列 1 = SizeType.Percent 100%：输入框占据剩余宽度，随面板变宽/变窄自适应
        _table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        Controls.Add(_table);

        // —— 瓦片尺寸组 ——（相机偏移/缩放已从 XML 移除：引擎默认锚点 (0.5,0.5) 居中，
        // 各层有效矩形中心默认对齐世界原点，逐层偏移由图层 origin 控制）
        AddSeparator("── 瓦片尺寸 ──");
        _numGridW = AddRow("瓦片宽(px)", 16, 1, 1024);
        _numGridH = AddRow("瓦片高(px)", 16, 1, 1024);
        AddSeparator("── 地图尺寸 ──");
        _numCols = AddRow("列数 (Cols)", 12, 1, 10000);
        _numRows = AddRow("行数 (Rows)", 12, 1, 10000);

        // —— 居中方式组 ——（载入时图层如何对齐世界原点：参考矩形 + 作用范围，均可枚举选择）
        AddSeparator("── 居中方式 ──");
        _cmbCenterRef = AddEnumRow<TileMapCenterReference>("居中参考",
            (TileMapCenterReference.LayerGrid, "图层网格"),
            (TileMapCenterReference.NonEmptyBounds, "非空瓦片包围盒"));
        _cmbCenterScope = AddEnumRow<TileMapCenterScope>("居中范围",
            (TileMapCenterScope.PerLayer, "逐层独立"),
            (TileMapCenterScope.WholeMap, "整图统一"));

        foreach (var c in Controls[0].Controls.OfType<NumericUpDown>())
            c.ValueChanged += OnValueChanged;
        _cmbCenterRef.SelectedIndexChanged += OnCenterChanged;
        _cmbCenterScope.SelectedIndexChanged += OnCenterChanged;
    }

    /// <summary>跨两列的分隔 Label（── 标题 ──）。</summary>
    // 分隔行高度（像素，Absolute；上方留给上一行的视觉间距由 Label Padding 内部承载）
    // 分隔行（── 瓦片尺寸 ──）固定像素高度：Top Padding 14 + 文本 ~16 + Bottom Padding 6 = 36
    private const int SeparatorRowHeight = 36;

    private void AddSeparator(string text)
    {
        int row = _table.RowCount++;
        _table.RowStyles.Add(new RowStyle(SizeType.Absolute, (float)SeparatorRowHeight));

        // 外层 Panel（Dock=Fill）：Panel 的 Padding/BackColor 在 WinForms 中组合正确，
        // Padding 内部的空间（Top 14 / Bottom 6）也会绘制 _sepBg 深色背景，
        // 不会像 Label.Dock=Fill 那样 Padding 被忽略 → 上一行属性Label"盖"到分类Label 上。
        var outer = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = _sepBg,
            Padding = new Padding(10, 14, 10, 6),
            Margin = Padding.Empty,
        };
        var lbl = new Label
        {
            Text = text,
            Dock = DockStyle.Top,          // Label.Dock=Top：WinForms 正确应用外层 PaddingClientSize
            AutoSize = true,               // 自然高度，文本完整呈现不裁剪
            ForeColor = _lblFore,
            BackColor = Color.Transparent, // 不覆盖外层 Panel 深色背景
            Font = _lblFont,
        };
        outer.Controls.Add(lbl);
        _table.Controls.Add(outer, 0, row);
        _table.SetColumnSpan(outer, 2);
    }
    // 属性行（Label + NumericUpDown）固定像素高度 30px；Y 坐标累积 = RowIndex × 30
    // → 未来新增属性行只需要继续调用 AddRow(...) 追加，永不手动算 Y，永不错位
    private const int AttrRowHeight = 30;

    private NumericUpDown AddRow(string label, decimal value, decimal min, decimal max, int decimalPlaces = 0)
    {
        int row = _table.RowCount++;
        _table.RowStyles.Add(new RowStyle(SizeType.Absolute, (float)AttrRowHeight));

        // 关键：Label.AutoSize = true + Anchor = Left | MiddleVertical（无 Dock）
        // WinForms TableLayoutPanel 的 ColumnStyle.AutoSize 对"Dock=Fill 且 AutoSize=false 的 Label"
        // 无法测量真实中文需要的宽度，会把列 0 挤到最小 → 导致属性名右半段与 NumericUpDown 重叠显示。
        // 只有 Label.AutoSize=True 才能让 Table 算出「相机偏移 X / 瓦片宽(px)」的真实像素宽度分配给列 0。
        var lbl = new Label
        {
            Text = label,
            AutoSize = true,
            Anchor = AnchorStyles.Left | AnchorStyles.Top,
            ForeColor = _lblFore,
            BackColor = _lblBg,
            Font = _lblFont,
            Padding = new Padding(4, 0, 10, 0),  // 与下一列输入框之间留 10px 软分隔
            Margin = new Padding(0, 6, 0, 0), // Label 自然高度约 18，行高 30，Margin Top=6 实现垂直居中
        };

        var num = new NumericUpDown
        {
            Dock = DockStyle.Fill,              // 列 1 是 100% Percent：填满全部剩余空间
            Minimum = min,
            Maximum = max,
            Value = value,
            DecimalPlaces = decimalPlaces,
            BackColor = _numBg,
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Font = _lblFont,
            Height = 22,                         // 9pt 雅黑 NumericUpDown 原生推荐高 23，定 22 不会溢出行 30
            Margin = new Padding(0, (AttrRowHeight - 22) / 2, 4, (AttrRowHeight - 22) / 2),  // 垂直居中
        };

        _table.Controls.Add(lbl, 0, row);
        _table.Controls.Add(num, 1, row);
        return num;
    }

    /// <summary>枚举下拉行（Label + ComboBox）。items = (枚举值, 显示文本) 列表。</summary>
    private ComboBox AddEnumRow<T>(string label, params (T value, string text)[] items) where T : struct, Enum
    {
        int row = _table.RowCount++;
        _table.RowStyles.Add(new RowStyle(SizeType.Absolute, (float)AttrRowHeight));

        var lbl = new Label
        {
            Text = label,
            AutoSize = true,
            Anchor = AnchorStyles.Left | AnchorStyles.Top,
            ForeColor = _lblFore,
            BackColor = _lblBg,
            Font = _lblFont,
            Padding = new Padding(4, 0, 10, 0),
            Margin = new Padding(0, 6, 0, 0),
        };

        var cmb = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = _numBg,
            ForeColor = Color.White,
            Font = _lblFont,
            Height = 22,
            Margin = new Padding(0, (AttrRowHeight - 22) / 2, 4, (AttrRowHeight - 22) / 2),
        };
        foreach (var (value, text) in items)
            cmb.Items.Add(new ComboItem<T>(value, text));
        cmb.SelectedIndex = 0;

        _table.Controls.Add(lbl, 0, row);
        _table.Controls.Add(cmb, 1, row);
        return cmb;
    }

    /// <summary>ComboBox 项持有（值 + 显示文本）。</summary>
    private sealed class ComboItem<T> where T : struct, Enum
    {
        public T Value { get; }
        public string Text { get; }
        public ComboItem(T value, string text) { Value = value; Text = text; }
        public override string ToString() => Text;
    }

    public void RefreshFromMap()
    {
        if (_map == null) return;
            _suppress = true;
            try
            {
            _numGridW.Value  = Math.Clamp(_map.GridWidth, (int)_numGridW.Minimum, (int)_numGridW.Maximum);
            _numGridH.Value  = Math.Clamp(_map.GridHeight,(int)_numGridH.Minimum, (int)_numGridH.Maximum);
            if (_map.ActiveLayer != null)
            {
                _numCols.Value = Math.Clamp(_map.ActiveLayer.Grid.Cols, (int)_numCols.Minimum, (int)_numCols.Maximum);
                _numRows.Value = Math.Clamp(_map.ActiveLayer.Grid.Rows, (int)_numRows.Minimum, (int)_numRows.Maximum);
            }
            SelectCombo(_cmbCenterRef, _map.CenterReference);
            SelectCombo(_cmbCenterScope, _map.CenterScope);
        }
        finally
        {
            _suppress = false;
        }
    }

    public void SetMap(EditorTileMap map)
    {
        _map = map;
        RefreshFromMap();
    }

    private void OnValueChanged(object? sender, EventArgs e)
    {
        if (_suppress || _map == null) return;
        _map.GridWidth  = (int)_numGridW.Value;
        _map.GridHeight = (int)_numGridH.Value;
        foreach (var l in _map.Layers)
        {
            l.GridWidth  = _map.GridWidth;
            l.GridHeight = _map.GridHeight;
        }
        if (_map.ActiveLayer != null &&
            (_map.ActiveLayer.Grid.Cols != (int)_numCols.Value ||
             _map.ActiveLayer.Grid.Rows != (int)_numRows.Value))
        {
            _map.ActiveLayer.Grid.Resize((int)_numCols.Value, (int)_numRows.Value);
        }
        _map.IsDirty = true;
        MapChanged?.Invoke();
    }

    private void OnCenterChanged(object? sender, EventArgs e)
    {
        if (_suppress || _map == null) return;
        if (_cmbCenterRef.SelectedItem is ComboItem<TileMapCenterReference> ri) _map.CenterReference = ri.Value;
        if (_cmbCenterScope.SelectedItem is ComboItem<TileMapCenterScope> si) _map.CenterScope = si.Value;
        _map.IsDirty = true;
        MapChanged?.Invoke();
    }

    private static void SelectCombo<T>(ComboBox cmb, T value) where T : struct, Enum
    {
        for (int i = 0; i < cmb.Items.Count; i++)
        {
            if (cmb.Items[i] is ComboItem<T> item && EqualityComparer<T>.Default.Equals(item.Value, value))
            {
                cmb.SelectedIndex = i;
                return;
            }
        }
        if (cmb.Items.Count > 0) cmb.SelectedIndex = 0;
    }
}
