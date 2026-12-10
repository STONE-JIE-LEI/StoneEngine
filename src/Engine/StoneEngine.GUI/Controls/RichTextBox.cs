using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Rendering.Text;
using System;
using System.Collections.Generic;
using System.Text;

namespace StoneEngine.GUI.Controls
{
    /// <summary>
    /// 富文本框（可编辑）：BBCode 解析 + 跨 Run 换行布局引擎 + 文本编辑能力。
    ///
    /// 编辑模型为<b>源文本编辑</b>：光标与选区直接作用在原始 BBCode 字符串上，
    /// 渲染区实时解析并预览格式；配合格式化命令（加粗/斜体/下划线/颜色/字号）可包裹选区，
    /// 因此是真正的"富文本编辑"而非单纯标签文本编辑器。
    ///
    /// 支持的 BBCode 标签（可嵌套）：
    /// <list type="bullet">
    /// <item><c>[b]...[/b]</c> 粗体（双绘伪粗体，兼容所有 IFont）。</item>
    /// <item><c>[i]...[/i]</c> 斜体（当前 FontStashSharp 版本 TextStyle 不含 Italic 成员，故通过剪切矩阵实现真正的字形倾斜）。</item>
    /// <item><c>[u]...[/u]</c> 下划线（自绘横线，任意字体均支持）。</item>
    /// <item><c>[color=red]</c> / <c>[color=#RRGGBB]</c> 文本颜色（色名或十六进制）。</item>
    /// <item><c>[size=20]</c> 字号（绝对像素，相对 <see cref="BaseFontSize"/> 折算缩放）。</item>
    /// </list>
    /// 换行：显式 <c>\n</c> 分段（段间保留行高）；段内按"词 / CJK 单字"贪心折行，
    /// 折行点可落在任意 run 内部或 run 边界——即"跨 Run 换行"。
    ///
    /// 编辑能力：
    /// <list type="bullet">
    /// <item>点击定位光标；拖拽或 Shift+方向键/Pg 选词选择；</item>
    /// <item>方向键移动光标（跨行按最近 X 对齐）；Home/End 行首行尾；Ctrl+方向键按词移动；</item>
    /// <item>Backspace/Delete 删除；Ctrl+A 全选；Ctrl+C/X/V 复制/剪切/粘贴；Ctrl+Z/Y 撤销/重做；</item>
    /// <item><see cref="ToggleBold"/> / <see cref="ToggleItalic"/> / <see cref="ToggleUnderline"/> / <see cref="ApplyColor"/> / <see cref="ApplySize"/> 格式化命令包裹选区；</item>
    /// <item>控件获焦时绘制闪烁光标与选区高亮、聚焦边框。</item>
    /// </list>
    /// </summary>
    public partial class RichTextBox : Control, ITextInputControl
    {
        /// <summary>进入/退出输入状态时触发（供引擎按需启用/停用 IME）。</summary>
        public event EventHandler EnterInputState;
        public event EventHandler ExitInputState;

        /// <inheritdoc/>
        public bool IsInputting => HasFocus && !IsReadOnly;

        /// <inheritdoc/>
        public TextInputMethod CurrentInputMethodType => TextInputMethod.Ime;

        /// <inheritdoc/>
        public override void SetFocus()
        {
            base.SetFocus();
            if (HasFocus) EnterInputState?.Invoke(this, EventArgs.Empty);
        }

        /// <inheritdoc/>
        public override void LoseFocus()
        {
            base.LoseFocus();
            ExitInputState?.Invoke(this, EventArgs.Empty);
        }

        private string _rtf = string.Empty;
        private float _verticalOffset = 0;
        private float _contentHeight = 0;
        private float _lineSpacing = 1.1f;
        private readonly List<RichLine> _lines = new List<RichLine>();
        private readonly List<int> _lineStartSrc = new List<int>();

        // ==================== 编辑状态 ====================
        private int _caret = 0;                       // 源字符索引 0..len
        private int? _selAnchor = null;               // 非 null 表示存在选区 [min,max)
        private float _caretBlink = 0f;
        private bool _caretOn = true;
        private bool _readOnly = false;
        private bool _isDragging = false;
        private Keys? _heldKey = null;
        private float _heldElapsed = 0f;
        private bool _heldDelayPassed = false;
        private const float REPEAT_DELAY = 0.40f;
        private const float REPEAT_RATE = 0.035f;
        private readonly Stack<(string text, int caret)> _undo = new Stack<(string, int)>();
        private readonly Stack<(string text, int caret)> _redo = new Stack<(string, int)>();

        // ==================== 光标停靠点（内容坐标系，不含滚动偏移） ====================
        private readonly List<CaretStop> _stops = new List<CaretStop>();
        private readonly Dictionary<int, List<int>> _stopsByLine = new Dictionary<int, List<int>>();

        private struct CaretStop
        {
            public int SourceIndex;   // 对应源字符索引
            public float X;           // 内容坐标 X（= seg.X，不含 Bounds.X + Padding）
            public float Y;           // 内容坐标 Y（= line.Y，不含 Bounds.Y + _verticalOffset）
            public float Height;
            public int LineIndex;
        }

        /// <inheritdoc/>
        public override ControlType ControlType => ControlType.ClippingControl;

        /// <summary>文本与边框的内边距（像素），换行宽度与绘制起点均扣除。</summary>
        public float Padding { get; set; } = 6f;

        /// <summary>富文本字体（IFont 抽象，支持中文）。未显式设置时，由挂载回退解析为父容器或桌面默认字体。</summary>
        public override IFont Font { get => base.Font; set => base.Font = value; }

        /// <summary>基准字号（像素），<c>[size=N]</c> 标签按 N / BaseFontSize 折算缩放。</summary>
        public float BaseFontSize { get; set; } = 16f;

        private Color? _foregroundColor;

        /// <summary>默认文本颜色（未用 [color] 标注的文本，null = 跟随主题 Text）。</summary>
        public Color ForegroundColor { get => _foregroundColor ?? Theme.Text; set => _foregroundColor = value; }

        private Color? _borderColorFocused;

        /// <summary>聚焦边框颜色（null = 跟随主题 BorderFocused）。</summary>
        public Color BorderColorFocused { get => _borderColorFocused ?? Theme.BorderFocused; set => _borderColorFocused = value; }

        private Color? _caretColor;

        /// <summary>光标颜色（获焦时绘制，null = 跟随主题 Text）。</summary>
        public Color CaretColor { get => _caretColor ?? Theme.Text; set => _caretColor = value; }

        private Color? _selectionBackgroundColor;

        /// <summary>选区高亮背景色（null = 跟随主题 Accent 半透明 70）。</summary>
        public Color SelectionBackgroundColor
        {
            get
            {
                if (_selectionBackgroundColor.HasValue) return _selectionBackgroundColor.Value;
                var accent = (Color)Theme.Accent;
                return new Color(accent.R, accent.G, accent.B, (byte)70);
            }
            set => _selectionBackgroundColor = value;
        }

