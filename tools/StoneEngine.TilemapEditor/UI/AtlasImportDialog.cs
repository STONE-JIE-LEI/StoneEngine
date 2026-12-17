using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace StoneEngine.TilemapEditor.UI;

/// <summary>图集切片返回值：每帧一张。</summary>
public sealed class AtlasSliceResult
{
    /// <summary>该帧在图集中的索引（0-based，按 从左到右、从上到下 行优先；GIF = 帧序号）。</summary>
    public int Index;
    /// <summary>保存到磁盘上的单帧 PNG 路径。</summary>
    public string SlicePngPath = "";
    /// <summary>缩略图/UI 预览用。</summary>
    public Bitmap? Thumbnail;
    /// <summary>该帧播放时长 (ms)。GIF 提取时来自文件内 delay（无则 0）；PNG 切割为 0（由调用方用对话框间隔兜底）。</summary>
    public int DurationMs;
}

/// <summary>图集切割工具：按给定 tile size/spacing/max bounds 把一张大 atlas png 切成 n 张小 tile png。</summary>
public static class AtlasSlicer
{
    /// <summary>
    ///  切割图集图片并保存。
    /// </summary>
    /// <param name="atlasPath">原始图集 PNG 绝对路径</param>
    /// <param name="tileW">单帧宽 (px)</param>
    /// <param name="tileH">单帧高 (px)</param>
    /// <param name="spacing">帧间间隔 (px)</param>
    /// <param name="maxW">最大切割宽度（若图集实际更宽则只切到 maxW）</param>
    /// <param name="maxH">最大切割高度（若图集实际更高则只切到 maxH）</param>
    /// <param name="outputDir">保存切片 PNG 的目录（通常 = 图集 png 同目录下的 atlas_{basename}_tiles/）</param>
    /// <param name="baseNamePrefix">输出文件名前缀 (tile_0000.png)</param>
    public static List<AtlasSliceResult> Slice(
        string atlasPath, int tileW, int tileH, int spacing,
        int maxW, int maxH,
        int forceCols, int forceRows, int maxTotalFrames,
        string outputDir, string baseNamePrefix)
    {
        var results = new List<AtlasSliceResult>();
        tileW = Math.Max(1, tileW); tileH = Math.Max(1, tileH);
        spacing = Math.Max(0, spacing);
        maxW = Math.Max(tileW, maxW); maxH = Math.Max(tileH, maxH);

        Directory.CreateDirectory(outputDir);

        using var atlas = new Bitmap(atlasPath);
        int stride = tileW + spacing;
        int rowsStride = tileH + spacing;
        int colsAuto = Math.Max(0, (Math.Min(atlas.Width, maxW) - tileW) / stride + 1);
        int rowsAuto = Math.Max(0, (Math.Min(atlas.Height, maxH) - tileH) / rowsStride + 1);
        if (colsAuto < 0) colsAuto = 0; if (rowsAuto < 0) rowsAuto = 0;
        int cols = forceCols > 0 ? Math.Min(forceCols, colsAuto) : colsAuto;
        int rows = forceRows > 0 ? Math.Min(forceRows, rowsAuto) : rowsAuto;

        int idx = 0;
        int maxFrames = maxTotalFrames > 0 ? maxTotalFrames : int.MaxValue;
        for (int row = 0; row < rows; row++)
        {
            for (int col = 0; col < cols; col++)
            {
                if (idx >= maxFrames) goto EndLoop;          // 最后几帧（透明/无用）直接跳过，正好排除末尾区域
                int sx = col * stride;
                int sy = row * rowsStride;
                var rect = new Rectangle(sx, sy, tileW, tileH);
                if (rect.Right > atlas.Width || rect.Bottom > atlas.Height) continue;

            var bmp = new Bitmap(tileW, tileH, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(atlas, new Rectangle(0, 0, tileW, tileH), rect, GraphicsUnit.Pixel);
            }

            string fname = baseNamePrefix + "_" + idx.ToString("D4") + ".png";
            string fpath = Path.Combine(outputDir, fname);
            bmp.Save(fpath, ImageFormat.Png);

            results.Add(new AtlasSliceResult { Index = idx, SlicePngPath = fpath, Thumbnail = (Bitmap)bmp.Clone() });
            bmp.Dispose();
            idx++;
            }
        }
EndLoop:;
        return results;
    }
}

