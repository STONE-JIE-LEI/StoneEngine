using StoneEngine.TilemapEditor.Models;

namespace StoneEngine.TilemapEditor.UI;

/// <summary>
///  窄版竖向工具面板：固定宽度约 54px，7 个工具按钮纵向排列，
///  放置于瓦片调色板右侧，避免横向调整时按钮被压缩。
/// </summary>
public sealed class ToolsPanel : UserControl
{
    public const int PreferredWidth = 54;

    public event EventHandler<TileEditTool>? ToolChanged;
    public event EventHandler<int>? BrushSizeChanged;
    public event EventHandler<BrushShape>? BrushShapeChanged;
    public event EventHandler? ClearSelectionRequested;

    private readonly Button[] _toolButtons;
    private readonly Label _lblTool;
    private readonly NumericUpDown _numBrushSize;
    private readonly ComboBox _cmbShape;
    private readonly Button _btnBrushDialog;
    private readonly Button _btnClearSelection;
    private readonly ToolTip _toolTip;

    private TileEditTool _current = TileEditTool.Brush;
    private int _brushRadius;
    private BrushShape _brushShape = BrushShape.Circle;

    private static readonly (TileEditTool tool, string text, string tip)[] Tools =
    {
        (TileEditTool.Brush,      "🖌", "画笔 (B)"),
        (TileEditTool.Eraser,     "🧽", "橡皮擦 (E)"),
        (TileEditTool.Fill,       "💧", "油漆桶 (G)"),
        (TileEditTool.Rectangle,  "▭", "矩形填充 (R)"),
        (TileEditTool.Line,       "╱", "直线 (L)"),
        (TileEditTool.Eyedropper, "💡", "吸管 (I)"),
        (TileEditTool.Select,     "▢", "选区 (S)"),
    };

    public ToolsPanel()
    {
        Dock = DockStyle.Fill;
        Width = PreferredWidth;
        BackColor = Color.FromArgb(37, 37, 38);

        _toolTip = new ToolTip { AutoPopDelay = 6000, InitialDelay = 300 };

        var root = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Color.FromArgb(37, 37, 38),
            Padding = new Padding(4, 4, 4, 4),
        };

