using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Rendering.Text;
using System;
using System.Globalization;
using System.Text;

namespace StoneEngine.GUI.Controls
{
    /// <summary>数值变化事件参数：携带变化前后的值。</summary>
    public class ValueChangedEventArgs : EventArgs
    {
        /// <summary>变化前的值。</summary>
        public decimal OldValue { get; }

        /// <summary>变化后的值。</summary>
        public decimal NewValue { get; }

        /// <summary>创建事件参数。</summary>
        /// <param name="oldValue">变化前的值。</param>
        /// <param name="newValue">变化后的值。</param>
        public ValueChangedEventArgs(decimal oldValue, decimal newValue)
        {
            OldValue = oldValue;
            NewValue = newValue;
        }
    }

    /// <summary>
    /// 数值微调输入框（WinForms NumericUpDown 风格）：[-] 数值输入框 [+] 三段式组合控件，
    /// 用于需要精确数值调整的场景。
    ///
    /// - <b>可编辑</b>：输入框可直接键入数值，仅接受数字字符——数字以外的所有输入
    ///   （键入字符、IME 组合结果、粘贴内容）一律拦截或清洗；回车 / 失焦提交，
    ///   ESC 还原，无效文本自动回退为当前值。
    /// - <b>可微调</b>：+/- 按钮与上下方向键按 <see cref="Increment"/> 步进；
    ///   所有提交路径统一钳制到 [Minimum, Maximum]。
    /// - 基于 <see cref="CompositeControl"/>：Enabled/Visible 整体级联开箱即用；
    ///   内部采用固定几何 + <see cref="AnchorStyles"/> 锚定布局——输入框随控件
    ///   拉伸、两枚按钮贴左右边并保持等高。
    /// </summary>
    public class NumericUpDown : CompositeControl
    {
        /// <summary>左右微调按钮宽度（像素）。</summary>
        public const int ButtonWidth = 36;

        /// <summary>按钮与输入框的间距（像素）。</summary>
        public const int Spacing = 6;

        private Button _downButton;
        private NumericInputBox _input;
        private Button _upButton;

        private decimal _minimum;
        private decimal _maximum = 100;
        private decimal _increment = 1;
        private int _decimalPlaces;
        private decimal _value;

        private readonly char _decimalSeparator;
        private readonly char _negativeSign;

        /// <summary>值变化事件（按钮步进 / 方向键 / 提交解析 / 程序化赋值，凡实际变化均触发）。</summary>
        public event EventHandler<ValueChangedEventArgs> ValueChanged;

        /// <summary>最小值（与 <see cref="Maximum"/> 的大小关系自动整理，不抛异常）。</summary>
        public decimal Minimum
        {
            get => _minimum;
            // 经 Value setter 重新钳制当前值 + 刷新文本 + 按需触发事件
            set { _minimum = value; Value = _value; }
        }

        /// <summary>最大值（与 <see cref="Minimum"/> 的大小关系自动整理，不抛异常）。</summary>
        public decimal Maximum
        {
            get => _maximum;
            set { _maximum = value; Value = _value; }
        }

        /// <summary>步进量（+/- 按钮与上下方向键每次的增量，可为小数）。</summary>
        public decimal Increment { get => _increment; set => _increment = value; }

        /// <summary>小数位数（0 = 整数；&gt; 0 时输入框放行小数点并按此位数格式化显示）。</summary>
        public int DecimalPlaces
        {
            get => _decimalPlaces;
            set { _decimalPlaces = Math.Max(0, value); RefreshText(); }
        }

        /// <summary>
        /// 当前值（自动钳制到 [Minimum, Maximum]，变更触发 <see cref="ValueChanged"/>
        /// 并刷新输入框文本；注意程序化赋值会覆盖输入框中尚未提交的键入内容）。
        /// </summary>
        public decimal Value
        {
            get => _value;
            set
            {
                decimal clamped = Math.Clamp(value, Math.Min(_minimum, _maximum), Math.Max(_minimum, _maximum));
                bool changed = clamped != _value;
                decimal old = _value;
                _value = clamped;
                RefreshText();
                if (changed) ValueChanged?.Invoke(this, new ValueChangedEventArgs(old, _value));
            }
        }