/// <summary>
///  GIF 帧提取工具：把动画 GIF 的每一帧合成为完整帧 PNG（处理帧叠加/透明/处置方式），
///  返回与 <see cref="AtlasSlicer.Slice"/> 同构的 <see cref="AtlasSliceResult"/> 列表。
///  <para>帧延迟优先从 GIF 元数据（Graphic Control Extension / PropertyTagFrameDelay）读取，
///  单位为 1/100 秒；无延迟信息时兜底 100ms。</para>
/// </summary>
public static class GifFrameExtractor
{
    /// <summary>
    ///  提取 GIF 每一帧（按帧序列合成后的完整画面）并保存为 PNG 切片。
    /// </summary>
    /// <param name="gifPath">GIF 文件绝对路径</param>
    /// <param name="maxTotalFrames">最大提取帧数（0 = 全部）</param>
    /// <param name="outputDir">保存切片 PNG 的目录</param>
    /// <param name="baseNamePrefix">输出文件名前缀 (tile_0000.png)</param>
    public static List<AtlasSliceResult> ExtractFrames(string gifPath, int maxTotalFrames, string outputDir, string baseNamePrefix)
    {
        var results = new List<AtlasSliceResult>();
        Directory.CreateDirectory(outputDir);

        using var img = Image.FromFile(gifPath);
        var dim = new FrameDimension(img.FrameDimensionsList[0]);
        int count = img.GetFrameCount(dim);
        int maxFrames = maxTotalFrames > 0 ? Math.Min(maxTotalFrames, count) : count;
        if (maxFrames <= 0) return results;

        int[] delaysMs = ReadFrameDelays(img, count);
        int[] disposal = ReadDisposalMethods(gifPath, count);

        // 逐帧合成：GIF 帧往往只存"变化区域"，需叠加到持久画布得到完整帧
        using var canvas = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
        Bitmap? previous = null;   // disposal==3 (restore to previous) 用
        for (int i = 0; i < maxFrames; i++)
        {
            img.SelectActiveFrame(dim, i);
            int disp = i < disposal.Length ? disposal[i] : 0;

            if (i > 0)
            {
                if (disp == 2)   // restore to background：下一帧前清空画布
                {
                    using var g = Graphics.FromImage(canvas);
                    g.Clear(Color.Transparent);
                }
                else if (disp == 3)   // restore to previous：恢复到此帧前的画布状态
                {
                    if (previous != null)
                    {
                        using var g = Graphics.FromImage(canvas);
                        g.DrawImage(previous, 0, 0, canvas.Width, canvas.Height);
                    }
                }
            }

            // 叠加当前帧（透明像素 SourceOver 不覆盖画布 → 保留上一帧内容）
            using (var g = Graphics.FromImage(canvas))
            {
                g.CompositingMode = CompositingMode.SourceOver;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(img, 0, 0, canvas.Width, canvas.Height);
            }

            var frame = new Bitmap(canvas);
            previous?.Dispose();
            previous = (Bitmap)frame.Clone();

            string fname = baseNamePrefix + "_" + i.ToString("D4") + ".png";
            string fpath = Path.Combine(outputDir, fname);
            frame.Save(fpath, ImageFormat.Png);

            results.Add(new AtlasSliceResult
            {
                Index = i,
                SlicePngPath = fpath,
                Thumbnail = frame,
                DurationMs = Math.Clamp(delaysMs[i], 1, 600000),
            });
        }
        previous?.Dispose();
        return results;
    }

    /// <summary>读取 GIF 每帧延迟 (ms)。读取 PropertyTagFrameDelay(0x5100)，单位 1/100 秒；缺失/异常时默认 100ms。</summary>
    public static int[] ReadFrameDelays(Image img, int count)
    {
        var delays = new int[count];
        try
        {
            var prop = img.GetPropertyItem(0x5100);   // PropertyTagFrameDelay
            if (prop != null && prop.Value != null && prop.Len >= 4)
            {
                for (int i = 0; i < count && i * 4 + 3 < prop.Len; i++)
                    delays[i] = BitConverter.ToInt32(prop.Value, i * 4) * 10;   // 1/100s → ms
            }
        }
        catch
        {
            // 无 delay 元数据（如 GIF87a / 简化 GIF）
        }
        for (int i = 0; i < count; i++)
            if (delays[i] <= 0) delays[i] = 100;
        return delays;
    }

