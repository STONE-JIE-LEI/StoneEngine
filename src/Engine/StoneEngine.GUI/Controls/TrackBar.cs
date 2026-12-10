using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Core;
using System;

namespace StoneEngine.GUI.Controls
{
    /// <summary>
    /// 滑动条控件：通过拖拽滑块在 <see cref="Minimum"/> ~ <see cref="Maximum"/> 范围内选择整数值，
    /// 支持水平/垂直两种方向与刻度吸附（<see cref="TickFrequency"/>）。
    /// 拖拽过程触发 <see cref="Scroll"/>，值变化触发 <see cref="ValueChanged"/>。
    /// </summary>
    public partial class TrackBar : Control
    {
        private int _maximum = 100;
        private int _minimum = 0;
        private int _tickFrequency = 1;
        private int _value = 0;

        private bool _isDragging = false;
        private Point _dragStartPosition;
        private int _dragStartValue;

        private event EventHandler _scroll;
        private event EventHandler _valueChanged;

        /// <summary>最大值（不允许小于 0 或小于 <see cref="Minimum"/>）。</summary>
        public int Maximum
        {
            get => _maximum;
            set => _maximum = value < 0 || value < Minimum ? _maximum : value;
        }

        /// <summary>最小值（不允许小于 0 或大于 <see cref="Maximum"/>）。</summary>
        public int Minimum
        {
            get => _minimum;
            set => _minimum = value < 0 || value > Maximum ? _minimum : value;
        }

        /// <summary>刻度步长（值按此步长吸附；0 表示不平滑吸附）。</summary>
        public int TickFrequency
        {
            get => _tickFrequency;
            set => _tickFrequency = value < 0 ? _tickFrequency : value;
        }

