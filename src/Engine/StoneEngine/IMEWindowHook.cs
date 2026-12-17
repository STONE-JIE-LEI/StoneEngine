using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace StoneEngine
{
    /// <summary>
    /// 窗口 IME 消息拦截器（<b>进程内共享</b>，同一窗口只子类化一次）。
    /// <para>
    /// 通过 <see cref="NativeWindow"/> 子类化游戏窗口，拦截 <c>WM_IME_COMPOSITION</c> 消息，
    /// 使用 <c>ImmGetCompositionStringW(GCS_RESULTSTR)</c> 提取 IME 组合结果字符串（中文），
    /// 再按"当前持有文本输入焦点的消费者"逐字符派发给对应的 UI 子系统
    /// （GUI <c>Desktop</c> / ImGui）。每个消费者通过
    /// <see cref="RegisterConsumer"/> 注册自己的"是否需要文本输入"判定与回传回调。
    /// </para>
    /// <para>
    /// <b>根因</b>：MonoGame Framework.WindowsDX 的 <c>WinFormsGameWindow</c> 仅处理
    /// <c>WM_CHAR</c> 消息触发 <c>Window.TextInput</c> 事件，不处理 IME 的
    /// <c>WM_IME_COMPOSITION</c> 消息，导致中文输入法组合的字符丢失。
    /// </para>
    /// <para>
    /// <b>为什么必须是共享实例</b>：多个 <see cref="NativeWindow"/> 子类化同一窗口会互相覆盖
    /// WndProc 链；而且旧实现由每个 GUI <c>Desktop</c> 各自在每帧
    /// 按自己的焦点调用 <c>ImmAssociateContextEx</c> 启停窗口级 IME —— 编辑器里一旦有 GUI 桌面，
    /// 它会在 ImGui 文本框获得焦点时把整个窗口的输入法上下文解除关联，导致 ImGui 无法输入中文。
    /// 现在窗口级 IME 状态由本类对<b>所有消费者需求取并集</b>统一决策，消息也只投递给
    /// 最近获得文本输入焦点的消费者，避免重复输入。
    /// </para>
    /// </summary>
    public sealed class IMEWindowHook : NativeWindow, IDisposable
    {
        // === Win32 消息常量 ===

        private const int WM_IME_SETCONTEXT        = 0x0281;
        private const int WM_IME_STARTCOMPOSITION = 0x010D;
        private const int WM_IME_ENDCOMPOSITION   = 0x0110;
        private const int WM_IME_COMPOSITION      = 0x010F;
        private const int WM_IME_CHAR             = 0x0286;
        private const int WM_DROPFILES            = 0x0233;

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
        private static extern int ImmGetCompositionStringW(IntPtr himc, int dwIndex, byte[]? lpBuf, int dwBufLen);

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

        // === 外部文件拖放（资源管理器 → 编辑器窗口）===

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern void DragAcceptFiles(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fAccept);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "DragQueryFileW", ExactSpelling = true)]
        private static extern uint DragQueryFileW(IntPtr hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

        [DllImport("shell32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DragQueryPoint(IntPtr hDrop, out POINT pt);

        [DllImport("shell32.dll")]
        private static extern void DragFinish(IntPtr hDrop);

        /// <summary>
        /// 外部窗口（资源管理器等）把文件拖入游戏窗口时触发。
        /// 路径为文件绝对路径；Point 为窗口客户区坐标（像素）。
        /// </summary>
        public event Action<string[], System.Drawing.Point>? FilesDropped;

        // === 启动期重挂参数 ===

        /// <summary>启动期 IME 钩子重挂总次数（兜底：MonoGame 完成 WndProc 子类化链后才可用）。</summary>
        private const int IME_INITIAL_REATTACH_TOTAL = 20;
        /// <summary>启动期两次重挂之间的帧间隔（降频因子）。</summary>
        private const int IME_INITIAL_REATTACH_INTERVAL = 6;

        // === 进程共享实例 ===

        private static readonly object s_sharedGate = new object();
        private static IMEWindowHook? s_shared;

        /// <summary>
        /// 进程内共享的 IME 钩子。所有需要中文输入的 UI 子系统（GUI 桌面 / ImGui）
        /// 都应从这里取得实例并通过 <see cref="RegisterConsumer"/> 注册，<b>不要</b>各自 new。
        /// </summary>
        public static IMEWindowHook Shared
        {
            get
            {
                lock (s_sharedGate)
                {
                    return s_shared ??= new IMEWindowHook();
                }
            }
        }

        /// <summary>IME 消费者：一个 UI 子系统（GUI Desktop / ImGui）的输入焦点与回传通道。</summary>
        public sealed class Consumer : IDisposable
        {
            private IMEWindowHook? _hook;

            internal Consumer(IMEWindowHook hook, string name, Func<bool> wantsIme, Action<char> onText,
                Func<System.Drawing.Point?>? compositionPosition)
            {
                _hook = hook;
                Name = name;
                WantsIme = wantsIme;
                OnText = onText;
                CompositionPosition = compositionPosition;
            }

            /// <summary>消费者名称（诊断用）。</summary>
            public string Name { get; }

            internal Func<bool> WantsIme { get; }
            internal Action<char> OnText { get; }
            internal Func<System.Drawing.Point?>? CompositionPosition { get; }

            /// <summary>最近一次评估出的"是否想要文本输入"。</summary>
            internal bool WasWanted;
            /// <summary>最近一次从"不想要"变为"想要"时的序号，用于多消费者间的焦点归属仲裁。</summary>
            internal long ActivationOrder;

            /// <summary>注销消费者（幂等）。最后一个消费者注销时窗口 IME 钩子会解除子类化。</summary>
            public void Dispose()
            {
                IMEWindowHook? hook = System.Threading.Interlocked.Exchange(ref _hook, null);
                hook?.RemoveConsumer(this);
            }
        }

        // === 实例状态 ===

        private readonly object _gate = new object();
        private readonly List<Consumer> _consumers = new List<Consumer>();
        private Consumer? _currentOwner;
        private long _activationCounter;

        private bool _attached;
        private IntPtr _attachedHandle;
        private bool _disposed;
        private bool _caretCreated;
        private bool _imeEnabled;
        private long _startupReattachCount;
        private int _startupFrameCounter;

        private IMEWindowHook()
        {
        }

        /// <summary>当前 IME 启用状态（只读，诊断/自检用）。</summary>
        public bool IsEnabled
        {
            get { lock (_gate) return _imeEnabled; }
        }

        /// <summary>当前窗口是否已成功挂上钩子（只读，诊断/自检用）。</summary>
        public bool IsAttached
        {
            get { lock (_gate) return _attached; }
        }

        /// <summary>当前持有 IME 文本输入焦点的消费者名称（null = 无；诊断/自检用）。</summary>
        public string? CurrentOwnerName
        {
            get { lock (_gate) return _currentOwner?.Name; }
        }

        // === 消费者注册 ===

        /// <summary>
        /// 注册一个 IME 消费者。
        /// </summary>
        /// <param name="name">消费者名称（诊断/日志用）。</param>
        /// <param name="wantsIme">该消费者当前是否想要文本输入（每帧评估；应无副作用、可随时调用）。</param>
        /// <param name="onText">IME 确认字符的回传回调（每个 UTF-16 字符调用一次）。</param>
        /// <param name="compositionPosition">IME 组合/候选窗口定位来源（窗口客户区坐标；可为 null）。</param>
        public Consumer RegisterConsumer(string name, Func<bool> wantsIme, Action<char> onText,
            Func<System.Drawing.Point?>? compositionPosition = null)
        {
            if (wantsIme == null) throw new ArgumentNullException(nameof(wantsIme));
            if (onText == null) throw new ArgumentNullException(nameof(onText));
            var consumer = new Consumer(this, name ?? string.Empty, wantsIme, onText, compositionPosition);
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(IMEWindowHook));
                _consumers.Add(consumer);
            }
            return consumer;
        }

        private void RemoveConsumer(Consumer consumer)
        {
            lock (_gate)
            {
                if (!_consumers.Remove(consumer)) return;
                if (ReferenceEquals(_currentOwner, consumer)) _currentOwner = null;
                if (_consumers.Count == 0)
                {
                    // 最后一个消费者离开：停止拦截并停用 IME，避免污染其他窗口/后续 UI。
                    DisableIme();
                    DetachWindowLocked();
                }
            }
        }

        // === 每帧驱动 ===

        /// <summary>
        /// 每帧调用一次（GUI 桌面 Update 末尾 / ImGui 帧末）：
        /// 维护窗口子类化（含启动期重挂兜底）、按所有消费者的需求并集启停 IME、
        /// 并让组合/候选窗口贴合当前输入光标。
        /// 幂等：多个消费者在同一帧重复调用没有副作用。
        /// </summary>
        /// <param name="hwnd">游戏窗口句柄（<c>Window.Handle</c>）。</param>
        public void UpdateState(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || _disposed) return;
            lock (_gate)
            {
                EnsureAttachedLocked(hwnd);
                EvaluateConsumersLocked();
                UpdateCompositionWindowLocked();
            }
        }

        /// <summary>
        /// 强制重新子类化到指定窗口句柄（焦点切换/窗口重建时调用）。
        /// 保留窗口级 IME 启用状态，避免输入法图标反复闪。
        /// </summary>
        public void ForceReattach(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || _disposed) return;
            lock (_gate)
            {
                AttachWindowLocked(hwnd);
                EvaluateConsumersLocked();
                UpdateCompositionWindowLocked();
            }
        }

        private void EnsureAttachedLocked(IntPtr hwnd)
        {
            if (!_attached || _attachedHandle != hwnd)
            {
                AttachWindowLocked(hwnd);
                _startupReattachCount = 0;
                _startupFrameCounter = 0;
                return;
            }

            // 启动期兜底：MonoGame 在窗口展示早期才完成自身 WndProc 子类化链，
            // 首次挂载可能落在尚未就绪的链上；限频重挂若干次直到链稳定。
            if (_startupReattachCount < IME_INITIAL_REATTACH_TOTAL)
            {
                _startupFrameCounter++;
                if (_startupFrameCounter >= IME_INITIAL_REATTACH_INTERVAL)
                {
                    _startupFrameCounter = 0;
                    _startupReattachCount++;
                    AttachWindowLocked(hwnd);
                }
            }
        }

        private void AttachWindowLocked(IntPtr hwnd)
        {
            bool wasEnabled = _attached && _imeEnabled;

            if (_attached)
            {
                if (_attachedHandle != IntPtr.Zero)
                {
                    try { DragAcceptFiles(_attachedHandle, false); } catch { }
                }
                try { ReleaseHandle(); }
                catch { /* 旧句柄可能已销毁：忽略释放失败 */ }
                _attached = false;
                _attachedHandle = IntPtr.Zero;
            }

            AssignHandle(hwnd);
            // 接受资源管理器文件拖放（WM_DROPFILES）。失败不影响 IME 主流程。
            try { DragAcceptFiles(hwnd, true); } catch { }
            _attached = true;
            _attachedHandle = hwnd;
            _caretCreated = false;

            // 关联并打开窗口的 IME 上下文，保证组合流程可发起。
            EnsureImc(hwnd);
            _imeEnabled = true;
            if (!wasEnabled)
            {
                // 新挂载默认先停用（旧实现由 Desktop 首帧立刻停用，避免启动即弹候选框）；
                // 随后 EvaluateConsumersLocked 会按所有消费者的需求并集重新开启。
                DisableIme();
            }
        }

        private void DetachWindowLocked()
        {
            if (!_attached) return;
            if (_attachedHandle != IntPtr.Zero)
            {
                try { DragAcceptFiles(_attachedHandle, false); } catch { }
            }
            try { ReleaseHandle(); }
            catch { /* 窗口可能已销毁 */ }
            _attached = false;
            _attachedHandle = IntPtr.Zero;
            _caretCreated = false;
        }

        /// <summary>
        /// 评估所有消费者的输入需求：
        /// <list type="bullet">
        /// <item>任一消费者需要文本输入 ⇒ 启用窗口 IME；都不需要 ⇒ 停用（避免游戏操作时弹候选框）；</item>
        /// <item>多个消费者同时需要时，按"最近一次获得文本输入焦点"仲裁唯一的文本归属者。</item>
        /// </list>
        /// </summary>
        private void EvaluateConsumersLocked()
        {
            bool any = false;
            Consumer? owner = null;

            foreach (Consumer consumer in _consumers)
            {
                bool wants = false;
                try { wants = consumer.WantsIme(); }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("[IME] 消费者焦点判定失败（" + consumer.Name + "）：" + ex.Message);
                }

                if (wants && !consumer.WasWanted)
                    consumer.ActivationOrder = ++_activationCounter;
                consumer.WasWanted = wants;

                if (!wants) continue;
                any = true;
                if (owner == null || consumer.ActivationOrder >= owner.ActivationOrder)
                    owner = consumer;
            }

            _currentOwner = owner;

            if (any) EnableIme();
            else DisableIme();
        }

        // === IME 启用/停用 ===

        /// <summary>确保窗口关联了活动的 IME 输入上下文（关联线程默认上下文并强制打开）。</summary>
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
        /// 启用输入法：关联线程默认输入上下文并确保其打开，使该窗口可响应 IME 组合消息与候选框。
        /// 幂等：仅当输入法当前处于停用状态时才实际下发。
        /// </summary>
        private void EnableIme()
        {
            if (!_attached) return;
            if (_imeEnabled) return;
            IntPtr hwnd = _attachedHandle;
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
        /// 停用输入法：先提交进行中的合成，再<b>解除</b>窗口的输入上下文关联
        /// （<c>ImmAssociateContextEx(hwnd,NULL,0)</c>），使现代 TSF 输入法（如微软拼音）
        /// 彻底不再弹候选词框。幂等：仅当输入法当前处于启用状态时才实际下发。
        /// </summary>
        private void DisableIme()
        {
            if (!_attached) return;
            if (!_imeEnabled) return;
            IntPtr hwnd = _attachedHandle;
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

        // === 组合/候选窗口定位 ===

        /// <summary>将组合/候选窗口定位到当前 IME 归属消费者给出的文本光标处（客户区坐标）。</summary>
        public void UpdateCompositionWindow()
        {
            if (_disposed) return;
            lock (_gate) UpdateCompositionWindowLocked();
        }

        private void UpdateCompositionWindowLocked()
        {
            if (!_attached) return;
            Consumer? owner = _currentOwner;
            if (owner?.CompositionPosition == null) return;

            System.Drawing.Point? source;
            try { source = owner.CompositionPosition(); }
            catch { return; }
            if (!source.HasValue) return;
            var pt = source.Value;
            int x = pt.X;
            int y = pt.Y;

            IntPtr hwnd = _attachedHandle;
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
                    // IME 组合开始：把组合/候选窗口定位到文本光标处
                    UpdateCompositionWindow();
                    // 不拦截，让 DefWindowProc 处理 IME 组合窗口的默认行为
                    break;

                case WM_IME_ENDCOMPOSITION:
                    // IME 组合结束：候选/组合窗口已隐藏，保留窗口 caret 供下次组合复用
                    break;

                case WM_IME_COMPOSITION:
                    // 组合过程中光标随拼音扩展可能移动，每帧重定位候选/组合窗口
                    UpdateCompositionWindow();

                    // lParam 中的标志指示哪些组合数据可用
                    long lParam = m.LParam.ToInt64();

                    if ((lParam & GCS_RESULTSTR) != 0)
                    {
                        // 组合结果字符串可用：提取最终确认的中文并交给当前文本归属消费者
                        string? result = GetCompositionResultString(m.HWnd);
                        DispatchText(result);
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
                        DispatchChar((char)charValue);
                        // ★ 拦截，不传给 DefWindowProc（避免 WM_CHAR 重复）
                        return;
                    }
                    break;

                case WM_DROPFILES:
                    HandleDroppedFiles(m.WParam);
                    return;
            }

            // 未拦截的消息正常转发给 MonoGame 的 WndProc
            base.WndProc(ref m);
        }

        /// <summary>解析 WM_DROPFILES：取出文件路径列表与客户区落点，通知订阅者。</summary>
        private void HandleDroppedFiles(IntPtr hDrop)
        {
            try
            {
                uint count = DragQueryFileW(hDrop, 0xFFFFFFFFu, null, 0);
                var files = new List<string>((int)Math.Min(count, 256u));
                for (uint i = 0; i < count; i++)
                {
                    uint length = DragQueryFileW(hDrop, i, null, 0);
                    if (length == 0) continue;
                    var builder = new StringBuilder((int)length + 1);
                    uint copied = DragQueryFileW(hDrop, i, builder, (uint)builder.Capacity);
                    if (copied > 0) files.Add(builder.ToString());
                }

                POINT point;
                System.Drawing.Point clientPoint = DragQueryPoint(hDrop, out point)
                    ? new System.Drawing.Point(point.X, point.Y)
                    : new System.Drawing.Point(0, 0);

                if (files.Count > 0)
                {
                    try
                    {
                        FilesDropped?.Invoke(files.ToArray(), clientPoint);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine("[拖放] 订阅者处理文件失败：" + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[拖放] 解析 WM_DROPFILES 失败：" + ex.Message);
            }
            finally
            {
                try { DragFinish(hDrop); } catch { }
            }
        }

        // === 结果字符派发 ===

        private void DispatchText(string? text)
        {
            if (string.IsNullOrEmpty(text)) return;
            foreach (char c in text)
            {
                DispatchChar(c);
            }
        }

        private void DispatchChar(char c)
        {
            Consumer? owner;
            lock (_gate) owner = _currentOwner;
            if (owner == null) return;
            try
            {
                owner.OnText(c);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[IME] 消费者处理字符失败（" + owner.Name + "）：" + ex.Message);
            }
        }

        // === 提取 GCS_RESULTSTR ===

        /// <summary>
        /// 从 IME 上下文中提取组合结果字符串（UTF-16 Unicode）。
        /// </summary>
        /// <param name="hwnd">窗口句柄。</param>
        /// <returns>组合结果字符串；无数据时返回 null。</returns>
        private string? GetCompositionResultString(IntPtr hwnd)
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

        /// <summary>
        /// 释放共享钩子（仅进程退出/测试清理时调用；普通消费者应使用
        /// <see cref="Consumer.Dispose"/> 注销自己，不要释放共享钩子）。
        /// </summary>
        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                _consumers.Clear();
                _currentOwner = null;
                DisableIme();
                DetachWindowLocked();
            }
            lock (s_sharedGate)
            {
                if (ReferenceEquals(s_shared, this)) s_shared = null;
            }
            GC.SuppressFinalize(this);
        }
    }
}
