using System.Drawing;
using System.Windows.Forms;
using StoneEngine.TilemapEditor.Models;

namespace StoneEngine.TilemapEditor.UI;

/// <summary>
/// 游戏预览参数对话框：输入窗口工作区大小、相机位置/原点/缩放、叠加层开关。
/// 确认后返回 GamePreviewParameters 供画布预览模式使用。
/// 布局：AutoScaleMode=None（避免字号缩放致窗口被压窄），
///       GroupBox 分组（视口与相机 / 叠加层），
///       TableLayoutPanel 对齐标签+数值控件列，
///       CheckBox 改为纵向避免三键挤一行被截断。
/// </summary>
internal sealed class GamePreviewDialog : Form
{
    /// <summary>用户确认后的参数（点确定时从控件读取）。</summary>
    public GamePreviewParameters Result { get; private set; }

    public GamePreviewDialog(GamePreviewParameters current)
    {
        Result = current.Clone();

        Text = "游戏预览参数";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None;   // 关键：禁止字号缩放，避免 ClientSize 被默默压窄
        BackColor = Color.FromArgb(45, 45, 48);
        ForeColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 9F);

        const int pad = 16;          // 外边距
        const int contentW = 488;    // 内容区宽度 = ClientWidth - 2*pad

        // —— 顶部说明（AutoSize+MaximumSize 触发自动换行） ——
        var lblHint = new Label
        {
            Text = "模拟引擎渲染：瓦片按 游戏世界坐标 → 相机 → 屏幕 变换绘制。\n"
                 + "居中模式 / 偏移参数复用地图属性与图层偏移设置，本对话框只配置相机与视口。\n"
                 + "提示：窗口工作区大小应与你游戏运行时的实际视口一致（即窗口客户区像素 = PreferredBackBuffer 尺寸，本例 1280×720），预览才能 1:1 对应引擎输出；它与 VirtualResolution 设计分辨率（1920×1080）不是同一个概念。",
            AutoSize = true,
            MaximumSize = new Size(contentW, 100),
            Location = new Point(pad, pad),
            ForeColor = Color.LightGray,
        };
        Controls.Add(lblHint);
        int y = lblHint.Bottom + 10;

        // —— 视口与相机（GroupBox + TableLayoutPanel 两列对齐） ——
        var numVPW    = new NumericUpDown();
        var numVPH    = new NumericUpDown();
        var numCamX   = new NumericUpDown();
        var numCamY   = new NumericUpDown();
        var numOrgX   = new NumericUpDown();
        var numOrgY   = new NumericUpDown();
        var numZoom   = new NumericUpDown();

        ConfigureNum(numVPW,  current.ViewportW,    1,     7680,    0,    1m);
        ConfigureNum(numVPH,  current.ViewportH,    1,     4320,    0,    1m);
        ConfigureNum(numCamX, (decimal)current.CameraX,   -100000m, 100000m, 1, 1m);
        ConfigureNum(numCamY, (decimal)current.CameraY,   -100000m, 100000m, 1, 1m);
        ConfigureNum(numOrgX, (decimal)current.OriginX,   0m,       1m,      2, 0.05m);
        ConfigureNum(numOrgY, (decimal)current.OriginY,   0m,       1m,      2, 0.05m);
        ConfigureNum(numZoom, (decimal)current.CameraZoom, 0.1m,    10m,     2, 0.1m);