        /// <summary>富文本框背景色主题回退：输入表面色（凹陷感）。</summary>
        protected override Color DefaultBackgroundColor => Theme.SurfaceInput;

        /// <summary>
        /// 未闭合 BBCode 标签字面文本（如刚输入但尚未闭合的 [i]）的高亮底色（反色/补色带）。
        /// 默认 null = 自动取「文本框背景的补色」形成反色视频（inverse video），无论主题明暗都突出显示。
        /// <para><b>独立路径</b>：该属性仅用于未闭合标签字面渲染，绝不会回写 <see cref="RichTextStyle.Color"/> 或
        /// <see cref="ForegroundColor"/>，不参与任何文本颜色计算。设为非 null 即手动覆盖自动补色。</para>
        /// </summary>
        public Color? TagLiteralBackgroundColor { get; set; } = null;

        /// <summary>
        /// 未闭合 BBCode 标签字面文本的强调色。
        /// 默认 null = 自动取「文本框背景色本身」（即高亮底色的反色），与补色带共同构成反色视频效果。
        /// <para><b>独立路径</b>：同上，完全不参与文本颜色计算，可独立覆盖。</para>
        /// </summary>
        public Color? TagLiteralTextColor { get; set; } = null;

        /// <summary>行距系数（相对字体行高，1.0 = 单倍行距）。赋值触发布局重算。</summary>
        public float LineSpacing
        {
            get => _lineSpacing;
            set { _lineSpacing = value; RebuildLayout(); }
        }

        /// <summary>整段文本的对齐方式（[align=...] 标签可逐段覆盖）。</summary>
        public TextAlign TextAlign { get; set; } = TextAlign.Left;

        /// <summary>是否只读（不接收键盘输入、不响应格式化/粘贴/删除）。</summary>
        public bool IsReadOnly
        {
            get => _readOnly;
            set { _readOnly = value; if (value) _selAnchor = null; }
        }

        /// <summary>BBCode 富文本源；setter 触发解析 + 布局重算 + 绑定通知。</summary>
        public string RtfText
        {
            get => _rtf;
            set { _rtf = value ?? string.Empty; ClampCaret(); RebuildLayout(); RaiseTextChanged(); }
        }

        /// <summary>文本别名（等价于 <see cref="RtfText"/>），便于数据绑定与一致性 API。</summary>
        public string Text
        {
            get => _rtf;
            set { RtfText = value; }
        }

        /// <summary>光标所在源字符索引（0..len）。setter 会清除选区并滚动到可见。</summary>
        public int CaretIndex
        {
            get => _caret;
            set { _caret = Clamp(value, 0, _rtf.Length); _selAnchor = null; EnsureCaretVisible(); ResetCaretBlink(); }
        }

        /// <summary>选区起点（源索引，无选区时等于光标位置）。</summary>
        public int SelectionStart => _selAnchor.HasValue ? Math.Min(_selAnchor.Value, _caret) : _caret;

        /// <summary>选区终点（源索引，无选区时等于光标位置）。</summary>
        public int SelectionEnd => _selAnchor.HasValue ? Math.Max(_selAnchor.Value, _caret) : _caret;

        /// <summary>选区长度。</summary>
        public int SelectionLength => SelectionEnd - SelectionStart;

        /// <summary>是否存在非空选区。</summary>
        public bool HasSelection => _selAnchor.HasValue && _selAnchor.Value != _caret;

        /// <summary>撤销栈深度（供测试状态面板显示）。</summary>
        public int UndoDepth => _undo.Count;

        /// <summary>重做栈深度（供测试状态面板显示）。</summary>
        public int RedoDepth => _redo.Count;

        /// <summary>当前垂直滚动偏移（供测试状态面板显示）。</summary>
        public float ScrollOffset => _verticalOffset;

        /// <summary>内容总高度（供测试状态面板显示）。</summary>
        public float ContentHeight => _contentHeight;

        /// <summary>内容行数（供测试状态面板显示）。</summary>
        public int LineCount => _lines.Count;

        /// <summary>当前选区文本；setter 以替换选区（无选区则插入到光标处）。</summary>
        public string SelectedText
        {
            get => _rtf.Substring(SelectionStart, SelectionLength);
            set
            {
                if (_readOnly) return;
                PushUndo();
                int a = SelectionStart, b = SelectionEnd;
                _rtf = _rtf.Remove(a, b - a).Insert(a, value ?? string.Empty);
                _caret = a + (value?.Length ?? 0);
                _selAnchor = null;
                RebuildLayout();
                RaiseTextChanged();
                EnsureCaretVisible();
            }
        }

        /// <summary>文本内容变更（插入/删除/格式化/粘贴/撤销等）后触发，用于数据绑定或状态刷新。</summary>
        public event EventHandler TextChange;

        /// <summary>控件尺寸（赋值触发布局重算以适应新宽度折行）。</summary>
        public override Point Size
        {
            get => base.Size;
            set { base.Size = value; RebuildLayout(); }
        }

        /// <summary>创建富文本框。</summary>
        /// <param name="font">富文本字体（可为 null，挂载时回退父容器或桌面默认字体）。</param>
        /// <param name="baseFontSize">基准字号（像素），[size=N] 标签按此折算。</param>
        public RichTextBox(IFont font = null, float baseFontSize = 16f)
        {
            Font = font;
            BaseFontSize = baseFontSize;
            BorderStyle = BorderStyle.Normal;
            DefaultCursor = MouseCursor.IBeam;
            Size = new Point(420, 260);
        }

        /// <summary>字体经挂载回退解析赋值后，按新字体重新解析并布局富文本内容。</summary>
        protected override void OnFontChanged()
        {
            RebuildLayout();
        }

        // ==================== 布局数据结构 ====================

        private struct RichRun
        {
            public string Text;
            public RichTextStyle Style;
            public int SourceStart;
        }

        private struct Token
        {
            public string Text;
            public RichTextStyle Style;
            public bool IsParagraph;
            public int SourceStart;
        }

        /// <summary>解析阶段记录的单个 [..] 标签 token（仅用于 ParseRuns 内部）。</summary>
        private struct TagTok
        {
            public int Start;       // 含 '[' 的起始源索引
            public int End;         // 含 ']' 的结束源索引
            public bool Closing;    // 是否为闭合标签（以 '/' 开头）
            public string Tag;      // 标签名（已小写、去空）
            public string? Attr;    // '=' 后属性（color/size/align 用），无则为 null
            public bool Known;      // 是否为已知标签（b/i/u/color/size/align）
            public bool Matched;    // 开放/闭合是否成功配对
        }

        private class RichSegment
        {
            public string Text;
            public RichTextStyle Style;
            public float X;
            public int SourceStart;
        }

        private class RichLine
        {
            public float Y;
            public float Height;
            public readonly List<RichSegment> Segments = new List<RichSegment>();
        }

        // ==================== 交互：滚轮滚动 / 编辑键 ====================