    /// <summary>手工解析 GIF 文件 GCE 块，读取每帧处置方式（0/1=不处理，2=还原背景，3=还原前一帧）。</summary>
    private static int[] ReadDisposalMethods(string gifPath, int count)
    {
        var disposal = new int[count];
        try
        {
            byte[] data = File.ReadAllBytes(gifPath);
            if (data.Length < 13 || data[0] != 0x47) return disposal;   // 'G'
            bool hasGct = (data[10] & 0x80) != 0;
            int pos = 13;
            if (hasGct) pos += 3 * (1 << ((data[10] & 0x07) + 1));      // 全局颜色表

            int frame = 0;
            while (pos + 2 < data.Length && frame < count)
            {
                if (data[pos] == 0x2C)   // Image Descriptor
                {
                    int packed = data[pos + 9];
                    pos += 10;
                    if ((packed & 0x80) != 0) pos += 3 * (1 << ((packed & 0x07) + 1));   // 局部颜色表
                    pos += 1;                                        // LZW 最小码长
                    pos = SkipSubBlocks(data, pos);
                    frame++;
                }
                else if (data[pos] == 0x21)   // Extension
                {
                    if (data[pos + 1] == 0xF9)   // Graphic Control Extension：0x21 0xF9 0x04 packed delay delay trans 0x00
                    {
                        int packed = data[pos + 3];
                        if (frame < count) disposal[frame] = (packed >> 2) & 0x07;
                        pos += 8;
                    }
                    else
                    {
                        pos += 2;
                        pos = SkipSubBlocks(data, pos);
                    }
                }
                else if (data[pos] == 0x3B) break;   // Trailer
                else break;
            }
        }
        catch
        {
            // 解析失败按"不处理"累积
        }
        return disposal;
    }

    private static int SkipSubBlocks(byte[] data, int pos)
    {
        while (pos < data.Length)
        {
            int size = data[pos];
            pos += 1 + size;
            if (size == 0) break;
        }
        return pos;
    }
}

/// <summary>图集导入参数对话框：单帧尺寸/播放间隔/切间隔/maxW/maxH + 实时预览行数×列数。</summary>
public sealed class AtlasImportDialog : Form
{
    public int TileWidth = 16;
    public int TileHeight = 16;
    public int IntervalMs = 200;
    public int Spacing = 0;
    public int MaxWidth = 256;
    public int MaxHeight = 256;
    /// <summary>手动切割列数 N（0 = 自动按 MaxWidth 计算）。</summary>
    public int ForceCols;
    /// <summary>手动切割行数 M（0 = 自动按 MaxHeight 计算）。</summary>
    public int ForceRows;
    /// <summary>总切割帧数量上限（0 = 自动按 cols×rows 全部）。用于排除末尾几帧透明/无用区块。</summary>
    public int MaxTotalFrames;
    public string AtlasPngPath = "";

    private readonly PictureBox _preview = new() { SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(40, 40, 40) };
    private MemoryStream? _previewStream;   // GIF 预览需要流存活（PictureBox 逐帧解码），关闭窗体时释放
    private readonly NumericUpDown _numTileW, _numTileH, _numSpacing, _numInterval, _numMaxW, _numMaxH, _numForceCols, _numForceRows, _numMaxFrames;
    private readonly TextBox _txtPath;
    private readonly Label _lblInfo = new() { AutoSize = true, ForeColor = Color.White, MaximumSize = new Size(720, 0) };