        var grpCamera = MakeGroupBox("视口与相机", pad, y, contentW, 240);
        var tblCamera = new TableLayoutPanel
        {
            Location = new Point(12, 24),
            Size = new Size(contentW - 24, 208),
            ColumnCount = 2,
            RowCount = 7,
            BackColor = Color.Transparent,
        };
        tblCamera.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        tblCamera.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 7; i++)
            tblCamera.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));

        AddParamRow(tblCamera, 0, "窗口工作区宽",  "(px)",    numVPW);
        AddParamRow(tblCamera, 1, "窗口工作区高",  "(px)",    numVPH);
        AddParamRow(tblCamera, 2, "相机世界 X",     "(世界)",  numCamX);
        AddParamRow(tblCamera, 3, "相机世界 Y",     "(世界)",  numCamY);
        AddParamRow(tblCamera, 4, "相机原点 X",     "(0~1)",   numOrgX);
        AddParamRow(tblCamera, 5, "相机原点 Y",     "(0~1)",   numOrgY);
        AddParamRow(tblCamera, 6, "相机缩放",       "(0.1~10)", numZoom);

        grpCamera.Controls.Add(tblCamera);
        Controls.Add(grpCamera);
        y += grpCamera.Height + 8;

        // —— 叠加层（纵向 CheckBox，避免三键挤一行被截断） ——
        var chkViewport = new CheckBox { Text = "显示视口范围框", Checked = current.ShowViewportFrame, AutoSize = true, ForeColor = Color.White, BackColor = Color.Transparent };
        var chkCross    = new CheckBox { Text = "显示中心十字线", Checked = current.ShowCenterCross,    AutoSize = true, ForeColor = Color.White, BackColor = Color.Transparent };
        var chkGrid     = new CheckBox { Text = "显示游戏网格",   Checked = current.ShowGameGrid,     AutoSize = true, ForeColor = Color.White, BackColor = Color.Transparent };
        var chkOverflow = new CheckBox { Text = "允许观察超出部分（全貌）", Checked = current.ShowOverflow, AutoSize = true, ForeColor = Color.White, BackColor = Color.Transparent };

        var grpOverlay = MakeGroupBox("叠加层", pad, y, contentW, 138);
        chkViewport.Location = new Point(16, 26);
        chkCross.Location    = new Point(16, 52);
        chkGrid.Location     = new Point(16, 78);
        chkOverflow.Location = new Point(16, 104);
        grpOverlay.Controls.AddRange(new Control[] { chkViewport, chkCross, chkGrid, chkOverflow });
        Controls.Add(grpOverlay);
        y += grpOverlay.Height + 10;

        // —— 键位提示（AutoSize+MaximumSize 触发自动换行） ——
        var lblKeyHint = new Label
        {
            Text = "预览模式下：WASD / 方向键移动相机（Shift 加速×4），中键拖动平移画布，滚轮缩放，Esc 退出。",
            AutoSize = true,
            MaximumSize = new Size(contentW, 60),
            Location = new Point(pad, y),
            ForeColor = Color.FromArgb(170, 205, 255),
        };
        Controls.Add(lblKeyHint);
        y = lblKeyHint.Bottom + 8;

        // —— 底部按钮 ——
        var btnCancel = new Button
        {
            Text = "取消", DialogResult = DialogResult.Cancel,
            FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(62, 62, 66), ForeColor = Color.White,
            Size = new Size(80, 32),
        };
        btnCancel.FlatAppearance.BorderSize = 0;
        var btnOk = new Button
        {
            Text = "确定并预览", DialogResult = DialogResult.OK,
            FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 122, 204), ForeColor = Color.White,
            Size = new Size(110, 32),
        };
        btnOk.FlatAppearance.BorderSize = 0;
        btnCancel.Location = new Point(contentW + pad - btnCancel.Width, y);
        btnOk.Location     = new Point(btnCancel.Left - 8 - btnOk.Width, y);

        btnOk.Click += (_, _) =>
        {
            Result.ViewportW  = (int)numVPW.Value;
            Result.ViewportH  = (int)numVPH.Value;
            Result.CameraX    = (float)numCamX.Value;
            Result.CameraY    = (float)numCamY.Value;
            Result.OriginX    = (float)numOrgX.Value;
            Result.OriginY    = (float)numOrgY.Value;
            Result.CameraZoom = (float)numZoom.Value;
            Result.ShowViewportFrame = chkViewport.Checked;
            Result.ShowCenterCross   = chkCross.Checked;
            Result.ShowGameGrid      = chkGrid.Checked;
            Result.ShowOverflow      = chkOverflow.Checked;
        };

        Controls.Add(btnOk);
        Controls.Add(btnCancel);
        AcceptButton = btnOk;
        CancelButton = btnCancel;

        // —— 自适应 ClientSize + 锁定最小尺寸 ——
        ClientSize = new Size(contentW + pad * 2, y + btnOk.Height + pad);
        MinimumSize = ClientSize;
    }

    private static GroupBox MakeGroupBox(string title, int x, int y, int w, int h) => new()
    {
        Text = title,
        ForeColor = Color.White,
        BackColor = Color.FromArgb(50, 50, 54),
        Location = new Point(x, y),
        Size = new Size(w, h),
    };

    private static void AddParamRow(TableLayoutPanel tbl, int row, string label, string unit, NumericUpDown num)
    {
        var lbl = new Label
        {
            Text = label + ":",
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.LightGray,
            Margin = new Padding(0, 0, 6, 0),
        };
        var pnlRight = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
        // 数值 + 单位 两段式：单位固定在右侧
        num.Dock = DockStyle.Left;
        num.Width = 120;
        num.Margin = new Padding(0, 2, 0, 2);
        var lblUnit = new Label
        {
            Text = unit,
            AutoSize = false,
            Dock = DockStyle.Left,
            Width = 60,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.FromArgb(150, 150, 150),
            Margin = new Padding(6, 0, 0, 0),
        };
        pnlRight.Controls.Add(lblUnit);
        pnlRight.Controls.Add(num);
        tbl.Controls.Add(lbl, 0, row);
        tbl.Controls.Add(pnlRight, 1, row);
    }

    private static void ConfigureNum(NumericUpDown num, decimal value, decimal min, decimal max, int decimals, decimal increment)
    {
        num.Minimum = min;
        num.Maximum = max;
        num.DecimalPlaces = decimals;
        num.Increment = increment;
        num.Value = Math.Clamp(value, min, max);
    }
}
