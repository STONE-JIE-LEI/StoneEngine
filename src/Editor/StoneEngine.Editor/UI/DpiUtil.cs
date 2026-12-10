using System;
using System.Runtime.InteropServices;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 窗口 DPI 检测（Win32 <c>GetDpiForWindow</c>）+ 纯函数换算。
    /// <para>
    /// ★ 编辑器窗口跨显示器移动时 DPI 会变化：字体按 <see cref="ScaleFromDpi"/> 放大
    /// （<c>ImGuiSystem.UiScale</c>），视口 RT/面板尺寸随 ClientBounds 自动变化，
    /// UI 的 ⌈表面/指针⌋ 同步走 <c>EditorApp.SyncGuiHost</c>。
    /// </para>
    /// </summary>
    public static class DpiUtil
    {
        /// <summary>Windows 默认 DPI（96 = 100%）。</summary>
        public const int DefaultDpi = 96;

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        /// <summary>读取窗口 DPI（失败/无窗口回退 96）。</summary>
        public static int GetWindowDpi(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return DefaultDpi;
            try
            {
                uint dpi = GetDpiForWindow(hwnd);
                return dpi == 0 ? DefaultDpi : (int)dpi;
            }
            catch
            {
                return DefaultDpi;
            }
        }

        /// <summary>DPI → 缩放倍数（钳制到 0.5–4，避免异常 DPI 把 UI 拉爆）。</summary>
        public static float ScaleFromDpi(int dpi)
            => Math.Clamp((dpi <= 0 ? DefaultDpi : dpi) / (float)DefaultDpi, 0.5f, 4f);

        /// <summary>人类可读描述（日志/状态栏）。</summary>
        public static string Describe(int dpi)
        {
            int safe = dpi <= 0 ? DefaultDpi : dpi;
            return $"{safe} DPI（{ScaleFromDpi(safe) * 100f:0}%）";
        }

        /// <summary>是否为高 DPI（&gt; 96）。</summary>
        public static bool IsHighDpi(int dpi) => dpi > DefaultDpi;
    }
}