    /// <summary>当前选中文件是否为 GIF（GIF 走逐帧提取，不适用网格切割参数）。</summary>
    private bool IsGif => AtlasPngPath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);

    public AtlasImportDialog()
    {
        Text = "导入图集（PNG 切割 / GIF 帧序列）";
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft YaHei UI", 9f);
        ClientSize = new Size(880, 560);            // 保证足够高度 + 水平分栏不会挤
        MinimumSize = new Size(880, 560);
        BackColor = Color.FromArgb(30, 30, 30);
        ForeColor = Color.White;
        MinimizeBox = false; MaximizeBox = false; ShowIcon = false;
        FormBorderStyle = FormBorderStyle.Sizable;   // 允许用户拉窗口（但有MinimumSize保底），FixedDialog + Anchor 在某些 DPI 缩放会丢内容
        // 但你之前是 FixedDialog：我们退一步用 FixedDialog + 显式 Bottom 坐标不依赖 Anchor
        // （为避免 DPI 缩放裁剪：直接把 ClientSize 设为 880 × 560 已经够大，按钮用 Anchor 还是最稳）
        FormBorderStyle = FormBorderStyle.FixedDialog;

        const int MARGIN = 16;
        const int BTN_H = 36;
        const int INFO_H = 84;
        const int FILE_ROW_H = 44;
        int btnOkW = 160, btnCxW = 96;

        // ========== 第一行：文件选择（顶栏，横跨全宽） ==========
        var lblFile = new Label
        {
            Text = "图集文件 (PNG/GIF)：",
            Left = MARGIN, Top = MARGIN + 6, Width = 120, ForeColor = Color.White,
        };
        _txtPath = new TextBox
        {
            Left = lblFile.Right, Top = MARGIN,
            Width = ClientSize.Width - lblFile.Right - MARGIN - 92 - 8,   // 留 8px gap + Browse 92
            ReadOnly = true,
            BackColor = Color.FromArgb(45, 45, 48), ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
        };
        var btnBrowse = new Button
        {
            Text = "浏览…",
            Left = _txtPath.Right + 8,
            Top = MARGIN - 2,
            Width = 92, Height = 26,
            FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(62, 62, 66), ForeColor = Color.White,
        };
        btnBrowse.FlatAppearance.BorderSize = 0;
        btnBrowse.Click += (_, _) => PickPng();
        Controls.Add(lblFile); Controls.Add(_txtPath); Controls.Add(btnBrowse);

        int midTop = lblFile.Bottom + 10;                           // 44
        int btnTop  = ClientSize.Height - MARGIN - BTN_H;           // 560-16-36 = 508
        int infoTop = btnTop - INFO_H - 8;                          // 508-84-8 = 416
        int previewBottom = infoTop - 8;                            // 408
        int midBottom = previewBottom;
        int midHeight = midBottom - midTop;

        // ========== 中部：左右分栏（左预览 / 右参数 GroupBox） ==========
        int splitX = ClientSize.Width - MARGIN - 340;               // 右栏 340 宽给 GroupBox
        // 预览（左）
        _preview.Location = new Point(MARGIN, midTop);
        _preview.Size     = new Size(splitX - MARGIN - 12, midHeight);
        Controls.Add(_preview);
        // 参数 GroupBox（右）
        var gbox = new GroupBox
        {
            Text = "切割参数",
            ForeColor = Color.FromArgb(220, 220, 220),
            Location = new Point(splitX, midTop),
            Size     = new Size(ClientSize.Width - splitX - MARGIN, midHeight),
        };
        Controls.Add(gbox);
        var tlp = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,                // 纵向一列 9 行（每个参数一行 Label + NumericUpDown），不会乱
            RowCount = 9,
            Padding = new Padding(10, 14, 10, 10),
            BackColor = Color.Transparent,
        };
        for (int i = 0; i < 9; i++) tlp.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));
        gbox.Controls.Add(tlp);

        int tRow = 0;
        void AddParam(string label, out NumericUpDown num, int def, int min, int max)
        {
            var line = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62f));
            line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));
            var lbl = new Label { Text = label, Anchor = AnchorStyles.Left | AnchorStyles.Right, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.White };
            num = new NumericUpDown { Anchor = AnchorStyles.Right, Minimum = min, Maximum = max, Value = def, Width = 110, BackColor = Color.FromArgb(45, 45, 48), ForeColor = Color.White, TextAlign = HorizontalAlignment.Left };
            num.ValueChanged += (_, _) => UpdateInfo();
            line.Controls.Add(lbl, 0, 0);
            line.Controls.Add(num, 1, 0);
            tlp.Controls.Add(line, 0, tRow++);
        }
        AddParam("切割矩形宽 (px)",        out _numTileW,    16,  1, 4096);
        AddParam("切割矩形高 (px)",        out _numTileH,    16,  1, 4096);
        AddParam("切割间隔 (px)",          out _numSpacing,  0,   0, 4096);
        AddParam("播放间隔 / 帧 (ms)",     out _numInterval, 200, 1, 600000);
        AddParam("最大切割宽度 (px)",      out _numMaxW,     256, 1, 8192);
        AddParam("最大切割高度 (px)",      out _numMaxH,     256, 1, 8192);
        AddParam("切割列数 N (0 = 自动)",  out _numForceCols, 0, 0, 256);
        AddParam("切割行数 M (0 = 自动)",  out _numForceRows, 0, 0, 256);
        AddParam("切割总帧数 (0 = 自动)",  out _numMaxFrames, 0, 0, 10000);

        // ========== 信息区（预览下方） ==========
        _lblInfo.Location = new Point(MARGIN, infoTop);
        _lblInfo.MaximumSize = new Size(splitX - MARGIN - 12, 0);
        Controls.Add(_lblInfo);

        // ========== 底部按钮：Anchor = Bottom + Right / Left 永远可见 ==========
        var btnCancel = new Button
        {
            Text = "取消",
            DialogResult = DialogResult.Cancel,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Size = new Size(btnCxW, BTN_H),
            Location = new Point(ClientSize.Width - MARGIN - btnCxW, btnTop),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(62, 62, 66), ForeColor = Color.White,
        };
        var btnOk = new Button
        {
            Text = "确认切割并导入",
            DialogResult = DialogResult.OK,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Size = new Size(btnOkW, BTN_H),
            Location = new Point(btnCancel.Left - 10 - btnOkW, btnTop),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 122, 204), ForeColor = Color.White,
        };
        btnOk.FlatAppearance.BorderSize = 0; btnCancel.FlatAppearance.BorderSize = 0;
        btnOk.Click += (_, _) =>
        {
            if (string.IsNullOrEmpty(AtlasPngPath) || !File.Exists(AtlasPngPath))
            { MessageBox.Show(this, "请先选择一个图集文件（PNG 或 GIF）。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); DialogResult = DialogResult.None; return; }
            TileWidth       = (int)_numTileW.Value;
            TileHeight      = (int)_numTileH.Value;
            IntervalMs      = (int)_numInterval.Value;
            Spacing         = (int)_numSpacing.Value;
            MaxWidth        = (int)_numMaxW.Value;
            MaxHeight       = (int)_numMaxH.Value;
            ForceCols       = (int)_numForceCols.Value;
            ForceRows       = (int)_numForceRows.Value;
            MaxTotalFrames  = (int)_numMaxFrames.Value;
        };
        Controls.Add(btnOk); Controls.Add(btnCancel);
        AcceptButton = btnOk; CancelButton = btnCancel;

        UpdateInfo();
    }

    private void PickPng()
    {
        using var ofd = new OpenFileDialog
        {
            Filter = "图集图片|*.png;*.gif|PNG 图集|*.png|GIF 动画|*.gif",
            Title = "选择图集文件（PNG 切割 / GIF 帧提取）",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        AtlasPngPath = ofd.FileName;
        _txtPath.Text = ofd.FileName;
        try
        {
            _preview.Image?.Dispose();
            _preview.Image = null;
            _previewStream?.Dispose();
            // 用 MemoryStream 保持流存活：GIF 的 PictureBox 逐帧解码需要流一直可用（PNG 同样安全）
            byte[] bytes = File.ReadAllBytes(AtlasPngPath);
            _previewStream = new MemoryStream(bytes);
            _preview.Image = Image.FromStream(_previewStream);
        }
        catch
        {
            MessageBox.Show(this, "无法读取图片：" + AtlasPngPath, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            AtlasPngPath = ""; _txtPath.Text = "";
            _preview.Image?.Dispose(); _preview.Image = null;
        }
        UpdateInfo();
    }

    private void UpdateInfo()
    {
        if (string.IsNullOrEmpty(AtlasPngPath) || !File.Exists(AtlasPngPath))
        {
            _lblInfo.Text = "请先选择一个图集文件（PNG 或 GIF）。";
            SetGifMode(false);
            return;
        }
        if (IsGif)
        {
            UpdateGifInfo();
            return;
        }
        try
        {
            using var bmp = new Bitmap(AtlasPngPath);
            int tw = (int)_numTileW.Value, th = (int)_numTileH.Value, sp = (int)_numSpacing.Value, mw = (int)_numMaxW.Value, mh = (int)_numMaxH.Value;
            int fc = (int)_numForceCols.Value, fr = (int)_numForceRows.Value;
            int mf = (int)_numMaxFrames.Value;
            int stride = tw + sp, rStride = th + sp;
            int useW = Math.Min(bmp.Width, mw);
            int useH = Math.Min(bmp.Height, mh);
            int colsAuto = Math.Max(0, (useW - tw) / stride + 1); if (colsAuto < 0) colsAuto = 0;
            int rowsAuto = Math.Max(0, (useH - th) / rStride + 1); if (rowsAuto < 0) rowsAuto = 0;
            int cols = fc > 0 ? Math.Min(fc, colsAuto) : colsAuto;
            int rows = fr > 0 ? Math.Min(fr, rowsAuto) : rowsAuto;
            int total = cols * rows;
            if (mf > 0 && mf < total) total = mf;                // 最后一步：截断总帧数（= 排除末尾透明/无用块）
            int dur = total * (int)_numInterval.Value;
            string colsTag = fc > 0 ? $"N={fc} → " : "";
            string rowsTag = fr > 0 ? $"M={fr} → " : "";
            string mfTag   = mf > 0 ? $"  （总帧数限制 {mf}：排除末尾 {cols * rows - total} 帧无用区域）" : "";
            _lblInfo.Text = $"图片尺寸：{bmp.Width}×{bmp.Height}px    →    使用切割区域：{useW}×{useH}px\n" +
                            $"自动估算可用网格：{colsAuto} 列 × {rowsAuto} 行\n" +
                            $"实际切割：{colsTag}{cols} 列  ×  {rowsTag}{rows} 行   →   共 {total} 帧{mfTag}    →   循环总时长 {dur:N0} ms";
            SetGifMode(false);
        }
        catch { _lblInfo.Text = "读取图片失败"; }
    }

    private void UpdateGifInfo()
    {
        SetGifMode(true);
        try
        {
            using var img = Image.FromFile(AtlasPngPath);
            int count = img.GetFrameCount(FrameDimension.Time);
            int[] delays = GifFrameExtractor.ReadFrameDelays(img, count);
            int mf = (int)_numMaxFrames.Value;
            int use = mf > 0 ? Math.Min(mf, count) : count;
            int total = 0;
            for (int i = 0; i < use; i++) total += delays[i];
            int min = int.MaxValue, max = 0; long sum = 0;
            for (int i = 0; i < count; i++) { min = Math.Min(min, delays[i]); max = Math.Max(max, delays[i]); sum += delays[i]; }
            int avg = count > 0 ? (int)(sum / count) : 0;
            _lblInfo.Text = $"GIF 尺寸：{img.Width}×{img.Height}px    总帧数：{count}\n" +
                            $"帧间隔：min {min}ms / avg {avg}ms / max {max}ms   （来自 GIF 元数据；「播放间隔」仅在帧缺少 delay 时兜底，导入后仍可在动画编辑器逐帧调整）\n" +
                            $"将提取前 {use} 帧 → 每帧生成 1 张 PNG 切片 + 1 个动画合成瓦片 → 循环总时长 {total:N0} ms";
        }
        catch { _lblInfo.Text = "读取 GIF 失败"; }
    }

    /// <summary>GIF 模式禁用网格切割类参数（尺寸/间隔/行列），仅保留帧数上限与播放间隔。</summary>
    private void SetGifMode(bool isGif)
    {
        foreach (var n in new[] { _numTileW, _numTileH, _numSpacing, _numMaxW, _numMaxH, _numForceCols, _numForceRows })
            n.Enabled = !isGif;
        _numInterval.Enabled = true;
        _numMaxFrames.Enabled = true;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        _preview.Image?.Dispose();
        _previewStream?.Dispose();
    }
}