using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Rendering.Text;
using System;

namespace StoneEngine.GUI.Controls
{
    /// <summary>
    /// 单行文本输入框控件：支持键盘字符输入、退格删除、Ctrl+V 粘贴剪贴板、
    /// 光标闪烁指示、对齐方式、只读模式与最大长度限制。
    /// 文本变化触发 <see cref="TextChange"/> 事件。
    /// </summary>
    public partial class InputBox : Control, ITextControl, ITextInputControl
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

        /// <summary>内部文本变更事件（对外暴露为 <see cref="TextChange"/>）。</summary>
        protected event EventHandler _textChange;

        /// <summary>当前文本内容。</summary>
        protected string _text = "";

        /// <summary>光标闪烁计时（秒）。</summary>
        protected float flickerTimer = 0.0f;

        /// <summary>光标显示计时（秒，控制亮/灭切换）。</summary>
        protected float _flickerDisplayTimer = 0.0f;

        /// <summary>文本变化时触发。</summary>
        public event EventHandler TextChange
        {
            add { _textChange += value; }
            remove { _textChange -= value; }
        }

        /// <summary>输入字体（未显式设置时，由挂载回退解析为父容器或桌面默认字体）。</summary>
        public override IFont Font { get => base.Font; set => base.Font = value; }

        /// <summary>当前文本的测量尺寸（像素）。</summary>
        public Point TextSize
        {
            get
            {
                if (Font != null)
                {
                    return Font.MeasureString(Text).ToPoint();
                }
                return Point.Zero;
            }
        }

        /// <summary>文本内容（赋值会先清空再整体插入，并触发 <see cref="TextChange"/>）。</summary>
        public string Text
        {
            get { return _text; }
            set
            {
                ClearText();
                AppendText(value);
                OnTextChange(this, EventArgs.Empty);
            }
        }

        private Color? _enterColor;

        /// <summary>获得焦点时的边框颜色（null = 跟随主题 BorderFocused）。</summary>
        public Color EnterColor { get => _enterColor ?? Theme.BorderFocused; set => _enterColor = value; }

        private Color? _hightlightLineColor;

        /// <summary>下划线高亮色（未聚焦，null = 跟随主题 Border）。</summary>
        public Color HightlightLineColor { get => _hightlightLineColor ?? Theme.Border; set => _hightlightLineColor = value; }

        private Color? _enterHightlightLineColor;

        /// <summary>下划线高亮色（聚焦时，null = 跟随主题 BorderFocused）。</summary>
        public Color EnterHightlightLineColor { get => _enterHightlightLineColor ?? Theme.BorderFocused; set => _enterHightlightLineColor = value; }

        private Color? _foregroundColor;

        /// <summary>文本颜色（null = 跟随主题 Text）。</summary>
        public Color ForegroundColor { get => _foregroundColor ?? Theme.Text; set => _foregroundColor = value; }

        /// <summary>输入框背景色主题回退：输入表面色（凹陷感）。</summary>
        protected override Color DefaultBackgroundColor => Theme.SurfaceInput;

        /// <summary>文本对齐方式。</summary>
        public TextAlign TextAlign { get; set; } = TextAlign.Left;

        /// <summary>只读模式（禁止输入/粘贴/删除）。</summary>
        public bool IsReadOnly { get; set; } = false;

        /// <summary>最大文本长度（超出部分忽略）。</summary>
        public int MaximumLength { get; set; } = 16;

        /// <summary>是否绘制底部高亮线（false 时绘制普通边框）。</summary>
        public bool IsVisibleHighlightLine { get; set; } = false;

        /// <summary>光标插入位置索引（用于删除与插入定位）。</summary>
        public int LastIndex { get; set; } = 0;

        /// <inheritdoc/>
        public override ControlType ControlType { get; } = ControlType.TextControl;

        /// <summary>文本左右内边距（像素）。</summary>
        private const float TextPadding = 8f;