        protected override void UpdateCore(GameTime gameTime, ref InputState input)
        {
            base.UpdateCore(gameTime, ref input);
            // base.Update 派发的事件可能重建 UI 移除本控件
            if (Desktop == null) return;

            if (HasFocus)
            {
                _caretBlink += (float)gameTime.ElapsedGameTime.TotalSeconds;
                if (_caretBlink >= 0.5f) { _caretOn = !_caretOn; _caretBlink = 0; }

                ProcessEditKeys((float)gameTime.ElapsedGameTime.TotalSeconds);

                // 拖拽选择：按住左键移动时扩展选区到指针位置
                if (_isDragging)
                {
                    if (CurrentMouseState.LeftButton == ButtonState.Pressed)
                    {
                        int idx = HitTestSource(Desktop.ScreenLocationToDesign(CurrentMouseState.Position));
                        if (idx >= 0) MoveCaret(idx, true);
                    }
                    else
                    {
                        _isDragging = false;
                    }
                }
            }

            // 滚轮：文本框处于输入激活态（获得焦点）或指针悬停于可滚内容时，独占滚轮并阻止外层容器
            // （Panel/GameForm）的滚动条随之滚动——这是嵌套滚动双滚防护的一部分（见 Desktop.WheelConsumed）。
            bool pointerOverBox = Bounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position))
                                   && Desktop.HoveredControl == this;
            bool claimWheel = HasFocus || (pointerOverBox && _contentHeight > Bounds.Height);
            if (claimWheel)
            {
                int wheelDelta = CurrentMouseState.ScrollWheelValue - PreviousMouseState.ScrollWheelValue;
                if (wheelDelta != 0)
                {
                    // 焦点激活态下无论内部内容是否可滚，都阻止容器滚动条滚动（满足“输入时容器不滚动”）。
                    // 悬停态则仅在内部内容可滚时阻止，避免无谓吞掉滚轮（不回归旧行为）。
                    Desktop.WheelConsumed = true;
                    if (_contentHeight > Bounds.Height)
                    {
                        int delta = (int)(wheelDelta * 0.1f);
                        float contentTop = Bounds.Y + _verticalOffset;
                        float contentBottom = contentTop + _contentHeight;
                        if (delta > 0)
                            delta = Math.Min(delta, Math.Max(0, (int)(Bounds.Top - contentTop)));
                        else
                            delta = Math.Max(delta, Math.Min(0, (int)(Bounds.Bottom - contentBottom)));
                        if (delta != 0)
                        {
                            _verticalOffset += delta;
                            ClampScroll();
                        }
                    }
                }
            }
        }

        // ==================== 键盘编辑 ====================

        private void ProcessEditKeys(float dt)
        {
            var cur = CurrentKeyboardState;
            var prev = PreviousKeyboardState;
            bool ctrl = cur.IsKeyDown(Keys.LeftControl) || cur.IsKeyDown(Keys.RightControl);
            bool shift = cur.IsKeyDown(Keys.LeftShift) || cur.IsKeyDown(Keys.RightShift);
            bool alt = cur.IsKeyDown(Keys.LeftAlt) || cur.IsKeyDown(Keys.RightAlt);
            if (alt) return;

            // Ctrl 组合键（仅按下边沿触发，无重复）
            if (ctrl && !_readOnly)
            {
                if (IsKeyDown(Keys.A)) { SelectAll(); return; }
                if (IsKeyDown(Keys.C)) { CopySelection(); return; }
                if (IsKeyDown(Keys.X)) { CutSelection(); return; }
                if (IsKeyDown(Keys.V)) { Paste(); return; }
                if (IsKeyDown(Keys.Z)) { Undo(); return; }
                if (IsKeyDown(Keys.Y)) { Redo(); return; }
            }
            if (ctrl)
            {
                if (IsKeyDown(Keys.Left)) { MoveWord(-1, shift); return; }
                if (IsKeyDown(Keys.Right)) { MoveWord(1, shift); return; }
            }

            // 可重复的导航/删除键
            Keys[] editable = { Keys.Left, Keys.Right, Keys.Up, Keys.Down, Keys.Back, Keys.Delete, Keys.Home, Keys.End };
            Keys? down = null;
            foreach (var k in editable) if (cur.IsKeyDown(k)) { down = k; break; }
            if (down == null) { _heldKey = null; return; }

            bool edge = prev.IsKeyUp(down.Value) && cur.IsKeyDown(down.Value);
            if (edge)
            {
                DoEditKey(down.Value, shift);
                _heldKey = down; _heldElapsed = 0f; _heldDelayPassed = false;
            }
            else if (_heldKey == down)
            {
                _heldElapsed += dt;
                if (!_heldDelayPassed)
                {
                    if (_heldElapsed >= REPEAT_DELAY) { _heldDelayPassed = true; _heldElapsed = 0f; DoEditKey(down.Value, shift); }
                }
                else if (_heldElapsed >= REPEAT_RATE)
                {
                    _heldElapsed = 0f; DoEditKey(down.Value, shift);
                }
            }
        }

        private void DoEditKey(Keys key, bool shift)
        {
            switch (key)
            {
                case Keys.Left: MoveCaretRel(-1, shift); break;
                case Keys.Right: MoveCaretRel(1, shift); break;
                case Keys.Up: MoveLine(-1, shift); break;
                case Keys.Down: MoveLine(1, shift); break;
                case Keys.Back: Backspace(); break;
                case Keys.Delete: DeleteForward(); break;
                case Keys.Home: MoveLineEdge(true, shift); break;
                case Keys.End: MoveLineEdge(false, shift); break;
            }
        }

        /// <summary>字符输入（含回车换行）；退格/删除改由 Update 的重复逻辑处理以避免双触发。</summary>
        protected internal override void OnKeyPress(object sender, GuiTextInputEventArgs e)
        {
            if (HasFocus && !_readOnly)
            {
                char c = e.Character;
                if (c == '\r') { InsertText("\n"); }
                else if (!char.IsControl(c) && c != '\0') { InsertText(c.ToString()); }
            }
            base.OnKeyPress(sender, e);
        }

        // ==================== 鼠标定位 ====================

        protected internal override void OnMouseDown(object sender, MouseEventArgs e)
        {
            if (!CanFocus) return;
            int idx = HitTestSource(Desktop.ScreenLocationToDesign(CurrentMouseState.Position));
            bool shift = CurrentKeyboardState.IsKeyDown(Keys.LeftShift) || CurrentKeyboardState.IsKeyDown(Keys.RightShift);
            if (shift)
            {
                if (!_selAnchor.HasValue) _selAnchor = _caret;
                _caret = idx;
            }
            else
            {
                _caret = idx;
                _selAnchor = null;
            }
            _isDragging = true;
            ResetCaretBlink();
            base.OnMouseDown(sender, e);
        }

        protected internal override void OnMouseUp(object sender, MouseEventArgs e)
        {
            _isDragging = false;
            base.OnMouseUp(sender, e);
        }

        protected internal override void OnLeave(object sender, EventArgs e)
        {
            _isDragging = false;
            base.OnLeave(sender, e);
        }

        /// <summary>重新进入焦点时清除可能残留的选区（失焦前遗留的折叠锚点会在输入时被包成选区）。</summary>
        protected internal override void OnEnter(object sender, EventArgs e)
        {
            _selAnchor = null;
            base.OnEnter(sender, e);
        }

        // ==================== 编辑原语 ====================

        /// <summary>在光标处插入文本（有选区则替换选区）。</summary>
        /// <param name="s">要插入的文本。</param>
        public void InsertText(string s)
        {
            if (_readOnly || string.IsNullOrEmpty(s)) return;
            PushUndo();
            int a = SelectionStart, b = SelectionEnd;
            if (a != b) { _rtf = _rtf.Remove(a, b - a); _caret = a; }
            _rtf = _rtf.Insert(_caret, s);
            _caret += s.Length;
            // 始终清除选区：避免残留的「折叠锚点」(_selAnchor==_caret) 在插入后把新文本包成选区
            _selAnchor = null;
            ClampCaret();
            RebuildLayout();
            RaiseTextChanged();
            EnsureCaretVisible();
        }

        /// <summary>退格：删除光标前一字符（有选区则删除选区）。</summary>
        public void Backspace()
        {
            if (_readOnly) return;
            if (HasSelection) { DeleteSelection(); return; }
            if (_caret > 0)
            {
                PushUndo();
                _rtf = _rtf.Remove(_caret - 1, 1);
                _caret--;
                _selAnchor = null;
                ClampCaret();
                RebuildLayout();
                RaiseTextChanged();
                EnsureCaretVisible();
            }
        }

        /// <summary>删除键：删除光标后一字符（有选区则删除选区）。</summary>
        public void DeleteForward()
        {
            if (_readOnly) return;
            if (HasSelection) { DeleteSelection(); return; }
            if (_caret < _rtf.Length)
            {
                PushUndo();
                _rtf = _rtf.Remove(_caret, 1);
                _selAnchor = null;
                ClampCaret();
                RebuildLayout();
                RaiseTextChanged();
                EnsureCaretVisible();
            }
        }

        private void DeleteSelection()
        {
            int a = SelectionStart, b = SelectionEnd;
            if (a == b) return;
            PushUndo();
            _rtf = _rtf.Remove(a, b - a);
            _caret = a;
            _selAnchor = null;
            ClampCaret();
            RebuildLayout();
            RaiseTextChanged();
            EnsureCaretVisible();
        }

        /// <summary>全选（Ctrl+A）。</summary>
        public void SelectAll()
        {
            if (_rtf.Length == 0) return;
            _selAnchor = 0;
            _caret = _rtf.Length;
            ResetCaretBlink();
        }

        /// <summary>选中 [start, start+length) 源字符区间。</summary>
        /// <param name="start">起始源索引。</param>
        /// <param name="length">选区长度。</param>
        public void Select(int start, int length)
        {
            start = Math.Max(0, Math.Min(start, _rtf.Length));
            length = Math.Max(0, Math.Min(length, _rtf.Length - start));
            _selAnchor = start;
            _caret = start + length;
            ResetCaretBlink();
        }

        /// <summary>复制选区到剪贴板（Ctrl+C；无选区则不动作）。</summary>
        public void CopySelection()
        {
            if (!HasSelection) return;
            ClipboardHelper.SetText(SelectedText);
        }

        /// <summary>剪切选区到剪贴板并删除（Ctrl+X）。</summary>
        public void CutSelection()
        {
            if (_readOnly || !HasSelection) return;
            ClipboardHelper.SetText(SelectedText);
            DeleteSelection();
        }

        /// <summary>从剪贴板粘贴文本到光标处（Ctrl+V；有选区则替换）。</summary>
        public void Paste()
        {
            if (_readOnly) return;
            string s = ClipboardHelper.GetText();
            if (string.IsNullOrEmpty(s)) return;
            InsertText(s);
        }

        // ==================== 格式化命令 ====================

        /// <summary>切换选区加粗（已有 [b] 包裹则移除，否则添加；无选区则在光标处插入空标签对）。</summary>
        public void ToggleBold() => WrapOrUnwrap("[b]", "[/b]");

        /// <summary>切换选区斜体（已有 [i] 包裹则移除，否则添加；无选区则在光标处插入空标签对）。</summary>
        public void ToggleItalic() => WrapOrUnwrap("[i]", "[/i]");

        /// <summary>切换选区下划线（已有 [u] 包裹则移除，否则添加；无选区则在光标处插入空标签对）。</summary>
        public void ToggleUnderline() => WrapOrUnwrap("[u]", "[/u]");

        /// <summary>给选区包裹颜色标签（无选区时插入空标签对）。</summary>
        /// <param name="color">色名或十六进制（如 "red"、"#FF8800"）。</param>
        public void ApplyColor(string color) => WrapSelection($"[color={color}]", "[/color]");

        /// <summary>给选区包裹字号标签（绝对像素，按基准字号折算；无选区时插入空标签对）。</summary>
        /// <param name="px">字号（像素）。</param>
        public void ApplySize(float px) => WrapSelection($"[size={px}]", "[/size]");

        /// <summary>将选区（无选区则忽略）用 [align=mode]…[/align] 包裹，应用段落对齐。</summary>
        /// <param name="mode">对齐模式（left/center/right）。</param>
        public void ApplyAlign(string mode) => WrapSelection($"[align={mode}]", "[/align]");

        private void WrapOrUnwrap(string open, string close)
        {
            if (_readOnly) return;
            int a = SelectionStart, b = SelectionEnd;
            if (a == b)
            {
                // 无选区：插入空标签对，光标置于标签内侧
                PushUndo();
                string ins = open + close;
                _rtf = _rtf.Insert(_caret, ins);
                _caret += open.Length;
                _selAnchor = null;
                RebuildLayout();
                RaiseTextChanged();
                EnsureCaretVisible();
                return;
            }
            bool alreadyWrapped = _rtf.Length >= open.Length + close.Length &&
                _rtf.Substring(a, open.Length) == open &&
                _rtf.Substring(b - close.Length, close.Length) == close;
            if (alreadyWrapped)
            {
                PushUndo();
                _rtf = _rtf.Remove(b - close.Length, close.Length);
                _rtf = _rtf.Remove(a, open.Length);
                _caret = a;
                _selAnchor = null;
                RebuildLayout();
                RaiseTextChanged();
                EnsureCaretVisible();
            }
            else
            {
                WrapSelection(open, close);
            }
        }

        private void WrapSelection(string open, string close)
        {
            if (_readOnly) return;
            int a = SelectionStart, b = SelectionEnd;
            if (a == b) return;
            PushUndo();
            string inner = _rtf.Substring(a, b - a);
            _rtf = _rtf.Remove(a, b - a).Insert(a, open + inner + close);
            // 选区保留在内侧文本，便于再次触发取消包裹
            _selAnchor = a + open.Length;
            _caret = a + open.Length + inner.Length;
            RebuildLayout();
            RaiseTextChanged();
            EnsureCaretVisible();
        }

        // ==================== 撤销 / 重做 ====================

        private void PushUndo()
        {
            _undo.Push((_rtf, _caret));
            if (_undo.Count > 200) _undo.Pop();
            _redo.Clear();
        }

        /// <summary>撤销上一次编辑（Ctrl+Z；清空重做栈）。</summary>
        public void Undo()
        {
            if (_readOnly || _undo.Count == 0) return;
            _redo.Push((_rtf, _caret));
            var s = _undo.Pop();
            _rtf = s.text; _caret = s.caret; _selAnchor = null;
            ClampCaret();
            RebuildLayout();
            RaiseTextChanged();
            EnsureCaretVisible();
        }

        /// <summary>重做被撤销的编辑（Ctrl+Y）。</summary>
        public void Redo()
        {
            if (_readOnly || _redo.Count == 0) return;
            _undo.Push((_rtf, _caret));
            var s = _redo.Pop();
            _rtf = s.text; _caret = s.caret; _selAnchor = null;
            ClampCaret();
            RebuildLayout();
            RaiseTextChanged();
            EnsureCaretVisible();
        }

        // ==================== 光标移动 ====================

        private void MoveCaretRel(int delta, bool shift)
        {
            if (!shift && HasSelection)
            {
                // 无 Shift 的方向移动先折叠选区到移动起点所在端
                _caret = delta < 0 ? SelectionStart : SelectionEnd;
                _selAnchor = null;
            }
            MoveCaret(_caret + delta, shift);
        }

        private void MoveCaret(int target, bool shift)
        {
            target = Clamp(target, 0, _rtf.Length);
            if (shift)
            {
                if (!_selAnchor.HasValue) _selAnchor = _caret;
                _caret = target;
            }
            else
            {
                _selAnchor = null;
                _caret = target;
            }
            EnsureCaretVisible();
            ResetCaretBlink();
        }

        private void MoveLine(int dir, bool shift)
        {
            if (_stops.Count == 0) return;
            var s = StopAt(_caret);
            int target = s.LineIndex + dir;
            if (target < 0 || target >= _lines.Count) return;
            float targetX = s.X;
            int bestIdx = -1; float bestD = float.MaxValue;
            if (_stopsByLine.TryGetValue(target, out var list))
            {
                foreach (int si in list)
                {
                    float d = Math.Abs(_stops[si].X - targetX);
                    if (d < bestD) { bestD = d; bestIdx = si; }
                }
            }
            if (bestIdx >= 0) MoveCaret(_stops[bestIdx].SourceIndex, shift);
        }

        private void MoveLineEdge(bool start, bool shift)
        {
            if (_stops.Count == 0) return;
            int li = StopAt(_caret).LineIndex;
            if (!_stopsByLine.TryGetValue(li, out var list) || list.Count == 0) return;
            int best = list[0];
            foreach (int si in list)
            {
                if (start) { if (_stops[si].SourceIndex < _stops[best].SourceIndex) best = si; }
                else { if (_stops[si].SourceIndex > _stops[best].SourceIndex) best = si; }
            }
            MoveCaret(_stops[best].SourceIndex, shift);
        }

        private void MoveWord(int dir, bool shift)
        {
            if (_rtf.Length == 0) return;
            int target = dir < 0 ? PrevWordBoundary(_caret) : NextWordBoundary(_caret);
            MoveCaret(target, shift);
        }

        private int PrevWordBoundary(int pos)
        {
            while (pos > 0 && char.IsWhiteSpace(_rtf[pos - 1])) pos--;
            while (pos > 0 && !char.IsWhiteSpace(_rtf[pos - 1])) pos--;
            return pos;
        }

        private int NextWordBoundary(int pos)
        {
            while (pos < _rtf.Length && !char.IsWhiteSpace(_rtf[pos])) pos++;
            while (pos < _rtf.Length && char.IsWhiteSpace(_rtf[pos])) pos++;
            return pos;
        }

        // ==================== BBCode 解析 ====================

        /// <summary>
        /// 将 BBCode 解析为按样式分段的 run 列表。标签可嵌套（用样式栈合并）。
        /// 未知标签按原文字面值输出（不报错）；颜色/字号解析失败回退到当前样式。
        /// 每个 run 记录其在源字符串中的起始索引（SourceStart），供光标/选区映射。
        /// </summary>
        private static List<RichRun> ParseRuns(string input, float baseFontSize, TextAlign defaultAlign)
        {
            var runs = new List<RichRun>();
            if (string.IsNullOrEmpty(input)) return runs;

            // 已知标签名（只有这些会被“成对匹配后可生效”地处理）。
            bool IsKnown(string t) => t == "b" || t == "i" || t == "u" || t == "color" || t == "size" || t == "align";

            // ---- 第一遍：提取所有 [..] 标签 token ----
            var tags = new List<TagTok>();
            int n = input.Length;
            int i = 0;
            while (i < n)
            {
                if (input[i] == '[')
                {
                    int end = input.IndexOf(']', i);
                    if (end < 0) break; // 无闭合括号，余下全部按普通文本处理
                    string body = input.Substring(i + 1, end - i - 1).Trim();
                    bool closing = body.StartsWith("/");
                    string inner = closing ? body.Substring(1) : body;
                    int eq = inner.IndexOf('=');
                    string tag = (eq >= 0 ? inner.Substring(0, eq) : inner).Trim().ToLowerInvariant();
                    string? attr = eq >= 0 ? inner.Substring(eq + 1).Trim() : null;
                    tags.Add(new TagTok
                    {
                        Start = i,
                        End = end,
                        Closing = closing,
                        Tag = tag,
                        Attr = attr,
                        Known = IsKnown(tag),
                        Matched = false,
                    });
                    i = end + 1;
                }
                else i++;
            }

            // ---- 第二遍：栈匹配开放/闭合（同名、就近嵌套）；不匹配的开放/闭合标签最终留作字面高亮 ----
            var stack = new List<int>(); // 存储已知开放标签在 tags 中的下标
            for (int k = 0; k < tags.Count; k++)
            {
                var t = tags[k];
                if (!t.Known) continue; // 未知标签始终按字面输出，不参与匹配
                if (t.Closing)
                {
                    int match = -1;
                    for (int s = stack.Count - 1; s >= 0; s--)
                    {
                        if (tags[stack[s]].Tag == t.Tag) { match = stack[s]; break; }
                    }
                    if (match >= 0)
                    {
                        var mOpen = tags[match]; mOpen.Matched = true; tags[match] = mOpen;
                        var mClose = tags[k]; mClose.Matched = true; tags[k] = mClose;
                        stack.Remove(match);
                    }
                    // 否则：未匹配的闭合标签 → 字面高亮（Matched 保持 false）
                }
                else
                {
                    stack.Add(k);
                }
            }
            foreach (int s in stack) { var tmp = tags[s]; tmp.Matched = false; tags[s] = tmp; } // 残留的开放标签 → 字面高亮

            // ---- 第三遍：构建 run（已匹配→施加样式并剥离括号；未匹配→字面高亮/普通字面且不改变样式栈） ----
            var styleStack = new Stack<RichTextStyle>();
            styleStack.Push(new RichTextStyle { SizeScale = 1f, Alignment = defaultAlign });

            var sb = new StringBuilder();
            int runStart = -1;

            void Flush()
            {
                if (sb.Length > 0)
                {
                    runs.Add(new RichRun { Text = sb.ToString(), Style = styleStack.Peek(), SourceStart = runStart });
                    sb.Clear();
                    runStart = -1;
                }
            }

            int pos = 0;
            for (int k = 0; k < tags.Count; k++)
            {
                var t = tags[k];
                if (t.Start > pos)
                {
                    Flush();
                    if (runStart < 0) runStart = pos;
                    sb.Append(input.Substring(pos, t.Start - pos));
                }

                if (t.Matched)
                {
                    Flush();
                    if (t.Closing)
                    {
                        if (styleStack.Count > 1) styleStack.Pop();
                    }
                    else
                    {
                        var cur = styleStack.Peek();
                        switch (t.Tag)
                        {
                            case "b": cur.Bold = true; break;
                            case "i": cur.Italic = true; break;
                            case "u": cur.Underline = true; break;
                            case "color":
                                Color? c = RichTextColorParser.Parse(t.Attr);
                                if (c.HasValue) cur.Color = c.Value;
                                break;
                            case "size":
                                if (float.TryParse(t.Attr, out float s) && s > 0)
                                    cur.SizeScale = s / baseFontSize;
                                break;
                            case "align":
                                TextAlign? al = ParseAlign(t.Attr);
                                if (al.HasValue) cur.Alignment = al.Value;
                                break;
                        }
                        styleStack.Push(cur);
                    }
                }
                else
                {
                    // 未匹配标签：按字面输出（已知→高亮提示，未知→普通字面），且不改变样式栈，
                    // 因此其前后文本保持原样式，直到其闭合标签出现才真正生效。
                    Flush();
                    string literal = input.Substring(t.Start, t.End - t.Start + 1);
                    var litStyle = styleStack.Peek();
                    litStyle.IsTagLiteral = t.Known;
                    runs.Add(new RichRun { Text = literal, Style = litStyle, SourceStart = t.Start });
                }
                pos = t.End + 1;
            }
            if (pos < n)
            {
                Flush();
                if (runStart < 0) runStart = pos;
                sb.Append(input.Substring(pos));
            }
            Flush();
            return runs;
        }

        /// <summary>解析 [align=...] 的取值：left / center / right（不区分大小写）；非法返回 null。</summary>
        private static TextAlign? ParseAlign(string a)
        {
            if (string.IsNullOrWhiteSpace(a)) return null;
            switch (a.Trim().ToLowerInvariant())
            {
                case "left": return TextAlign.Left;
                case "center": return TextAlign.Center;
                case "right": return TextAlign.Right;
                default: return null;
            }
        }

        // ==================== 布局引擎（跨 Run 换行） ====================

        private void RebuildLayout()
        {
            _lines.Clear();
            _lineStartSrc.Clear();
            _stops.Clear();
            _stopsByLine.Clear();
            _contentHeight = 0;
            if (Font == null) return;

            var runs = ParseRuns(_rtf, BaseFontSize, TextAlign);
            var tokens = new List<Token>();
            foreach (var run in runs)
            {
                Tokenize(run.Text, run.Style, run.SourceStart, tokens);
            }

            float maxW = Math.Max(1f, Width - Padding * 2);
            _lines.Add(new RichLine());
            _lineStartSrc.Add(0);
            float curX = 0;

            foreach (var tk in tokens)
            {
                if (tk.IsParagraph)
                {
                    _lines.Add(new RichLine());
                    _lineStartSrc.Add(tk.SourceStart + 1);
                    curX = 0;
                    continue;
                }

                float w = Measure(tk.Text, tk.Style);

                if (w > maxW)
                {
                    // 超长 token（超长英文单词/URL）：按字符硬拆，跨多行
                    int ci = 0;
                    foreach (char ch in tk.Text)
                    {
                        float cw = Measure(ch.ToString(), tk.Style);
                        if (curX + cw > maxW && curX > 0)
                        {
                            _lines.Add(new RichLine());
                            _lineStartSrc.Add(tk.SourceStart + ci);
                            curX = 0;
                        }
                        _lines[_lines.Count - 1].Segments.Add(
                            new RichSegment { Text = ch.ToString(), Style = tk.Style, X = curX, SourceStart = tk.SourceStart + ci });
                        curX += cw;
                        ci++;
                    }
                    continue;
                }

                if (curX + w > maxW && curX > 0)
                {
                    _lines.Add(new RichLine());
                    _lineStartSrc.Add(tk.SourceStart);
                    curX = 0;
                }
                _lines[_lines.Count - 1].Segments.Add(new RichSegment { Text = tk.Text, Style = tk.Style, X = curX, SourceStart = tk.SourceStart });
                curX += w;
            }

            // 段落对齐：逐行按可用宽度整体偏移（[align=...] 或控件级 TextAlign 生效）。
            // 以该行首个段的 Alignment 为准；混合对齐行回落到 Left 以保持视觉一致。
            foreach (var line in _lines)
            {
                if (line.Segments.Count == 0) continue;
                float lineWidth = 0;
                foreach (var seg in line.Segments) lineWidth += Measure(seg.Text, seg.Style);
                TextAlign al = line.Segments[0].Style.Alignment;
                float factor = al == TextAlign.Center ? 0.5f : (al == TextAlign.Right ? 1f : 0f);
                if (factor != 0f && lineWidth < maxW)
                {
                    float off = (maxW - lineWidth) * factor;
                    foreach (var seg in line.Segments) seg.X += off;
                }
            }

            // 计算每行高度（取行内最大 run 高度）与 Y 坐标
            float y = 0;
            float baseLine = Font.LineSpacing * _lineSpacing;
            foreach (var line in _lines)
            {
                float h = baseLine;
                foreach (var seg in line.Segments)
                {
                    h = Math.Max(h, seg.Style.SizeScale * Font.LineSpacing);
                }
                line.Height = h;
                line.Y = y;
                y += h;
            }
            _contentHeight = y;

            // 构建光标停靠点（内容坐标系，与滚动偏移无关）
            for (int li = 0; li < _lines.Count; li++)
            {
                var line = _lines[li];
                if (line.Segments.Count == 0)
                {
                    AddStop(_lineStartSrc[li], 0, line.Y, line.Height, li);
                }
                foreach (var seg in line.Segments)
                {
                    for (int k = 0; k <= seg.Text.Length; k++)
                    {
                        float x = seg.X + Measure(seg.Text.Substring(0, k), seg.Style);
                        AddStop(seg.SourceStart + k, x, line.Y, line.Height, li);
                    }
                }
            }
            // 确保文末（source = len）存在停靠点
            if (_stops.Count == 0 || _stops[_stops.Count - 1].SourceIndex < _rtf.Length)
            {
                int li = Math.Max(0, _lines.Count - 1);
                float x = 0, h = baseLine, ly = 0;
                if (_lines.Count > 0)
                {
                    var last = _lines[_lines.Count - 1];
                    if (last.Segments.Count > 0)
                    {
                        var seg = last.Segments[last.Segments.Count - 1];
                        x = seg.X + Measure(seg.Text, seg.Style);
                    }
                    h = last.Height; ly = last.Y;
                }
                AddStop(_rtf.Length, x, ly, h, li);
            }

            ClampScroll();
            ClampCaret();
        }

        private void AddStop(int src, float x, float y, float h, int li)
        {
            _stops.Add(new CaretStop { SourceIndex = src, X = x, Y = y, Height = h, LineIndex = li });
            if (!_stopsByLine.ContainsKey(li)) _stopsByLine[li] = new List<int>();
            _stopsByLine[li].Add(_stops.Count - 1);
        }

        /// <summary>分词：CJK 逐字、拉丁词成词、空白成块；'\n' 作为段落分隔标记（记录源索引）。</summary>
        private static void Tokenize(string text, RichTextStyle style, int sourceOffset, List<Token> output)
        {
            int i = 0;
            int n = text.Length;
            while (i < n)
            {
                char c = text[i];
                if (c == '\n')
                {
                    output.Add(new Token { Text = "\n", Style = style, IsParagraph = true, SourceStart = sourceOffset + i });
                    i++;
                }
                else if (char.IsWhiteSpace(c))
                {
                    int j = i;
                    while (j < n && char.IsWhiteSpace(text[j]) && text[j] != '\n') j++;
                    output.Add(new Token { Text = text.Substring(i, j - i), Style = style, SourceStart = sourceOffset + i });
                    i = j;
                }
                else if (IsCjk(c))
                {
                    output.Add(new Token { Text = c.ToString(), Style = style, SourceStart = sourceOffset + i });
                    i++;
                }
                else
                {
                    int j = i;
                    while (j < n && !char.IsWhiteSpace(text[j]) && !IsCjk(text[j]) && text[j] != '\n') j++;
                    output.Add(new Token { Text = text.Substring(i, j - i), Style = style, SourceStart = sourceOffset + i });
                    i = j;
                }
            }
        }

        private static bool IsCjk(char c) =>
            (c >= 0x2E80 && c <= 0x9FFF) || (c >= 0xAC00 && c <= 0xD7AF) ||
            (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFF00 && c <= 0xFF60) ||
            (c >= 0x20000 && c <= 0x2FA1F);

        /// <summary>RGB 反色（补色）。对暗背景得亮色、对亮背景得暗色，保证任意主题下与背景强对比。</summary>
        private static Color Complement(Color c) =>
            new Color((byte)(255 - c.R), (byte)(255 - c.G), (byte)(255 - c.B), (byte)255);

        /// <summary>
        /// 未闭合标签字面高亮底色（独立路径）：显式设置则用设置值，否则自动取文本框背景的补色，
        /// 形成反色视频（inverse video），与主题无关始终突出。绝不参与文本颜色计算。
        /// </summary>
        private Color TagHighlightBackColor()
        {
            if (TagLiteralBackgroundColor.HasValue) return TagLiteralBackgroundColor.Value;
            return Complement(BackgroundColor);
        }

        /// <summary>
        /// 未闭合标签字面强调色（独立路径）：显式设置则用设置值，否则自动取文本框背景色本身
        /// （即高亮底色的反色），与补色带共同构成反色视频效果。绝不参与文本颜色计算。
        /// </summary>
        private Color TagHighlightForeColor()
        {
            if (TagLiteralTextColor.HasValue) return TagLiteralTextColor.Value;
            Color bg = BackgroundColor;
            return new Color(bg.R, bg.G, bg.B, (byte)255);
        }

        private float Measure(string text, RichTextStyle style)
        {
            // 注：当前 FontStashSharp 的 MeasureString 不支持字形样式参数，
            // 粗体/斜体带来的字宽增量很小，按基准字形测量用于折行足够精确。
            float scale = style.SizeScale;
            return Font.MeasureString(text).X * scale;
        }

        private void ClampScroll()
        {
            float maxOffset = Math.Min(0, Bounds.Height - _contentHeight);
            if (_verticalOffset > 0) _verticalOffset = 0;
            if (_verticalOffset < maxOffset) _verticalOffset = maxOffset;
        }

        private void ClampCaret()
        {
            if (_caret < 0) _caret = 0;
            if (_caret > _rtf.Length) _caret = _rtf.Length;
            if (_selAnchor.HasValue)
            {
                if (_selAnchor < 0) _selAnchor = 0;
                if (_selAnchor > _rtf.Length) _selAnchor = _rtf.Length;
            }
        }

        private int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

        private void ResetCaretBlink() { _caretBlink = 0; _caretOn = true; }

        private void EnsureCaretVisible()
        {
            if (_stops.Count == 0) return;
            var s = StopAt(_caret);
            float viewTop = -_verticalOffset;                       // 内容坐标系下视口顶
            float viewBottom = -_verticalOffset + Bounds.Height;    // 内容坐标系下视口底
            if (s.Y < viewTop) _verticalOffset += (viewTop - s.Y);
            else if (s.Y + s.Height > viewBottom) _verticalOffset -= (s.Y + s.Height - viewBottom);
            ClampScroll();
        }

        // ==================== 光标停靠点查询 ====================

        /// <summary>返回 SourceIndex &lt;= src 的最大停靠点（停靠点按源索引升序）。</summary>
        private CaretStop StopAt(int src)
        {
            if (_stops.Count == 0) return default;
            int lo = 0, hi = _stops.Count - 1, best = 0;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (_stops[mid].SourceIndex <= src) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return _stops[best];
        }

        /// <summary>将设计坐标命中点映射到源字符索引（用于点击/拖拽定位光标）。</summary>
        private int HitTestSource(Point designPt)
        {
            if (_lines.Count == 0) return 0;
            float cx = designPt.X - (Bounds.X + Padding);
            float cy = designPt.Y - (Bounds.Y + _verticalOffset);

            int li = -1;
            for (int i = 0; i < _lines.Count; i++)
            {
                if (cy >= _lines[i].Y && cy < _lines[i].Y + _lines[i].Height) { li = i; break; }
            }
            if (li < 0) li = (cy < _lines[0].Y) ? 0 : _lines.Count - 1;

            var line = _lines[li];
            if (line.Segments.Count == 0) return _lineStartSrc[li];

            int bestSrc = _lineStartSrc[li];
            float bestDist = float.MaxValue;
            foreach (var seg in line.Segments)
            {
                float segLeft = seg.X;
                float segW = Measure(seg.Text, seg.Style);
                float segRight = segLeft + segW;
                if (cx >= segLeft && cx <= segRight)
                {
                    int k = NearestChar(seg.Text, seg.Style, cx - segLeft);
                    return seg.SourceStart + k;
                }
                float dist = (cx < segLeft) ? (segLeft - cx) : (cx - segRight);
                if (dist < bestDist) { bestDist = dist; bestSrc = (cx < segLeft) ? seg.SourceStart : seg.SourceStart + seg.Text.Length; }
            }
            return bestSrc;
        }

        private int NearestChar(string text, RichTextStyle style, float localX)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int best = 0; float bestD = float.MaxValue;
            for (int k = 0; k <= text.Length; k++)
            {
                float w = Measure(text.Substring(0, k), style);
                float d = Math.Abs(w - localX);
                if (d < bestD) { bestD = d; best = k; }
            }
            return best;
        }

        // ==================== 渲染 ====================

        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            using (ctx.PushClip(Bounds))
            {
                Matrix transform = ctx.Transform;
                bool focused = HasFocus;

                // 背景
                ctx.BeginBatch();
                ctx.FillRectangle(Bounds, BackgroundColor);
                ctx.EndBatch();

                if (Font != null)
                {
                    float originX = Bounds.X + Padding;
                    // 斜体剪切矩阵：本引擎对 transformMatrix 按「列主序」施加（等效 v*M），故矩阵存储的 M21 才是「X 受 Y 影响」的水平剪切，
                    // 而 M12 在本引擎里会变成垂直错位（此前用 M12 即导致文字整体向下偏移、超出行高）。
                    // 目标变换：P(px, py) → (px - k*(py - lineY), py)，字符顶 (py=lineY) 处 X 位移为 0、字符底 (py=lineY+runH)
                    // X 位移 = -k*runH，顶边锚定、底边左移 → 标准 "/" 斜体，且完全不产生垂直位移。
                    // 系数取 0.15（≈标准 italic 8–10°），含全局缩放（典型 scale≈1.5）后最终视觉偏移 ≈ 0.15 * runH * scale。
                    var shear = Matrix.Identity;
                    shear.M21 = -0.15f;

                    // 1) 选区高亮（绘制在文本之下，不倾斜）
                    if (focused && HasSelection)
                    {
                        ctx.BeginBatch();
                        int a = SelectionStart, b = SelectionEnd;
                        foreach (var line in _lines)
                        {
                            float lineTop = Bounds.Y + _verticalOffset + line.Y;
                            foreach (var seg in line.Segments)
                            {
                                int segA = seg.SourceStart;
                                int segB = seg.SourceStart + seg.Text.Length;
                                int ovA = Math.Max(a, segA);
                                int ovB = Math.Min(b, segB);
                                if (ovB > ovA)
                                {
                                    float wPre = Measure(seg.Text.Substring(0, ovA - segA), seg.Style);
                                    float wSel = Measure(seg.Text.Substring(ovA - segA, ovB - ovA), seg.Style);
                                    float x = originX + seg.X + wPre;
                                    ctx.FillRectangle(
                                        new Rectangle((int)x, (int)lineTop, (int)wSel, (int)line.Height),
                                        SelectionBackgroundColor);
                                }
                            }
                        }
                        ctx.EndBatch();
                    }

                    // 2) 文本段（按斜体切换变换矩阵实现真正的字形水平倾斜：M21=-k，X 受 Y 影响；T(-M21*lineY) 锚定顶边避免幽灵空格与垂直错位）
                    {
                        Matrix currentMatrix = transform;
                        ctx.BeginBatch(transformMatrix: currentMatrix);
                        int li = 0;
                        foreach (var line in _lines)
                        {
                            float lineDrawY = Bounds.Y + _verticalOffset + line.Y;
                            foreach (var seg in line.Segments)
                            {
                                Matrix m = seg.Style.Italic
                                    ? transform * Matrix.CreateTranslation(-shear.M21 * lineDrawY, 0f, 0f) * shear
                                    : transform;
                                if (m != currentMatrix)
                                {
                                    ctx.EndBatch();
                                    ctx.BeginBatch(transformMatrix: m);
                                    currentMatrix = m;
                                }
                                float runH = seg.Style.SizeScale * Font.LineSpacing;
                                float drawY = lineDrawY + (line.Height - runH) / 2f;
                                Color col = seg.Style.Color ?? ForegroundColor;
                                if (seg.Style.IsTagLiteral)
                                {
                                    // 未闭合标签字面(literal)：以「文本框背景补色带 + 背景色文字」的反色视频突出显示，
                                    // 提示用户该标签尚未完成。颜色来自独立属性路径(TagLiteral*)，不污染文本着色。
                                    float w = Measure(seg.Text, seg.Style);
                                    ctx.FillRectangle(
                                        new Rectangle((int)(originX + seg.X), (int)lineDrawY, (int)w, (int)line.Height),
                                        TagHighlightBackColor());
                                    col = TagHighlightForeColor();
                                }
                                DrawRun(ctx.SpriteBatch, seg.Text, originX + seg.X, drawY, col, seg.Style, runH);
                            }
                            li++;
                        }
                        ctx.EndBatch();
                    }

                    // 3) 光标
                    if (focused && _caretOn && _stops.Count > 0)
                    {
                        ctx.BeginBatch();
                        var s = StopAt(_caret);
                        float ax = originX + s.X;
                        float ayTop = Bounds.Y + _verticalOffset + s.Y;
                        ctx.DrawLine(ax, ayTop + 2, ax, ayTop + s.Height - 2, CaretColor, 2f);
                        ctx.EndBatch();
                    }
                }

                // 边框（聚焦高亮）
                if (BorderStyle == BorderStyle.Normal)
                {
                    ctx.BeginBatch();
                    ctx.DrawRectangle(Bounds, focused ? BorderColorFocused : BorderColor, thickness: Theme.BorderThickness);
                    ctx.EndBatch();
                }
            }
        }

        private void DrawRun(SpriteBatch sb, string text, float x, float y, Color color, RichTextStyle style, float runH)
        {
            if (string.IsNullOrEmpty(text)) return;
            float scale = style.SizeScale;
            Vector2 pos = new Vector2(x, y);

            // 粗体：双绘伪粗体（兼容所有 IFont 实现，不依赖具体字体的字形加粗能力）。
            // 斜体：由 Draw 方法的剪切矩阵实现真正的字形倾斜（见文本段绘制块），此处仅作常规绘制。
            if (style.Bold)
            {
                Font.DrawString(sb, text, new Vector2(x + 1, y + 1), color,
                    0f, Vector2.Zero, new Vector2(scale, scale), SpriteEffects.None, 0f);
            }
            Font.DrawString(sb, text, pos, color,
                0f, Vector2.Zero, new Vector2(scale, scale), SpriteEffects.None, 0f);

            if (style.Underline)
            {
                float w = Measure(text, style);
                float uy = y + runH * 0.82f;
                sb.FillRectangle(new Rectangle((int)x, (int)uy, (int)w, 1), color);
            }
        }

        private void RaiseTextChanged()
        {
            TextChange?.Invoke(this, EventArgs.Empty);
            RaiseBindablePropertyChanged(nameof(RtfText));
            RaiseBindablePropertyChanged(nameof(Text));
        }
    }
}
