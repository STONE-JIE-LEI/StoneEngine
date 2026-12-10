using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace StoneEngine
{
    /// <summary>
    /// 游戏窗口 IME 消息拦截器。
    /// <para>
    /// 通过 <see cref="NativeWindow"/> 子类化游戏窗口，拦截 <c>WM_IME_COMPOSITION</c> 消息，
    /// 使用 <c>ImmGetCompositionStringW(GCS_RESULTSTR)</c> 提取 IME 组合结果字符串（中文），
    /// 通过 <see cref="TextReceived"/> 事件逐字符注入到 UI 文本输入链。
    /// </para>
    /// <para>
    /// <b>根因</b>：MonoGame Framework.WindowsDX 的 <c>WinFormsGameWindow</c> 仅处理
    /// <c>WM_CHAR</c> 消息触发 <c>Window.TextInput</c> 事件，不处理 IME 的
    /// <c>WM_IME_COMPOSITION</c> 消息，导致中文输入法组合的字符丢失。
    /// </para>
    /// <para>
    /// <b>双重输入防护</b>：处理 <c>GCS_RESULTSTR</c> 后直接 return（不传给
    /// <c>DefWindowProc</c>），避免 <c>DefWindowProc</c> 将结果转换为 <c>WM_IME_CHAR</c>
    /// → <c>WM_CHAR</c> 再次派发，导致同一中文字符被 <c>Window.TextInput</c> 和
    /// <see cref="TextReceived"/> 各处理一次（重复输入）。
    /// </para>
    /// </summary>
    public class IMEWindowHook : NativeWindow, IDisposable
    {
        // === Win32 消息常量 ===

        private const int WM_IME_SETCONTEXT        = 0x0281;
        private const int WM_IME_STARTCOMPOSITION    = 0x010D;
        private const int WM_IME_ENDCOMPOSITION     = 0x0110;
        private const int WM_IME_COMPOSITION         = 0x010F;
        private const int WM_IME_CHAR                = 0x0286;

        // === ImmGetCompositionString 参数标志 ===

        /// <summary>组合结果字符串（最终确认的文本）。</summary>
        private const int GCS_RESULTSTR = 0x0800;

        /// <summary>组合中字符串（尚未确认的预览文本）。</summary>
        private const int GCS_COMPSTR   = 0x0008;

        // === 组合/候选窗口定位 参数 ===

        /// <summary>组合窗口定位样式：跟随 ptCurrentPos（客户区坐标）。</summary>
        private const int CFS_POINT = 0x0002;

        /// <summary>候选窗口定位样式：跟随 ptCurrentPos。</summary>
        private const int CFS_CANDIDATEPOS = 0x0040;

        // === IME 启用/停用 参数 ===

        /// <summary>ImmAssociateContextEx：关联线程默认输入上下文（启用 IME）。</summary>
        private const int IACE_DEFAULT = 0x0010;

        /// <summary>ImmNotifyIME：合成字符串命令。</summary>
        private const int NI_COMPOSITIONSTR = 0x000D;

        /// <summary>ImmNotifyIME：完成合成（提交当前候选，应用于输入法停用前）。</summary>
        private const int CPS_COMPLETE = 0x0001;

        // === 组合/候选窗口定位 结构 ===

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
            public POINT(int x, int y) { X = x; Y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct COMPOSITIONFORM
        {
            public int dwStyle;
            public POINT ptCurrentPos;
            public RECT rcArea;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CANDIDATEFORM
        {
            public int dwIndex;
            public int dwStyle;
            public POINT ptCurrentPos;
            public RECT rcArea;
        }

        // === IMM32 P/Invoke ===

        [DllImport("imm32.dll", ExactSpelling = true)]
        private static extern IntPtr ImmGetContext(IntPtr hwnd);

        [DllImport("imm32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ImmReleaseContext(IntPtr hwnd, IntPtr himc);

        /// <summary>
        /// 获取 IME 组合字符串。
        /// <c>lpBuf</c> 为 null 时返回所需缓冲区字节数；非 null 时将数据填入并返回实际字节数。
        /// Unicode 版本：返回的缓冲区为 UTF-16LE 编码（每字符 2 字节）。
        /// </summary>
        [DllImport("imm32.dll", ExactSpelling = true)]
        private static extern int ImmGetCompositionStringW(IntPtr himc, int dwIndex, byte[] lpBuf, int dwBufLen);

        [DllImport("imm32.dll", ExactSpelling = true)]
        private static extern IntPtr ImmAssociateContextEx(IntPtr hwnd, IntPtr himc, int dwFlags);

        [DllImport("imm32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ImmNotifyIME(IntPtr himc, int dwCommand, int lParam, IntPtr wParam);

        [DllImport("imm32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ImmGetOpenStatus(IntPtr himc);

        [DllImport("imm32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ImmSetOpenStatus(IntPtr himc, bool value);

        // === 组合/候选窗口定位 P/Invoke ===

        [DllImport("imm32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ImmSetCompositionWindow(IntPtr himc, ref COMPOSITIONFORM lpCompForm);

        [DllImport("imm32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ImmSetCandidateWindow(IntPtr himc, ref CANDIDATEFORM lpCandidate);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetCaretPos(int x, int y);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateCaret(IntPtr hwnd, IntPtr hbm, int nWidth, int nHeight);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowCaret(IntPtr hwnd);

        // === 字段 ===

        /// <summary>
        /// IME 组合结果字符到达事件。
        /// 每个中文字符（或多个）通过此事件逐个上抛，由 <see cref="StoneEngine.GUI.Desktop"/>
        /// 订阅并走与 <c>Window.TextInput</c> 相同的 <c>OnKeyPress</c> 派发路径。
        /// </summary>
        public event EventHandler<char> TextReceived;

        /// <summary>
        /// IME 组合状态变化事件。
        /// <c>true</c> = 组合开始（用户正在输入拼音/五笔编码，尚未选字）；
        /// <c>false</c> = 组合结束（已选字或取消）。
        /// 可用于控制 UI 光标闪烁暂停等。
        /// </summary>
        public event EventHandler<bool> CompositionStateChanged;

        /// <summary>
        /// 组合/候选窗口定位来源：返回当前文本光标的<b>窗口客户区坐标</b>（像素）。
        /// 返回 <c>null</c> 表示当前无输入目标，沿用系统默认定位。
        /// 由 GUI 层（Desktop）在调用 <see cref="Attach"/> 后注入，用于让输入法候选框跟随文本框光标。
        /// </summary>
        public Func<System.Drawing.Point?> CompositionPositionProvider { get; set; }

        /// <summary>是否已创建隐藏的系统 caret（用于部分只跟随系统光标的 TSF/现代输入法）。</summary>
        private bool _caretCreated;

        /// <summary>当前是否已启用 IME（避免每次状态未变化时重复下发）。</summary>
        private bool _imeEnabled;

        /// <summary>当前 IME 启用状态（只读），供 Desktop 重挂时保存/恢复，避免重挂导致状态抖动。</summary>
        public bool IsEnabled => _imeEnabled;

        // === 生命周期 ===

        private bool _disposed;
        private bool _attached;

        /// <summary>
        /// 子类化指定窗口句柄，开始拦截 IME 消息，并确保该窗口具备可用的 IME 输入上下文。
        /// 须在游戏窗口句柄就绪后调用（<c>EngineGame.Initialize</c> 之后）。
        /// </summary>
        /// <param name="hwnd">游戏窗口句柄（<c>Window.Handle</c>）。</param>
        /// <param name="preserveEnabled">是否保留当前 IME 启用状态语义，不强制认为 IME 已启用。
        /// 用于启动期重挂或句柄变更重挂：true 表示 <see cref="IsEnabled"/> 由调用方按重挂前状态再恢复，
        /// 避免 Attach 强制视为启用后再被 DisableIme 高频解除关联导致的输入法图标闪烁。</param>
        public void Attach(IntPtr hwnd, bool preserveEnabled = false)
        {
            if (hwnd == IntPtr.Zero)
                throw new ArgumentException("窗口句柄不能为零。", nameof(hwnd));
            AssignHandle(hwnd);
            _attached = true;
            _caretCreated = false;
            EnsureImc(hwnd);
            if (preserveEnabled)
            {
                // 保留状态语义：调用方将在 Attach 之后按"重挂前"状态显式调用 EnableIme/DisableIme，
                // 这里置 false 让后续 EnableIme/DisableIme 的幂等判断可正确下发。
                _imeEnabled = false;
            }
            else
            {
                // 首次挂载：EnsureImc 已确保窗口关联 IMC，视为"已启用"，
                // 随后 UpdateImeEnableState 在无输入焦点时会 DisableIme，
                // 保证启动即停用、玩家操作不弹候选框。
                _imeEnabled = true;
            }
        }

        /// <summary>
        /// 解除窗口子类化，停止拦截消息。
        /// </summary>
        public void Detach()
        {
            if (_attached)
            {
                ReleaseHandle();
                _attached = false;
            }
        }

        /// <summary>
        /// 确保窗口关联了活动的 IME 输入上下文（关联线程默认上下文并强制打开）。
        /// 若窗口尚无上下文则用 <c>ImmAssociateContextEx(IACE_DEFAULT)</c> 关联线程默认 IMC；
        /// 上下文存在但关闭时强制打开，保证 IME 组合流程可发起。
        /// </summary>
        private void EnsureImc(IntPtr hwnd)
        {
            IntPtr imc = ImmGetContext(hwnd);
            if (imc == IntPtr.Zero)
            {
                // 无已关联上下文：关联线程默认输入上下文（不创建、不持有自有 IMC，避免生命周期复杂化）
                ImmAssociateContextEx(hwnd, IntPtr.Zero, IACE_DEFAULT);
                imc = ImmGetContext(hwnd);
                if (imc == IntPtr.Zero) return;
            }
            if (!ImmGetOpenStatus(imc))
            {
                ImmSetOpenStatus(imc, true);
            }
            ImmReleaseContext(hwnd, imc);
        }

        /// <summary>
        /// 启用输入法（进入文本输入状态时调用）。
        /// 关联线程默认输入上下文并确保其打开，使该窗口可响应 IME 合成消息与候选框。
        /// 幂等：仅当输入法当前处于停用状态时才实际下发。
        /// </summary>
        public void EnableIme()
        {
            if (!_attached) return;
            if (_imeEnabled) return;
            IntPtr hwnd = Handle;
            if (hwnd == IntPtr.Zero) return;

            // 启用：关联线程默认输入上下文
            ImmAssociateContextEx(hwnd, IntPtr.Zero, IACE_DEFAULT);
            IntPtr imc = ImmGetContext(hwnd);
            if (imc != IntPtr.Zero)
            {
                if (!ImmGetOpenStatus(imc)) ImmSetOpenStatus(imc, true);
                ImmReleaseContext(hwnd, imc);
            }
            _imeEnabled = true;
        }

        /// <summary>
        /// 停用输入法（退出文本输入状态时调用）。
        /// 先提交进行中的合成，再<b>解除</b>窗口的输入上下文关联（<c>ImmAssociateContextEx(hwnd,NULL,0)</c>），
        /// 使现代 TSF 输入法（如微软拼音）彻底不再弹候选词框，也无需玩家手动切换英文输入法。
        /// 幂等：仅当输入法当前处于启用状态时才实际下发。
        /// </summary>
        public void DisableIme()
        {
            if (!_attached) return;
            if (!_imeEnabled) return;
            IntPtr hwnd = Handle;
            if (hwnd == IntPtr.Zero) return;

            IntPtr imc = ImmGetContext(hwnd);
            if (imc != IntPtr.Zero)
            {
                // 结束当前合成，避免停用瞬间残留候选框
                ImmNotifyIME(imc, NI_COMPOSITIONSTR, CPS_COMPLETE, IntPtr.Zero);
                ImmReleaseContext(hwnd, imc);
            }
            // 关键：解除关联以真正停用（ImmSetOpenStatus(false) 对现代 TSF 输入法无效）
            ImmAssociateContextEx(hwnd, IntPtr.Zero, 0);
            _imeEnabled = false;
        }

        /// <summary>
        /// 将输入法组合/候选窗口定位到当前文本光标处。
        /// <para>
        /// 组合窗口、候选窗口、系统 caret（部分现代 TSF 输入法只跟随系统光标）
        /// 三管齐下，覆盖传统 IMM 与 TSF 两类输入法的定位逻辑，解决候选框固定出现在
        /// 屏幕左上角 (0,0) 的问题。所有坐标均为窗口客户区坐标。
        /// </para>
        /// </summary>
        public void UpdateCompositionWindow()
        {
            if (!_attached || CompositionPositionProvider == null) return;

            var source = CompositionPositionProvider();
            if (source == null || !source.HasValue)
            {
                // 无输入目标：不擅自移动 IME 窗口
                return;
            }
            var pt = source.Value;
            int x = pt.X;
            int y = pt.Y;

            IntPtr hwnd = Handle;
            if (hwnd == IntPtr.Zero) return;

            IntPtr himc = ImmGetContext(hwnd);
            if (himc == IntPtr.Zero) return;

            try
            {
                var compForm = new COMPOSITIONFORM
                {
                    dwStyle = CFS_POINT,
                    ptCurrentPos = new POINT(x, y),
                };
                ImmSetCompositionWindow(himc, ref compForm);

                var candForm = new CANDIDATEFORM
                {
                    dwIndex = 0,
                    dwStyle = CFS_CANDIDATEPOS,
                    ptCurrentPos = new POINT(x, y),
                };
                ImmSetCandidateWindow(himc, ref candForm);

                // 部分现代 TSF 输入法（微软拼音等）的候选框位置只跟随系统光标：
                // 需要创建并定位一个系统 caret（先建后 Show，0 尺寸不影响既有 UI 自绘光标）
                if (!_caretCreated)
                {
                    CreateCaret(hwnd, IntPtr.Zero, 0, 0);
                    ShowCaret(hwnd);
                    _caretCreated = true;
                }
                SetCaretPos(x, y);
            }
            finally
            {
                ImmReleaseContext(hwnd, himc);
            }
        }

        // === 核心：WndProc 拦截 ===

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_IME_STARTCOMPOSITION:
                    // IME 组合开始：通知 UI，并把组合/候选窗口定位到文本光标处
                    UpdateCompositionWindow();
                    CompositionStateChanged?.Invoke(this, true);
                    // 不拦截，让 DefWindowProc 处理 IME 组合窗口的默认行为
                    break;

                case WM_IME_ENDCOMPOSITION:
                    // IME 组合结束
                    CompositionStateChanged?.Invoke(this, false);
                    break;

                case WM_IME_COMPOSITION:
                    // 组合过程中光标随拼音扩展可能移动，每帧重定位候选/组合窗口
                    UpdateCompositionWindow();

                    // lParam 中的标志指示哪些组合数据可用
                    long lParam = m.LParam.ToInt64();

                    if ((lParam & GCS_RESULTSTR) != 0)
                    {
                        // 组合结果字符串可用：提取最终确认的中文
                        string result = GetCompositionResultString(m.HWnd);
                        if (!string.IsNullOrEmpty(result))
                        {
                            foreach (char c in result)
                            {
                                TextReceived?.Invoke(this, c);
                            }
                        }
                        // ★ 关键：不传给 DefWindowProc，避免它将结果转换为
                        // WM_IME_CHAR → WM_CHAR 再次派发（导致重复输入）
                        return;
                    }
                    // GCS_RESULTSTR 未设置但可能有 GCS_COMPSTR（组合预览）等
                    // 让 DefWindowProc 正常处理组合预览窗口
                    break;

                case WM_IME_CHAR:
                    // 降级兼容：某些 IME 直接发 WM_IME_CHAR 而非 WM_IME_COMPOSITION
                    // wParam 低 16 位为 Unicode 字符
                    int charValue = m.WParam.ToInt32() & 0xFFFF;
                    if (charValue > 0)
                    {
                        TextReceived?.Invoke(this, (char)charValue);
                        // ★ 拦截，不传给 DefWindowProc（避免 WM_CHAR 重复）
                        return;
                    }
                    break;
            }

            // 未拦截的消息正常转发给 MonoGame 的 WndProc
            base.WndProc(ref m);
        }

        // === 提取 GCS_RESULTSTR ===

        /// <summary>
        /// 从 IME 上下文中提取组合结果字符串（UTF-16 Unicode）。
        /// </summary>
        /// <param name="hwnd">窗口句柄。</param>
        /// <returns>组合结果字符串；无数据时返回 null。</returns>
        private string GetCompositionResultString(IntPtr hwnd)
        {
            IntPtr himc = ImmGetContext(hwnd);
            if (himc == IntPtr.Zero)
                return null;

            try
            {
                // 第一次调用：lpBuf=null，查询所需缓冲区大小（字节数）
                int byteLen = ImmGetCompositionStringW(himc, GCS_RESULTSTR, null, 0);
                if (byteLen <= 0)
                    return null;

                // 第二次调用：填充缓冲区
                byte[] buffer = new byte[byteLen];
                int copied = ImmGetCompositionStringW(himc, GCS_RESULTSTR, buffer, byteLen);
                if (copied <= 0)
                    return null;

                // UTF-16LE → .NET string
                return Encoding.Unicode.GetString(buffer, 0, copied);
            }
            finally
            {
                ImmReleaseContext(hwnd, himc);
            }
        }

        // === IDisposable ===

        public void Dispose()
        {
            if (_disposed) return;
            Detach();
            _disposed = true;
            GC.SuppressFinalize(this);
        }

        ~IMEWindowHook()
        {
            Dispose();
        }
    }
}