        /// <summary>当前范围是否允许负数（任一边为负即允许输入负号）。</summary>
        private bool AllowsNegative => Math.Min(_minimum, _maximum) < 0;

        /// <summary>创建数值微调输入框（默认 220×40、范围 0~100、步进 1、0 位小数）。</summary>
        /// <param name="font">字体（可为 null，挂载时回退父容器或桌面默认字体）。</param>
        public NumericUpDown(IFont font = null) : base(font)
        {
            var format = CultureInfo.CurrentCulture.NumberFormat;
            _decimalSeparator = format.NumberDecimalSeparator.Length > 0 ? format.NumberDecimalSeparator[0] : '.';
            _negativeSign = format.NegativeSign.Length > 0 ? format.NegativeSign[0] : '-';

            // 触发锚定重排：子控件立即贴合新尺寸（输入框充满中段、按钮贴边等高）
            Size = new Point(220, 40);
            // 输入框显示初始值
            RefreshText();
        }

        /// <summary>
        /// 构建内部子控件。采用<b>固定几何 + 锚定</b>而非 LayoutsFlags 一次性排布：
        /// 本控件后续任意时刻改变 Size，子控件都会自动重排到正确几何
        /// （输入框 Left|Right|Top|Bottom 拉伸，按钮贴边拉伸高度）。
        /// </summary>
        protected override void BuildLayout()
        {
            // 以基类当前尺寸（Panel 默认 480×270）为基准布防；
            // 锚定基准距离在 AddControl（Parent setter）时按该几何捕获。
            var basis = Size;

            _downButton = new Button(Font)
            {
                Name = "DownButton",
                Text = "-",
                Location = Point.Zero,
                Size = new Point(ButtonWidth, basis.Y),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Bottom,
            };
            _downButton.Click += (s, e) => DownButton();
            AddControl(_downButton);

            _input = new NumericInputBox(this, Font)
            {
                Name = "ValueInput",
                TextAlign = TextAlign.Center,
                Location = new Point(ButtonWidth + Spacing, 0),
                Size = new Point(basis.X - (ButtonWidth + Spacing) * 2, basis.Y),
                Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom,
            };
            AddControl(_input);

            _upButton = new Button(Font)
            {
                Name = "UpButton",
                Text = "+",
                Location = new Point(basis.X - ButtonWidth, 0),
                Size = new Point(ButtonWidth, basis.Y),
                Anchor = AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom,
            };
            _upButton.Click += (s, e) => UpButton();
            AddControl(_upButton);
        }

        /// <summary>数值加一档（+ 按钮 / 上方向键）：先提交输入框当前文本再步进。</summary>
        public void UpButton()
        {
            CommitInput();
            Value = _value + _increment;
        }

        /// <summary>数值减一档（- 按钮 / 下方向键）：先提交输入框当前文本再步进。</summary>
        public void DownButton()
        {
            CommitInput();
            Value = _value - _increment;
        }

        /// <summary>
        /// 提交输入框文本：解析成功则钳制为新值（触发事件）；失败（空 / 残缺 / 非数值）
        /// 则还原为当前值。回车、失焦、步进按钮都会走到这里。
        /// </summary>
        public void CommitInput()
        {
            if (decimal.TryParse(_input.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal parsed))
            {
                Value = parsed;
            }
            else
            {
                CancelInput();
            }
        }

        /// <summary>放弃输入框文本，还原为当前值的格式化显示（ESC / 无效提交）。</summary>
        public void CancelInput()
        {
            RefreshText();
        }

        /// <summary>
        /// 判断字符能否进入输入框：数字恒放行；负号仅范围允许负数且文本未含负号时放行；
        /// 小数点仅 <see cref="DecimalPlaces"/> &gt; 0 且文本未含小数点时放行；其余全部拦截。
        /// </summary>
        public bool IsInputCharAllowed(char c)
        {
            if (char.IsAsciiDigit(c)) return true;
            string text = _input.Text;
            if (c == _negativeSign && AllowsNegative && !text.Contains(_negativeSign)) return true;
            if (c == _decimalSeparator && _decimalPlaces > 0 && !text.Contains(_decimalSeparator)) return true;
            return false;
        }

