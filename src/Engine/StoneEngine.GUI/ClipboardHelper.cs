using System;
using System.Runtime.InteropServices;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 通过 Win32 API 读取剪贴板 Unicode 文本。
    /// 替代 System.Windows.Forms.Clipboard（避免 UI 模块对 WinForms 的隐式依赖）。
    /// 仅支持读取（Ctrl+V 粘贴场景）；失败时安全返回空字符串。
    /// </summary>
    internal static class ClipboardHelper
    {
        private const uint CF_UNICODETEXT = 13;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetClipboardData(uint format);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        /// <summary>读取剪贴板 Unicode 文本；剪标板不可用或无文本时返回空字符串。</summary>
        public static string GetText()
        {
            if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return string.Empty;
            if (!OpenClipboard(IntPtr.Zero)) return string.Empty;
            try
            {
                IntPtr hGlobal = GetClipboardData(CF_UNICODETEXT);
                if (hGlobal == IntPtr.Zero) return string.Empty;
                IntPtr pStr = GlobalLock(hGlobal);
                if (pStr == IntPtr.Zero) return string.Empty;
                try
                {
                    return Marshal.PtrToStringUni(pStr) ?? string.Empty;
                }
                finally
                {
                    GlobalUnlock(hGlobal);
                }
            }
            finally
            {
                CloseClipboard();
            }
        }

        /// <summary>写入剪贴板 Unicode 文本（Ctrl+C 复制 / Ctrl+X 剪切场景）。失败时安全忽略。</summary>
        public static void SetText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (!OpenClipboard(IntPtr.Zero)) return;
            try
            {
                // 清空现有内容，避免与之前格式冲突
                if (!EmptyClipboard()) return;

                // 分配非托管内存存放 UTF-16 字符串（含终止符）
                byte[] data = System.Text.Encoding.Unicode.GetBytes(text + "\0");
                IntPtr hGlobal = Marshal.AllocHGlobal(data.Length);
                if (hGlobal == IntPtr.Zero) return;
                try
                {
                    Marshal.Copy(data, 0, hGlobal, data.Length);
                    // 将所有权移交给剪贴板（成功后不应再 GlobalFree）
                    if (SetClipboardData(CF_UNICODETEXT, hGlobal) == IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(hGlobal);
                    }
                }
                catch
                {
                    if (hGlobal != IntPtr.Zero) Marshal.FreeHGlobal(hGlobal);
                }
            }
            finally
            {
                CloseClipboard();
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
    }
}
