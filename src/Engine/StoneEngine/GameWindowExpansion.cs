using Microsoft.Xna.Framework;
using Windows.Win32.Foundation;
using Windows.Win32;

namespace StoneEngine
{
    /// <summary>
    /// <see cref="GameWindow"/> 的 Win32 便捷扩展。
    /// </summary>
    public static class GameWindowExpansion
    {
        /// <summary>
        /// 判断游戏窗口是否为「焦点窗口」：要求前台窗口与鼠标悬停窗口均为本游戏窗口。
        /// 常用于滚轮/键盘输入前判断鼠标是否确实悬停在本窗口内，避免窗口失焦时误响应。
        /// </summary>
        /// <param name="gameWindow">游戏窗口。</param>
        /// <returns>是焦点窗口返回 true。</returns>
        public static bool IsFocalWindow(this GameWindow gameWindow)
        {
            nint focalWindowHwnd = PInvoke.GetForegroundWindow();
            PInvoke.GetCursorPos(out System.Drawing.Point point);
            nint hwndUnderCursor = PInvoke.WindowFromPoint(point);
            return focalWindowHwnd == gameWindow.Handle && hwndUnderCursor == gameWindow.Handle;
        }
    }
}