        /// <summary>当前值（自动钳制到 <see cref="Minimum"/> ~ <see cref="Maximum"/> 并按刻度吸附）。</summary>
        public int Value
        {
            get => _value;
            set
            {
                int clampedValue = Math.Clamp(value, Minimum, Maximum);
                _value = TickFrequency > 0 ? clampedValue / TickFrequency * TickFrequency : clampedValue;
                OnValueChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>该绝对点是否落在可拖拽区域（轨道 + 滑块伸出部分）。编辑期命中用。</summary>
        public bool HitTestValueArea(Point absolutePoint) => Bounds.Contains(absolutePoint);

        /// <summary>
        /// 按绝对设计坐标换算数值（编辑期拖拽滑块用）：水平取 X 比例，垂直取 1-Y 比例（值向上增长）。
        /// 不做 clamp 之外的副作用，调用方自行赋给 <see cref="Value"/>。
        /// </summary>
        public bool TrySetValueFromAbsolutePoint(Point absolutePoint, out int value)
        {
            value = Value;
            RectangleF track = ProgressBounds;
            if (track.Width <= 0f || track.Height <= 0f) return false;
            float percent = Orientation == TabOrientation.Horizontal
                ? (absolutePoint.X - track.X) / track.Width
                : 1f - (absolutePoint.Y - track.Y) / track.Height;
            percent = Math.Clamp(percent, 0f, 1f);
            int range = Maximum - Minimum;
            value = Minimum + (int)MathF.Round(percent * range);
            return true;
        }

        /// <summary>滑动条方向（水平/垂直）。</summary>
        public TabOrientation Orientation { get; set; } = TabOrientation.Horizontal;

        /// <summary>控件边界（含滑块伸出部分）。
        /// <para>★ 尺寸完全取自 <see cref="Control.Size"/>，**不再按方向转置**：转置会让
        /// "控件实际占据的矩形"与资产里的 width/height 永久不一致，编辑器工作区/选中框
        /// 按数据尺寸算 ⇒ 切方向后永远是旧的那一个（用户报障"工作区根本没同步"）。
        /// 方向只决定"值增长方向"（水平向右 / 垂直向上），尺寸由数据决定。</para>
        /// </summary>
        public override Rectangle Bounds
        {
            get
            {
                if (Orientation == TabOrientation.Horizontal)
                    return new Rectangle(AbsoluteLocation.X, AbsoluteLocation.Y - 5, Size.X, Size.Y + 10);
                else
                    return new Rectangle(AbsoluteLocation.X - 5, AbsoluteLocation.Y, Size.X + 10, Size.Y);
            }
        }

        /// <summary>轨道区域（进度背景）边界：直接用控件尺寸。</summary>
        protected RectangleF ProgressBounds
            => new RectangleF(AbsoluteLocation.ToVector2(), Size.ToVector2());

        /// <summary>已填充部分（当前值对应）边界。</summary>
        protected RectangleF ValueBounds
        {
            get
            {
                float percent = Maximum == Minimum
                    ? 1f
                    : (float)(Value - Minimum) / (Maximum - Minimum);
                if (Orientation == TabOrientation.Horizontal)
                {
                    return new RectangleF(AbsoluteLocation.X, AbsoluteLocation.Y,
                        ProgressBounds.Width * percent, ProgressBounds.Height);
                }
                else
                {
                    return new RectangleF(AbsoluteLocation.X,
                        AbsoluteLocation.Y + ProgressBounds.Height * (1 - percent),
                        ProgressBounds.Width, ProgressBounds.Height * percent);
                }
            }
        }

        /// <summary>滑块（拖拽手柄）边界。</summary>
        protected RectangleF SliderBounds
        {
            get
            {
                const int sliderSize = 15;
                if (Maximum == Minimum)
                    return Orientation == TabOrientation.Horizontal
                        ? new RectangleF(AbsoluteLocation.X, AbsoluteLocation.Y - 5, sliderSize, ProgressBounds.Height + 10)
                        : new RectangleF(AbsoluteLocation.X - 5, AbsoluteLocation.Y, ProgressBounds.Width + 10, sliderSize);

                float percentage = (float)(Value - Minimum) / (Maximum - Minimum);

                if (Orientation == TabOrientation.Horizontal)
                {
                    float sliderX = AbsoluteLocation.X + percentage * (ProgressBounds.Width - sliderSize);
                    return new RectangleF(sliderX, AbsoluteLocation.Y - 5, sliderSize, ProgressBounds.Height + 10);
                }
                else
                {
                    // 垂直：值从下往上增长（0 在底部、最大值在顶部）
                    float sliderY = AbsoluteLocation.Y + (1 - percentage) * (ProgressBounds.Height - sliderSize);
                    return new RectangleF(AbsoluteLocation.X - 5, sliderY, ProgressBounds.Width + 10, sliderSize);
                }
            }
        }

        private Color? _foregroundColor;

        /// <summary>已填充部分颜色（null = 跟随主题 AccentMuted）。</summary>
        public Color ForegroundColor { get => _foregroundColor ?? Theme.AccentMuted; set => _foregroundColor = value; }

        private Color? _sliderColor;

        /// <summary>滑块颜色（null = 跟随主题 Accent）。</summary>
        public Color SliderColor { get => _sliderColor ?? Theme.Accent; set => _sliderColor = value; }

        /// <summary>拖拽滑块过程中持续触发。</summary>
        public event EventHandler Scroll
        {
            add { _scroll += value; }
            remove { _scroll -= value; }
        }

        /// <summary><see cref="Value"/> 变化时触发。</summary>
        public event EventHandler ValueChanged
        {
            add { _valueChanged += value; }
            remove { _valueChanged -= value; }
        }

        /// <summary>创建滑动条（默认水平、450×30、值域 0~100）。</summary>
        public TrackBar()
        {
            _value = _minimum;
            Size = new Point(450, 30);
            BorderStyle = BorderStyle.Normal;
        }

        /// <inheritdoc/>
        protected override void UpdateCore(GameTime gameTime, ref InputState input)
        {
            base.UpdateCore(gameTime, ref input);
            // base.Update 会派发 OnClicked 等事件，处理器可能移除本控件（如主题切换重建 UI），移除后停止处理
            if (Desktop == null) return;
            if (_isDragging && CurrentMouseState.LeftButton == ButtonState.Pressed)
            {
                if (Orientation == TabOrientation.Horizontal)
                {
                    int mouseX = Desktop.ScreenLocationToDesign(CurrentMouseState.Position).X;
                    float relativePosition = (mouseX - Bounds.X) / (float)Bounds.Width;
                    int range = Maximum - Minimum;
                    int newValue = Minimum + (int)(relativePosition * range);
                    if (TickFrequency > 0)
                    {
                        newValue = (int)(MathF.Round((float)newValue / TickFrequency) * TickFrequency);
                    }
                    Value = newValue;
                    OnScroll(this, EventArgs.Empty);
                }
                else
                {
                    int mouseY = Desktop.ScreenLocationToDesign(CurrentMouseState.Position).Y;
                    float relativePosition = 1 - (mouseY - Bounds.Y) / (float)Bounds.Height;
                    int range = Maximum - Minimum;
                    int newValue = Minimum + (int)(relativePosition * range);

                    if (TickFrequency > 0)
                    {
                        newValue = (int)(MathF.Round((float)newValue / TickFrequency) * TickFrequency);
                    }

                    Value = Math.Clamp(newValue, Minimum, Maximum);
                    OnScroll(this, EventArgs.Empty);
                }
            }
            else
            {
                _isDragging = false;
            }
        }

        /// <summary>鼠标按下：开始拖拽并记录起点（供取消/恢复）。</summary>
        protected internal override void OnMouseDown(object sender, MouseEventArgs e)
        {
            _isDragging = true;
            _dragStartPosition = Desktop.ScreenLocationToDesign(CurrentMouseState.Position);
            _dragStartValue = Value;
            base.OnMouseDown(sender, e);
        }

        /// <summary>鼠标松开：结束拖拽。</summary>
        protected internal override void OnMouseUp(object sender, MouseEventArgs e)
        {
            _isDragging = false;
            base.OnMouseUp(sender, e);
        }

        /// <summary>触发 <see cref="Scroll"/> 事件。</summary>
        protected internal virtual void OnScroll(object sender, EventArgs e)
        {
            _scroll?.Invoke(sender, e);
        }

        /// <summary>触发 <see cref="ValueChanged"/> 并广播可绑定属性变化（供数据绑定使用）。</summary>
        protected internal virtual void OnValueChanged(object sender, EventArgs e)
        {
            _valueChanged?.Invoke(sender, e);
            RaiseBindablePropertyChanged(nameof(Value));
        }

        /// <inheritdoc/>
        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            int trackRadius = HasRoundedCorners
                ? AppearanceEffect.EffectiveRadius(new Rectangle(
                    (int)MathF.Round(ProgressBounds.X), (int)MathF.Round(ProgressBounds.Y),
                    Math.Max(1, (int)MathF.Round(ProgressBounds.Width)),
                    Math.Max(1, (int)MathF.Round(ProgressBounds.Height))))
                : 0;

            if (BorderStyle == BorderStyle.Normal)
            {
                if (trackRadius > 0)
                    RoundedRectangleMask.DrawBorder(ctx.SpriteBatch, ProgressBounds, trackRadius, BorderColor, 1f);
                else
                    ctx.DrawRectangle(ProgressBounds, BorderColor);
            }

            // 值条与轨道共用同一半径，非最大值时左侧也保持圆角；宽度不足时按短边收敛。
            if (ValueBounds.Width > 0 && ValueBounds.Height > 0)
            {
                if (trackRadius > 0)
                {
                    int valueRadius = Math.Min(trackRadius,
                        Math.Max(1, (int)MathF.Floor(Math.Min(ValueBounds.Width, ValueBounds.Height) * 0.5f)));
                    RoundedRectangleMask.Fill(ctx.SpriteBatch, ValueBounds, valueRadius, ForegroundColor);
                }
                else
                {
                    ctx.FillRectangle(ValueBounds, ForegroundColor);
                }
            }

            if (Orientation == TabOrientation.Vertical)
            {
                var slider = SliderBounds;
                if (trackRadius > 0)
                {
                    int sliderRadius = Math.Min(trackRadius,
                        Math.Max(1, (int)MathF.Floor(Math.Min(slider.Width, slider.Height) * 0.5f)));
                    RoundedRectangleMask.Fill(ctx.SpriteBatch,
                        new RectangleF(slider.X, slider.Y, slider.Width, slider.Height),
                        sliderRadius, SliderColor);
                }
                else
                {
                    ctx.FillRectangle(new RectangleF(slider.X, slider.Y, slider.Width, slider.Height), SliderColor);
                }
            }
            else
            {
                if (trackRadius > 0)
                {
                    int sliderRadius = Math.Min(trackRadius,
                        Math.Max(1, (int)MathF.Floor(Math.Min(SliderBounds.Width, SliderBounds.Height) * 0.5f)));
                    RoundedRectangleMask.Fill(ctx.SpriteBatch, SliderBounds, sliderRadius, SliderColor);
                }
                else
                {
                    ctx.FillRectangle(SliderBounds, SliderColor);
                }
            }
        }
    }
}