        /// <summary>把当前值按 <see cref="DecimalPlaces"/> 位数格式化写入输入框。</summary>
        private void RefreshText()
        {
            _input.Text = _value.ToString("F" + _decimalPlaces, CultureInfo.CurrentCulture);
        }

        /// <summary>
        /// 数值输入框：在 <see cref="InputBox"/> 基础上做数值过滤——
        /// 数字以外的字符输入（含 IME 组合结果）全部吞掉；回车提交 / ESC 还原 /
        /// 上下方向键步进交给宿主 <see cref="NumericUpDown"/> 处理；失焦自动提交；
        /// 粘贴（Ctrl+V 走 AppendCharacter，绕过字符过滤路径）每帧清洗为合法数值文本。
        /// </summary>
        private sealed class NumericInputBox : InputBox
        {
            private readonly NumericUpDown _owner;

            public NumericInputBox(NumericUpDown owner, IFont font) : base(font)
            {
                _owner = owner;
                MaximumLength = 32;
            }

            protected internal override void OnKeyPress(object sender, GuiTextInputEventArgs e)
            {
                // 回车的字符路径：MonoGame TextInput 对 Enter 派发 '\r'
                if (e.Key == Keys.Enter || e.Character == '\r')
                {
                    _owner.CommitInput();
                    e.Handled = true;
                    return;
                }
                if (e.Key == Keys.Escape)
                {
                    _owner.CancelInput();
                    e.Handled = true;
                    return;
                }
                // 控制键（退格 / 删除）放行到基类处理，走 EnterTextTnput 的原生删除逻辑
                if (e.Key == Keys.Back || e.Key == Keys.Delete || char.IsControl(e.Character))
                {
                    base.OnKeyPress(sender, e);
                    return;
                }
                if (!_owner.IsInputCharAllowed(e.Character))
                {
                    // 数值过滤：数值以外的可打印字符一律拦截（不插入、不向父容器冒泡）
                    e.Handled = true;
                    return;
                }
                base.OnKeyPress(sender, e);
            }

            protected internal override void OnKeyDown(object sender, KeyEventArgs e)
            {
                switch (e.TKey)
                {
                    case Keys.Up:
                        _owner.UpButton();
                        e.Handled = true;
                        return;
                    case Keys.Down:
                        _owner.DownButton();
                        e.Handled = true;
                        return;
                    case Keys.Enter:
                        _owner.CommitInput();
                        e.Handled = true;
                        return;
                    case Keys.Escape:
                        _owner.CancelInput();
                        e.Handled = true;
                        return;
                }
                base.OnKeyDown(sender, e);
            }

            protected internal override void OnLeave(object sender, EventArgs e)
            {
                // 失焦自动提交（点击 +/- 按钮、切换焦点、整体禁用级联等路径均会到达这里）
                _owner.CommitInput();
                base.OnLeave(sender, e);
            }

            protected override void UpdateCore(GameTime gameTime, ref InputState input)
            {
                base.UpdateCore(gameTime, ref input);
                // 粘贴内容绕过 OnKeyPress 过滤，每帧统一清洗
                SanitizeText();
            }

            /// <summary>
            /// 清洗文本：只保留数字、首个小数点（需允许小数）与开头负号（需允许负数），
            /// 其余字符全部丢弃；文本被修改时同步钳制光标位置。
            /// </summary>
            private void SanitizeText()
            {
                if (string.IsNullOrEmpty(_text)) return;
                var sb = new StringBuilder(_text.Length);
                bool hasSeparator = false;
                foreach (char c in _text)
                {
                    if (char.IsAsciiDigit(c))
                    {
                        sb.Append(c);
                    }
                    else if (c == _owner._decimalSeparator && _owner._decimalPlaces > 0 && !hasSeparator)
                    {
                        hasSeparator = true;
                        sb.Append(c);
                    }
                    else if (c == _owner._negativeSign && sb.Length == 0 && _owner.AllowsNegative)
                    {
                        sb.Append(c);
                    }
                }
                if (sb.Length != _text.Length)
                {
                    _text = sb.ToString();
                    LastIndex = Math.Clamp(LastIndex, 0, _text.Length);
                }
            }
        }
    }
}