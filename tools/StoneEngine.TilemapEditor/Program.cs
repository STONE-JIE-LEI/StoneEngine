using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using StoneEngine.TilemapEditor.IO;
using StoneEngine.TilemapEditor.UI;

namespace StoneEngine.TilemapEditor;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // 无 GUI 导出模式（CI / 控制台验证用；不弹窗、不需要图形环境）：
        //   StoneEngine.TilemapEditor.exe --export <map.xml> <out.setmx>
        // 退出码 0=成功 / 1=失败；状态（含异常全文）写入 <out.setmx>.log。
        // 说明：本程序是 WinExe，stdout 不一定挂在控制台上，故状态落文件而非控制台。
        if (args.Length >= 3 && (args[0] == "--export" || args[0] == "-e"))
            return RunHeadlessExport(args[1], args[2]);

        EnsureSampleTextures();

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }

    /// <summary>
    ///  无 GUI 导出：加载 .xml → 导出 .setmx。与菜单「导出 .setmx」走完全相同的
    ///  <see cref="SetmxExporter.Export"/> 路径，因此可用于回归验证该链路。
    /// </summary>
    private static int RunHeadlessExport(string xmlPath, string setmxPath)
    {
        string logPath = setmxPath + ".log";
        try
        {
            var map = TileMapXmlSerializer.Load(xmlPath);
            SetmxExporter.Export(map, xmlPath, setmxPath);
            long size = new FileInfo(setmxPath).Length;
            // 告警（如"v5 整图格式承载不了图层 ↔ 瓦片集绑定"）一并落日志：这是导出链路上
            // 唯一可见的通道（WinExe 的 stdout 不一定挂在控制台上）。
            string warn = SetmxExporter.LastWarnings.Count == 0
                ? ""
                : Environment.NewLine + string.Join(Environment.NewLine, SetmxExporter.LastWarnings);
            File.WriteAllText(logPath, $"OK layers={map.Layers.Count} bytes={size}{warn}{Environment.NewLine}");
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(logPath, "FAIL " + ex + Environment.NewLine);
            return 1;
        }
    }

    /// <summary>
    ///  若 textures/ 目录不存在或为空，生成 16 张 16×16 像素占位 PNG（彩色方块 + 序号）。
    /// </summary>
    private static void EnsureSampleTextures()
    {
        string texturesDir = Path.Combine(AppContext.BaseDirectory, "textures");
        if (Directory.Exists(texturesDir))
        {
            if (Directory.EnumerateFiles(texturesDir, "*.png", SearchOption.TopDirectoryOnly).Any())
                return;
        }
        else
        {
            Directory.CreateDirectory(texturesDir);
        }

        const int tile = 16;
        for (int i = 1; i <= 16; i++)
        {
            string path = Path.Combine(texturesDir, "tile_" + i.ToString("D4") + ".png");
            using var bmp = new Bitmap(tile, tile, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float hue = (i - 1) * (360f / 16f);
            Color fill = HsvToColor(hue, 0.55f, 0.85f);
            using var brush = new SolidBrush(fill);
            g.FillRectangle(brush, 0, 0, tile, tile);

            using var pen = new Pen(Color.FromArgb(80, 0, 0, 0), 1f);
            g.DrawRectangle(pen, 0, 0, tile - 1, tile - 1);

            using var font = new Font("Consolas", 6f, FontStyle.Bold);
            string num = i.ToString();
            var sf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };
            g.DrawString(num, font, Brushes.Black, new RectangleF(0, 0, tile, tile), sf);

            bmp.Save(path, ImageFormat.Png);
        }
    }

    private static Color HsvToColor(float h, float s, float v)
    {
        h = (h % 360f + 360f) % 360f;
        float c = v * s;
        float x = c * (1 - Math.Abs((h / 60f) % 2 - 1));
        float m = v - c;
        float r, g, b;
        if (h < 60f) { r = c; g = x; b = 0; }
        else if (h < 120f) { r = x; g = c; b = 0; }
        else if (h < 180f) { r = 0; g = c; b = x; }
        else if (h < 240f) { r = 0; g = x; b = c; }
        else if (h < 300f) { r = x; g = 0; b = c; }
        else { r = c; g = 0; b = x; }
        return Color.FromArgb(
            (int)((r + m) * 255),
            (int)((g + m) * 255),
            (int)((b + m) * 255));
    }
}
