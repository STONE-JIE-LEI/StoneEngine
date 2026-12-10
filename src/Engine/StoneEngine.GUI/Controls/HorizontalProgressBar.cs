using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using System;

namespace StoneEngine.GUI.Controls
{
    /// <summary>
    /// 水平进度条控件：以 <see cref="Value"/>/<see cref="MaxValue"/> 比例绘制填充区域，
    /// 支持边框、内边距（<see cref="Spacing"/>）与颜色配置。
    /// 也可作为血量/经验条等数值指示器使用。
    /// </summary>
    public partial class HorizontalProgressBar : Control
    {
        /// <summary>当前值（0 ~ <see cref="MaxValue"/>，setter 自动钳制）。</summary>
        protected float _value = 0;

        /// <summary>内部值变更事件（对外暴露为 <see cref="ValueChanged"/>）。</summary>
        protected event EventHandler _valueChanged;

        /// <summary>填充区域的边界（已扣除内边距，宽度随 <see cref="Percentage"/> 缩放）。</summary>
        protected Rectangle ProgressBound
        {
            get
            {
                return new Rectangle
                (
                    new Point(Bounds.X + Spacing, Bounds.Y + Spacing),
                    new Point((int)(Bounds.Width * Percentage) - Spacing * 2, Bounds.Height - Spacing * 2)
                );
            }
        }

        /// <summary>最大值（进度 100% 对应值）。</summary>
        public float MaxValue { get; set; }

        /// <summary>当前值（自动钳制到 0 ~ <see cref="MaxValue"/>；赋值即触发 <see cref="ValueChanged"/>）。</summary>
        public float Value
        {
            get { return _value; }
            set
            {
                if (value >= MaxValue)
                {
                    _value = MaxValue;
                }
                else
                {
                    _value = value;
                }
                OnValueChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>进度百分比（0~1；<see cref="Value"/> 或 <see cref="MaxValue"/> 为 0 时返回 0）。</summary>
        public float Percentage
        {
            get
            {
                if (Value == 0 || MaxValue == 0)
                {
                    return 0;
                }
                return Value / MaxValue;
            }
        }

        private Color? _progressBarColor;

        /// <summary>填充区域颜色（null = 跟随主题 Accent）。</summary>
        public Color ProgressBarColor { get => _progressBarColor ?? Theme.Accent; set => _progressBarColor = value; }

        /// <summary>填充区域与边框之间的内边距（像素）。</summary>
        public int Spacing { get; set; }

        private int? _borderThickness;

        /// <summary>边框粗细（null = 跟随主题 BorderThickness）。</summary>
        public int BorderThickness { get => _borderThickness ?? Theme.BorderThickness; set => _borderThickness = value; }

        /// <summary><see cref="Value"/> 变化时触发。</summary>
        public event EventHandler ValueChanged
        {
            add { _valueChanged += value; }
            remove { _valueChanged -= value; }
        }

        /// <summary>创建水平进度条（默认 650×30，主题配色）。</summary>
        public HorizontalProgressBar()
        {
            Size = new Point(650, 30);
            Spacing = 5;
            BorderStyle = BorderStyle.Normal;
        }

        /// <inheritdoc/>
        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            if (!Visible) return;
            ctx.FillRectangle(ProgressBound, ProgressBarColor, 0);
            if (BorderStyle == BorderStyle.Normal)
            {
                ctx.DrawRectangle(Bounds, BorderColor, BorderThickness, 1);
            }
        }

        /// <summary>触发 <see cref="ValueChanged"/> 并广播可绑定属性变化（供数据绑定使用）。</summary>
        protected internal virtual void OnValueChanged(object sender, EventArgs e)
        {
            _valueChanged?.Invoke(sender, e);
            RaiseBindablePropertyChanged(nameof(Value));
        }
    }
}