        /// <summary>创建输入框（默认 IBeam 光标、350×50、主题配色）。</summary>
        /// <param name="font">输入字体（可为 null，挂载时回退父容器或桌面默认字体）。</param>
        public InputBox(IFont font = null)
        {
            Font = font;
            DefaultCursor = MouseCursor.IBeam;
            Size = new Point(350, 50);
        }

        /// <inheritdoc/>
        protected override void UpdateCore(GameTime gameTime, ref InputState input)
        {
            base.UpdateCore(gameTime, ref input);
            if (HasFocus)
            {
                flickerTimer += (float)gameTime.ElapsedGameTime.TotalSeconds;
                // Ctrl+V：从剪贴板粘贴文本（过滤控制字符并受最大长度限制）
                if (CurrentKeyboardState.IsKeyDown(Keys.LeftControl) || CurrentKeyboardState.IsKeyDown(Keys.RightControl))
                {
                    if (CurrentKeyboardState.IsKeyDown(Keys.V) && PreviousKeyboardState.IsKeyUp(Keys.V))
                    {
                        string clipboardText = ClipboardHelper.GetText();
                        if (!string.IsNullOrEmpty(clipboardText))
                        {
                            for (int i = 0; i < clipboardText.Length; i++)
                            {
                                if (char.IsControl(clipboardText[i])) continue;
                                if (!IsReadOnly && _text.Length < MaximumLength)
                                {
                                    AppendCharacter(clipboardText[i]);
                                }
                            }
                        }
                    }
                }

                // 滚轮穿透防护：输入框获得焦点而鼠标恰好停留在外层可滚动容器
                // （如 Panel 的滚动条 / 滑块）上时，滚轮事件会被外层容器消费，
                // 表现为"输入框聚焦时滚轮仍能滑动滑块"。此处将滚轮标记为已消费，
                // 阻止祖先容器双重滚动（语义与 TextBox / TextArea 一致）。
                int wheelDelta = CurrentMouseState.ScrollWheelValue - PreviousMouseState.ScrollWheelValue;
                if (wheelDelta != 0)
                {
                    Desktop.WheelConsumed = true;
                }
            }
        }

        /// <inheritdoc/>
        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            if (!Visible) return;

            ctx.FillRectangle(Bounds, BackgroundColor, 0);
            DrawBackgroundImageLayer(ctx.SpriteBatch, Bounds);

            float maxTextWidth = Bounds.Width - TextPadding * 2;
            float lineSpacing = Font?.LineSpacing ?? 0;
            float textY = Bounds.Y + (Bounds.Height - lineSpacing) / 2f;

            // 文本超宽时截取尾部显示（类似"滚动查看"）
            string displayText = _text;
            if (TextSize.X > maxTextWidth)
            {
                int startIndex = Text.Length - (int)(maxTextWidth / TextSize.X * Text.Length);
                if (startIndex < 0) startIndex = 0;
                displayText = Text.Substring(startIndex);
            }

            Vector2 textPosition;
            float displayTextWidth = Font.MeasureString(displayText).X;
            switch (TextAlign)
            {
                case TextAlign.Center:
                    if (TextSize.X > maxTextWidth)
                    {
                        textPosition = new Vector2(Bounds.X + TextPadding, textY);
                    }
                    else
                    {
                        textPosition = new Vector2(Bounds.X + (Bounds.Width - displayTextWidth) / 2f, textY);
                    }
                    break;
                case TextAlign.Left:
                default:
                    textPosition = new Vector2(Bounds.X + TextPadding, textY);
                    break;
            }

            ctx.DrawString(Font, displayText, textPosition, ForegroundColor);

            // 光标闪烁：0.8s 周期内亮 0.25s
            if (flickerTimer >= 0.8f)
            {
                _flickerDisplayTimer += (float)gameTime.ElapsedGameTime.TotalSeconds;
                Vector2 cursorTextSize = Font.MeasureString(displayText);
                float cursorX = textPosition.X + cursorTextSize.X + 2f;
                float cursorY = textPosition.Y;
                if (cursorTextSize.X > maxTextWidth)
                {
                    cursorX = textPosition.X + maxTextWidth - 2f;
                }
                ctx.DrawLine(cursorX, cursorY, cursorX, cursorY + lineSpacing, ForegroundColor, 2f, 0);
                if (_flickerDisplayTimer >= 0.25f || !HasFocus)
                {
                    flickerTimer = 0;
                    _flickerDisplayTimer = 0;
                }
            }