        // —— 工具按钮区（竖向排列，每个按钮固定 40×40）——
        _toolButtons = new Button[Tools.Length];
        for (int i = 0; i < Tools.Length; i++)
        {
            var (tool, text, tipText) = Tools[i];
            var btn = new Button
            {
                Width = 40,
                Height = 36,
                Text = text,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(50, 50, 50),
                ForeColor = Color.White,
                Font = new Font("Segoe UI Emoji", 13F),
                Cursor = Cursors.Hand,
                Tag = tool,
            };
            btn.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 70);
            _toolTip.SetToolTip(btn, tipText);
            btn.Click += (_, _) => SetTool(tool);
            _toolButtons[i] = btn;
            root.Controls.Add(btn);
        }

        // —— 分隔符 ——
        var sep1 = new Panel
        {
            Height = 2,
            Width = 40,
            BackColor = Color.FromArgb(70, 70, 70),
            Margin = new Padding(0, 4, 0, 4),
        };
        root.Controls.Add(sep1);

        // —— 笔刷参数按钮（点击弹出参数对话框）——
        _btnBrushDialog = new Button
        {
            Width = 40,
            Height = 32,
            Text = "🖌",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(50, 50, 50),
            ForeColor = Color.White,
            Font = new Font("Segoe UI Emoji", 11F),
            Cursor = Cursors.Hand,
            TextAlign = ContentAlignment.MiddleCenter,
        };
        _btnBrushDialog.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 70);
        _toolTip.SetToolTip(_btnBrushDialog, $"笔刷: 半径={_brushRadius}, 形状={_brushShape} (点击调整)");
        _btnBrushDialog.Click += (_, _) => ShowBrushDialog();
        root.Controls.Add(_btnBrushDialog);

        // —— 笔刷半径/形状（内嵌隐藏控件，供程序化访问；不直接显示）——
        _numBrushSize = new NumericUpDown
        {
            Visible = false,
            Minimum = 0,
            Maximum = 31,
            Value = 0,
        };
        _numBrushSize.ValueChanged += (_, _) =>
        {
            _brushRadius = (int)_numBrushSize.Value;
            BrushSizeChanged?.Invoke(this, _brushRadius);
            UpdateBrushDialogTooltip();
        };

        _cmbShape = new ComboBox
        {
            Visible = false,
            DropDownStyle = ComboBoxStyle.DropDownList,
        };
        _cmbShape.Items.AddRange(new object[] { "圆形", "方形" });
        _cmbShape.SelectedIndex = 0;
        _cmbShape.SelectedIndexChanged += (_, _) =>
        {
            _brushShape = _cmbShape.SelectedIndex == 0 ? BrushShape.Circle : BrushShape.Square;
            BrushShapeChanged?.Invoke(this, _brushShape);
            UpdateBrushDialogTooltip();
        };

        // —— 分隔符 ——
        var sep2 = new Panel
        {
            Height = 2,
            Width = 40,
            BackColor = Color.FromArgb(70, 70, 70),
            Margin = new Padding(0, 4, 0, 4),
        };
        root.Controls.Add(sep2);

        // —— 清空选区按钮 ——
        _btnClearSelection = new Button
        {
            Width = 40,
            Height = 32,
            Text = "🗑",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(50, 50, 50),
            ForeColor = Color.White,
            Font = new Font("Segoe UI Emoji", 12F),
            Cursor = Cursors.Hand,
            Enabled = false,
        };
        _btnClearSelection.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 70);
        _toolTip.SetToolTip(_btnClearSelection, "清空选区");
        _btnClearSelection.Click += (_, _) => ClearSelectionRequested?.Invoke(this, EventArgs.Empty);
        root.Controls.Add(_btnClearSelection);

        // —— 底部当前工具标签 ——
        _lblTool = new Label
        {
            AutoSize = false,
            Width = 44,
            Height = 36,
            ForeColor = Color.LightGray,
            Text = "画笔",
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = Color.FromArgb(37, 37, 38),
            Font = new Font("Microsoft YaHei UI", 7F),
            Margin = new Padding(0, 6, 0, 0),
        };
        root.Controls.Add(_lblTool);

        Controls.Add(root);

        SetTool(TileEditTool.Brush);
    }

    public TileEditTool CurrentTool => _current;
    public int BrushRadius => _brushRadius;
    public BrushShape Shape => _brushShape;

    public void SetTool(TileEditTool tool)
    {
        _current = tool;
        for (int i = 0; i < _toolButtons.Length; i++)
        {
            var btn = _toolButtons[i];
            if ((TileEditTool)btn.Tag! == tool)
            {
                btn.BackColor = Color.FromArgb(0, 122, 204);
                btn.ForeColor = Color.White;
            }
            else
            {
                btn.BackColor = Color.FromArgb(50, 50, 50);
                btn.ForeColor = Color.White;
            }
        }

        bool supportsBrush = tool == TileEditTool.Brush || tool == TileEditTool.Eraser;
        _btnBrushDialog.Enabled = supportsBrush;
        _numBrushSize.Enabled = supportsBrush;
        _cmbShape.Enabled = supportsBrush;

        _lblTool.Text = tool switch
        {
            TileEditTool.Brush => "画笔",
            TileEditTool.Eraser => "橡皮",
            TileEditTool.Fill => "填充",
            TileEditTool.Rectangle => "矩形",
            TileEditTool.Line => "直线",
            TileEditTool.Eyedropper => "吸管",
            TileEditTool.Select => "选区",
            _ => "-",
        };

        ToolChanged?.Invoke(this, tool);
    }

    public void SetBrushRadius(int radius)
    {
        radius = Math.Clamp(radius, 0, 31);
        _brushRadius = radius;
        if (_numBrushSize.Value != radius)
            _numBrushSize.Value = radius;
        UpdateBrushDialogTooltip();
    }

    public void SetBrushShape(BrushShape shape)
    {
        _brushShape = shape;
        _cmbShape.SelectedIndex = shape == BrushShape.Circle ? 0 : 1;
        UpdateBrushDialogTooltip();
    }

    public void SetSelectionHasContent(bool hasContent)
    {
        _btnClearSelection.Enabled = hasContent;
    }

    private void UpdateBrushDialogTooltip()
    {
        var tip = _brushShape == BrushShape.Circle ? "圆形" : "方形";
        _toolTip.SetToolTip(_btnBrushDialog, $"笔刷: 半径={_brushRadius}, 形状={tip} (点击调整)");
    }

    private void ShowBrushDialog()
    {
        using var dlg = new Form
        {
            Text = "笔刷参数",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            ClientSize = new Size(260, 140),
            BackColor = Color.FromArgb(37, 37, 38),
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 9F),
        };

        var lblSize = new Label { Text = "笔刷半径:", Left = 16, Top = 18, AutoSize = true };
        var numSize = new NumericUpDown
        {
            Left = 100, Top = 14, Width = 80,
            Minimum = 0, Maximum = 31, Value = _brushRadius,
            BackColor = Color.FromArgb(50, 50, 50), ForeColor = Color.White,
        };

        var lblShape = new Label { Text = "笔刷形状:", Left = 16, Top = 52, AutoSize = true };
        var cmbShape = new ComboBox
        {
            Left = 100, Top = 48, Width = 140,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Color.FromArgb(50, 50, 50), ForeColor = Color.White,
        };
        cmbShape.Items.AddRange(new object[] { "圆形", "方形" });
        cmbShape.SelectedIndex = _brushShape == BrushShape.Circle ? 0 : 1;

        var btnOk = new Button
        {
            Text = "确定",
            DialogResult = DialogResult.OK,
            Left = 100, Top = 96, Width = 70, Height = 28,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 122, 204),
            ForeColor = Color.White,
        };
        btnOk.FlatAppearance.BorderSize = 0;

        var btnCancel = new Button
        {
            Text = "取消",
            DialogResult = DialogResult.Cancel,
            Left = 180, Top = 96, Width = 70, Height = 28,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(50, 50, 50),
            ForeColor = Color.White,
        };
        btnCancel.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 70);

        dlg.Controls.AddRange(new Control[] { lblSize, numSize, lblShape, cmbShape, btnOk, btnCancel });
        dlg.AcceptButton = btnOk;
        dlg.CancelButton = btnCancel;

        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            SetBrushRadius((int)numSize.Value);
            SetBrushShape(cmbShape.SelectedIndex == 0 ? BrushShape.Circle : BrushShape.Square);
        }
    }
}
