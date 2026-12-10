using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Rendering.Text;
using System;
using System.Collections.Generic;

namespace StoneEngine.GUI.Controls
{
    /// <summary>
    /// 多行文本框控件：支持多行文本输入（Enter 换行）、自动折行、退格删除、Ctrl+V 粘贴、
    /// 光标闪烁、聚焦行高亮（选中线）、滚轮滚动与末行自动跟随（<see cref="TextBox"/> 滚动语义）。
    /// 文本变化触发 <see cref="TextChange"/> 事件。
    /// </summary>
    public partial class TextBox : Control, ITextControl, ITextInputControl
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

        /// <summary>启用裁剪的光栅状态（文本超出控件区域时裁剪）。</summary>

        /// <summary>完整文本内容（含 \n 换行）。</summary>
        string _text = string.Empty;

        /// <summary>垂直滚动偏移（像素，负值 = 内容上移）。</summary>
        float _verticalOffset = 0;

        /// <summary>折行后的文本行集合。</summary>
        List<string> _lines = new List<string>();

        /// <summary>光标闪烁计时（秒）。</summary>
        float _flickerTimer = 0.0f;

        /// <summary>光标显示计时（秒，控制亮/灭切换）。</summary>
        float _flickerDisplayTimer = 0.0f;

        /// <summary>光标插入位置索引（用于删除与插入定位）。</summary>
        int _lastIndex = 0;

        /// <summary>文本与边框的内边距（像素），换行宽度与绘制起点均扣除。</summary>
        private const float TextPadding = 4f;

        /// <summary>内部文本变更事件（对外暴露为 <see cref="TextChange"/>）。</summary>
        event EventHandler _textChange;

        /// <inheritdoc/>
        public override ControlType ControlType => ControlType.ClippingControl;

        /// <summary>文本框背景色主题回退：输入表面色（凹陷感）。</summary>
        protected override Color DefaultBackgroundColor => Theme.SurfaceInput;

        /// <summary>创建多行文本框（默认 512 宽 × 一行高，主题配色，IBeam 光标）。</summary>
        /// <param name="font">文本字体（可为 null，挂载时回退父容器或桌面默认字体）。</param>
        public TextBox(IFont font = null)
        {
            Font = font;
            BorderStyle = BorderStyle.Normal;
            Size = new Point(512, (int)(font?.LineSpacing ?? 20));
            DefaultCursor = MouseCursor.IBeam;
            UpdateLines();
        }

        /// <summary>字体经挂载回退解析赋值后，按新字体重折行并保证至少一行可见高度。</summary>
        protected override void OnFontChanged()
        {
            if (Font != null && Height < (int)Font.LineSpacing)
            {
                Height = (int)Font.LineSpacing;
            }
            UpdateLines();
        }

        /// <summary>文本字体（未显式设置时，由挂载回退解析为父容器或桌面默认字体）。</summary>
        public override IFont Font { get => base.Font; set => base.Font = value; }

        /// <summary>文本内容（赋值会先清空再整体插入，并触发 <see cref="TextChange"/> 与重新折行）。</summary>
        public string Text
        {
            get
            {
                return _text;
            }
            set
            {
                ClearText();
                AppendText(value);
                OnTextChange(this, EventArgs.Empty);
                UpdateLines();
            }
        }

        /// <summary>父容器（变更时重新折行以适配新宽度）。</summary>
        public override Control Parent
        {
            get => base.Parent;
            set
            {
                base.Parent = value;
                UpdateLines();
            }
        }

        /// <summary>控件尺寸（变更时重新折行以适配新宽度）。</summary>
        public override Point Size
        {
            get => base.Size;
            set
            {
                base.Size = value;
                UpdateLines();
            }
        }

        private Color? _foregroundColor;

        /// <summary>文本颜色（null = 跟随主题 Text）。</summary>
        public Color ForegroundColor { get => _foregroundColor ?? Theme.Text; set => _foregroundColor = value; }

        private Color? _enterColor;

        /// <summary>聚焦时的边框颜色（null = 跟随主题 BorderFocused）。</summary>
        public Color EnterColor { get => _enterColor ?? Theme.BorderFocused; set => _enterColor = value; }

        private Color? _selectLineBackgroundColor;

        /// <summary>聚焦行的背景高亮色（null = 跟随主题 Accent 半透明 30）。</summary>
        public Color SelectLineBackgroundColor
        {
            get
            {
                if (_selectLineBackgroundColor.HasValue) return _selectLineBackgroundColor.Value;
                var accent = (Color)Theme.Accent;
                return new Color(accent.R, accent.G, accent.B, (byte)30);
            }
            set => _selectLineBackgroundColor = value;
        }

        private Color? _selectLineBorderColor;

