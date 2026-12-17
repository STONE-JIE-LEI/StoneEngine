using System;
using System.IO;
using System.Runtime.InteropServices;
using StoneEngine.Core;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 给编辑器主窗口设置 StoneEngine Logo 图标（大/小图标，窗口标题栏与任务栏生效）。
    /// <para>
    /// 编辑器的 exe 图标由 csproj 的 <c>ApplicationIcon</c> 嵌入（资源管理器/快捷方式使用）；
    /// 这里解决运行中的窗口标题栏/任务栏图标。优先加载输出目录 Resources 下的
    /// <c>stone_engine_logo_icon.ico</c>；缺失时回退提取当前 exe 内嵌图标。
    /// </para>
    /// </summary>
    internal static class EditorWindowIcon
    {
        private const uint IMAGE_ICON = 1;
        private const uint LR_LOADFROMFILE = 0x00000010;
        private const uint WM_SETICON = 0x0080;
        private const int ICON_SMALL = 0;
        private const int ICON_BIG = 1;

        // 句柄由窗口持有；保留静态引用避免误释放（进程退出时由系统回收）。
        private static IntPtr _bigIcon;
        private static IntPtr _smallIcon;

        /// <summary>给指定窗口句柄设置图标；返回是否至少设置了大图标或小图标。</summary>
        public static bool Apply(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                DebugLog.Info("[图标] 编辑器窗口句柄尚未就绪，跳过窗口图标设置。");
                return false;
            }

            try
            {
                IntPtr big = IntPtr.Zero;
                IntPtr small = IntPtr.Zero;
                string path = EditorFileIconCatalog.AppIconPath;
                if (File.Exists(path))
                {
                    big = LoadImage(IntPtr.Zero, path, IMAGE_ICON, 32, 32, LR_LOADFROMFILE);
                    small = LoadImage(IntPtr.Zero, path, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);
                }

                if (big == IntPtr.Zero && small == IntPtr.Zero)
                {
                    // 资源未复制到输出目录时，直接取编辑器 exe 的 ApplicationIcon。
                    string? exe = Environment.ProcessPath;
                    if (!string.IsNullOrEmpty(exe))
                        ExtractIconEx(exe, 0, out big, out small, 1);
                }

                if (big == IntPtr.Zero && small == IntPtr.Zero)
                {
                    DebugLog.Warn("[图标] 未找到编辑器窗口图标资源（Resources/stone_engine_logo_icon.ico）且 exe 未嵌入图标。");
                    return false;
                }

                if (big != IntPtr.Zero)
                {
                    SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_BIG, big);
                    _bigIcon = big;
                }
                if (small != IntPtr.Zero)
                {
                    SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_SMALL, small);
                    _smallIcon = small;
                }
                Console.WriteLine($"[图标] 已应用编辑器窗口图标：big={(big != IntPtr.Zero ? "32" : "-")} small={(small != IntPtr.Zero ? "16" : "-")}（{path}）");
                return true;
            }
            catch (Exception ex)
            {
                DebugLog.Warn($"[图标] 应用编辑器窗口图标失败：{ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ExtractIconEx(string lpszFile, int nIconIndex,
            out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIcons);
    }
}