            // 底部高亮线 或 普通边框（聚焦时换色）
            if (IsVisibleHighlightLine)
            {
                Color lineColor = HasFocus ? EnterHightlightLineColor : HightlightLineColor;
                if (HasRoundedCorners)
                {
                    // 下划线在圆角工作区内改成胶囊形：两端不再直切，宽度/位置保持原语义。
                    int thickness = Math.Max(2, (int)MathF.Ceiling(2.5f));
                    var lineRect = new Rectangle(Bounds.X, Bounds.Bottom - thickness,
                        Math.Max(1, Bounds.Width), thickness);
                    int radius = Math.Min(AppearanceEffect.EffectiveRadius(Bounds), thickness / 2);
                    ctx.FillRoundedRectangle(lineRect, Math.Max(1, radius), lineColor);
                }
                else
                {
                    ctx.DrawLine(
                        Bounds.X, Bounds.Bottom,
                        Bounds.Right, Bounds.Bottom,
                        lineColor, 2.5f, 0);
                }
            }
            else
            {
                ctx.DrawRectangle(Bounds, HasFocus ? EnterColor : BorderColor, 2, 0);
            }
        }

        /// <summary>字符输入处理：追加字符（受只读/长度限制）与退格删除（按光标位置）。</summary>
        protected void EnterTextTnput(object sender, GuiTextInputEventArgs e)
        {
            if (!IsReadOnly && _text.Length < MaximumLength)
            {
                if (!char.IsControl(e.Character))
                {
                    AppendCharacter(e.Character);
                }
            }
            if (e.Key == Keys.Back && _text.Length > 0)
            {
                if (LastIndex > 0)
                {
                    _text = _text.Remove(LastIndex - 1, 1);
                    LastIndex--;
                }
                else
                {
                    _text = Text.Remove(0, 1);
                }
            }
        }

        /// <summary>触发 <see cref="TextChange"/> 并广播可绑定属性变化（供数据绑定使用）。</summary>
        protected internal virtual void OnTextChange(object sender, EventArgs args)
        {
            _textChange?.Invoke(this, args);
            RaiseBindablePropertyChanged(nameof(Text));
        }

        /// <inheritdoc/>
        protected internal override void OnKeyPress(object sender, GuiTextInputEventArgs e)
        {
            EnterTextTnput(sender, e);
            base.OnKeyPress(sender, e);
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
            LastIndex = 0;
        }

        /// <summary>
        /// 返回文本光标在控件客户区内的位置（设计坐标），供 IME 钩子定位候选/组合窗口。
        /// X 为光标处（TextPadding + 从开头到光标索引的文本宽度），Y 为控件底部（候选框自然向下展开）。
        /// </summary>
        public Point GetCaretLocation()
        {
            int caretX = Bounds.Left + (int)TextPadding;
            int caretY = Bounds.Bottom;

            if (Font != null)
            {
                int idx = Math.Clamp(LastIndex, 0, _text.Length);
                string measured = idx > 0 ? _text.Substring(0, idx) : string.Empty;
                if (measured.Length > 0)
                    caretX = Bounds.Left + (int)TextPadding + (int)Math.Round(Font.MeasureString(measured).X);
            }

            return new Point(caretX, caretY);
        }

        /// <summary>在光标位置插入文本（光标随后移到插入内容之后）。</summary>
        /// <param name="text">要插入的文本。</param>
        public void AppendText(string text)
        {
            if (LastIndex > _text.Length)
            {
                LastIndex = _text.Length;
            }
            _text = _text.Insert(LastIndex, text);
            LastIndex += text.Length;
        }
    }
}