        /// <summary>聚焦行的边框高亮色（null = 跟随主题 AccentMuted）。</summary>
        public Color SelectLineBorderColor { get => _selectLineBorderColor ?? Theme.AccentMuted; set => _selectLineBorderColor = value; }

        /// <summary>只读模式（禁止输入/粘贴/删除）。</summary>
        public bool IsReadOnly { get; set; } = false;

        /// <summary>最大文本长度（超出部分忽略）。</summary>
        public int MaximumLength { get; set; } = short.MaxValue;

        /// <summary>折行后的文本行快照（只读）。</summary>
        public string[] Lines { get { return _lines.ToArray(); } }

        /// <summary>文本变化时触发。</summary>
        public event EventHandler TextChange
        {
            add { _textChange += value; }
            remove { _textChange -= value; }
        }

        private float TotalHeight
        {
            get
            {
                if (_lines.Count > 0)
                {
                    // 资产构建期可能先设 Text 后解析字体（Font 仍为 null）：
                    // 用 20px 兜底而不是 NRE（否则"无 font 的 TextBox 资产"会直接崩掉整个编辑器）。
                    return (Font?.LineSpacing ?? 20f) * _lines.Count;
                }
                return 0;
            }
        }

        protected override void UpdateCore(GameTime gameTime, ref InputState input)
        {
            base.UpdateCore(gameTime, ref input);
            // base.Update 会派发 OnClicked 等事件，处理器可能移除本控件（如主题切换重建 UI），移除后停止处理
            if (Desktop == null) return;
            if (HasFocus)
            {
                _flickerTimer += (float)gameTime.ElapsedGameTime.TotalSeconds;
                //处理快捷键Ctrl + V粘贴
                if ((CurrentKeyboardState.IsKeyDown(Keys.LeftControl) || 
                    CurrentKeyboardState.IsKeyDown(Keys.RightControl)) &&
                    CurrentKeyboardState.IsKeyDown(Keys.V) && 
                    PreviousKeyboardState.IsKeyUp(Keys.V))
                {
                    string clipboardText = ClipboardHelper.GetText();
                    for (int i = 0; i < clipboardText.Length; i++)
                    {
                        if (!IsReadOnly && _text.Length < MaximumLength)
                        {
                            AppendCharacter(clipboardText[i]);
                        }
                    }
                    UpdateLines();
                }
            }
            // 滚轮：文本框处于输入激活态（获得焦点）或悬停于可滚内容时，独占滚轮并阻止外层容器滚动条双滚。
            bool pointerOverBox = Bounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position))
                                   && Desktop.HoveredControl == this;
            bool claimWheel = HasFocus || (pointerOverBox && TotalHeight > Bounds.Height);
            if (claimWheel)
            {
                int scrollWheelValueDelta = CurrentMouseState.ScrollWheelValue - PreviousMouseState.ScrollWheelValue;
                if (scrollWheelValueDelta != 0)
                {
                    // 焦点激活态下阻止容器滚动条滚动（满足“输入时容器不滚动”）
                    Desktop.WheelConsumed = true;
                    // 与 EnsureLastLineVisible 相同的 clamp 语义：内容顶部不出 Bounds.Top，底部不留空白
                    int delta = (int)(scrollWheelValueDelta * 0.1f);
                    float maxScroll = Math.Max(0, TotalHeight - Bounds.Height);
                    _verticalOffset = Math.Clamp(_verticalOffset + delta, -maxScroll, 0f);
                }
            }
        }

        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            // 内容：裁剪到文本框范围（PushClip 自动与祖先裁剪取交集，滚动出界部分不可见）
            using (ctx.PushClip(Bounds))
            {
                ctx.BeginBatch();
                {
                    ctx.FillRectangle(Bounds, BackgroundColor);
                }
                ctx.EndBatch();

                ctx.BeginBatch();
                {
                    if (HasFocus)
                    {
                        Rectangle lineRect = new Rectangle(
                            new Point(Bounds.X, _lines.Count > 0 ? (int)(Bounds.Y + _verticalOffset + (_lines.Count - 1) * Font.LineSpacing) : Bounds.Y),
                            new Point(Bounds.Width, (int)Font.LineSpacing)
                            );
                        ctx.FillRectangle(lineRect, SelectLineBackgroundColor);
                        ctx.DrawRectangle(lineRect, SelectLineBorderColor);
                    }
                    if (_lines.Count > 0)
                    {
                        float startX = Bounds.X + TextPadding;
                        float startY = Bounds.Y;
                        for (int i = 0; i < _lines.Count; i++)
                        {
                            ctx.DrawString(
                                Font,
                                _lines[i],
                                new Vector2(startX, startY + _verticalOffset + i * Font.LineSpacing),
                                ForegroundColor
                            );
                        }
                    }
                    if (_flickerTimer >= 0.8f)
                    {
                        _flickerDisplayTimer += (float)gameTime.ElapsedGameTime.TotalSeconds;
                        string lastLine = _lines.Count > 0 ? _lines[^1] : string.Empty;
                        Vector2 textSize = Font.MeasureString(lastLine);
                        int cursorLineIndex = Math.Max(0, _lines.Count - 1);
                        Vector2 textPosition = new Vector2(Bounds.X + TextPadding, Bounds.Y + _verticalOffset + cursorLineIndex * Font.LineSpacing);
                        float cursorX = textPosition.X + textSize.X + 2f;
                        float y1 = textPosition.Y;
                        float y2 = textPosition.Y + Font.LineSpacing;
                        ctx.DrawLine(cursorX, y1, cursorX, y2, ForegroundColor, 2f);
                        if (_flickerDisplayTimer >= 0.25f || !HasFocus)
                        {
                            _flickerTimer = 0;
                            _flickerDisplayTimer = 0;
                        }
                    }
                }
                ctx.EndBatch();
            }

            // 边框（不受裁剪影响）
            if (BorderStyle == BorderStyle.Normal)
            {
                ctx.BeginBatch();
                ctx.DrawRectangle(Bounds, HasFocus ? EnterColor : BorderColor, thickness: Theme.BorderThickness);
                ctx.EndBatch();
            }
        }

        /// <summary>字符输入处理：追加可打印字符（Enter 转 \n）、退格删除，随后重新折行。</summary>
        protected void EnterTextTnput(object sender, GuiTextInputEventArgs e)
        {
            if (!IsReadOnly && _text.Length < MaximumLength)
            {
                // 处理可打印字符
                if (!char.IsControl(e.Character))
                {
                    AppendCharacter(e.Character);
                }
                //处理回车
                if (e.Character == '\r')
                {
                    AppendCharacter('\n');
                }
                UpdateLines();
            }
            //处理退格键
            if (e.Key == Keys.Back && _text.Length > 0)
            {
                if (_lastIndex > 0)
                {
                    _text = _text.Remove(_lastIndex - 1, 1); // 删除LastIndex - 1位置的字符
                    _lastIndex--;
                    if (_lastIndex == 0)
                    {
                        _lines.Clear();
                    }
                }
                else
                {
                    _text = _text.Remove(0, 1); // 删除第一个字符
                }
                UpdateLines();
            }
        }

        protected internal override void OnKeyPress(object sender, GuiTextInputEventArgs e)
        {
            EnterTextTnput(sender, e);
            base.OnKeyPress(sender, e);
        }

        /// <summary>触发 <see cref="TextChange"/> 并广播可绑定属性变化（供数据绑定使用）。</summary>
        protected internal virtual void OnTextChange(object sender, EventArgs args)
        {
            _textChange?.Invoke(this, args);
            RaiseBindablePropertyChanged(nameof(Text));
        }

        /// <summary>按可用宽度重新折行，并执行末行自动跟随滚动。</summary>
        protected void UpdateLines()
        {
            // 共享换行器：按可用宽度（扣除两侧内边距）折行，保留空行，\r\n 归一化
            _lines = TextWrapping.Wrap(_text, Font, Width - TextPadding * 2);
            // 自动滚动：新行超出底部时最小幅度下滚保持末行可见；末行删除后自动上滚，消除底部空白
            EnsureLastLineVisible();
        }

        /// <summary>
        /// 标准文本框自动滚动：光标（末行）恒定可见。
        /// 内容不足一屏时偏移归零（顶格显示）；
        /// 内容溢出时，唯一能让末行完整可见的偏移就是末行贴底（-maxScroll）——
        /// 新行超出底边时下滚到该值（最小幅度跟随），行数减少时上滚到该值（消除底部空白）。
        /// </summary>
        private void EnsureLastLineVisible()
        {
            float viewHeight = Bounds.Height;
            float contentHeight = TotalHeight;
            if (contentHeight <= viewHeight)
            {
                _verticalOffset = 0;
                return;
            }
            _verticalOffset = -(contentHeight - viewHeight);
        }

        /// <summary>在光标位置追加一个字符。</summary>
        /// <param name="character">字符。</param>
        public void AppendCharacter(char character)
        {
            AppendText(character.ToString());
        }

        /// <summary>清空文本并将光标归零。</summary>
        public void ClearText()
        {
            _text = string.Empty;
            _lastIndex = 0;
        }

        /// <summary>在光标位置插入文本（光标随后移到插入内容之后）。</summary>
        /// <param name="text">要插入的文本。</param>
        public void AppendText(string text)
        {
            if (_lastIndex > _text.Length)
            {
                _lastIndex = _text.Length;   // 如果超出范围，则设置为字符串末尾 
            }
            // 在末尾插入文本  
            _text = _text.Insert(_lastIndex, text);
 
            _lastIndex += text.Length;
        }
    }
}
