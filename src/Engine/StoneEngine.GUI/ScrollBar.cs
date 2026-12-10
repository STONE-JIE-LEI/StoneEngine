using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using System;

namespace StoneEngine.GUI
{
    /// <summary>滚动条方向。</summary>
    public enum ScrollBarDirection
    {
        /// <summary>水平滚动条（左右滚动）。</summary>
        Horizontal,
        /// <summary>垂直滚动条（上下滚动）。</summary>
        Vertical
    }

    /// <summary>
    /// 滚动条控件：以固定粗细占用容器的一条边缘，通过平移内容位置显示超出容器工作区的部分。
    /// 支持三种操作：拖动滑块（锚点模式，指针可暂时滑出滑块）、点击轨道翻页、由宿主容器转发滚轮。
    /// 本控件不自行处理滚轮（避免与宿主容器的滚轮处理重复滚动），独立使用时请自行把滚轮增量写入 <see cref="SmallChange"/>/<see cref="Value"/>。
    /// </summary>
    public class ScrollBar : Control
    {
        /// <summary>滚动条默认粗细（像素）。</summary>
        public const int DefaultThickness = 14;

        /// <summary>滑块最小长度：内容远大于视口时滑块不至于小到抓不住。</summary>
        public const int MinThumbLength = 16;

        private int _value;
        private bool _thumbGrabbed = false;
        private int _grabOffset = 0;

        public ScrollBarDirection Direction { get; set; }

        /// <summary>内容总长度（滚动语义：0 = 内容顶/左端）。滑块长度按 Viewport/Maximum 比例缩放。</summary>
        public int Maximum { get; set; } = 100;

        /// <summary>视口长度（可见工作区大小）。也用作轨道点击的单次翻页量。</summary>
        public int Viewport { get; set; } = 10;

        /// <summary>单步行进量（预留：键盘方向键，当前未绑定）。</summary>
        public int SmallChange { get; set; } = 20;

        /// <summary>当前滚动位置，自动钳制到 [0, Maximum - Viewport]。</summary>
        public int Value
        {
            get => _value;
            set
            {
                int clamped = Math.Clamp(value, 0, ScrollableRange);
                if (clamped != _value)
                {
                    _value = clamped;
                    ValueChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        /// <summary>可滚动范围：max(0, Maximum - Viewport)。为 0 时不可滚动、滑块占满轨道。</summary>
        public int ScrollableRange => Math.Max(0, Maximum - Viewport);

        /// <summary>值变化事件（仅在实际变化时触发）。</summary>
        public event EventHandler ValueChanged;

        // —— 外观 ——

        private Color? _trackColor;

        /// <summary>轨道（背景）颜色（null = 跟随主题 ScrollTrack）。</summary>
        public Color TrackColor { get => _trackColor ?? Theme.ScrollTrack; set => _trackColor = value; }

        private Color? _thumbColor;

        /// <summary>滑块颜色（null = 跟随主题 ScrollThumb）。</summary>
        public Color ThumbColor { get => _thumbColor ?? Theme.ScrollThumb; set => _thumbColor = value; }

        private Color? _thumbHoverColor;

        /// <summary>滑块悬停颜色（null = 跟随主题 ScrollThumbHover）。</summary>
        public Color ThumbHoverColor { get => _thumbHoverColor ?? Theme.ScrollThumbHover; set => _thumbHoverColor = value; }

        private Color? _thumbDraggingColor;

        /// <summary>滑块拖拽中颜色（null = 跟随主题 ScrollThumbDrag）。</summary>
        public Color ThumbDraggingColor { get => _thumbDraggingColor ?? Theme.ScrollThumbDrag; set => _thumbDraggingColor = value; }

        /// <summary>创建滚动条（垂直默认 14×100，水平默认 100×14）。</summary>
        /// <param name="direction">滚动方向。</param>
        public ScrollBar(ScrollBarDirection direction)
        {
            Direction = direction;
            Name = "ScrollBar";
            Size = direction == ScrollBarDirection.Vertical
                ? new Point(DefaultThickness, 100)
                : new Point(100, DefaultThickness);
        }

        /// <summary>轨道长度（沿滚动方向的边长）。</summary>
        public int TrackLength => Direction == ScrollBarDirection.Vertical ? Height : Width;

        /// <summary>滑块矩形（设计坐标，绝对位置）。</summary>
        public Rectangle ThumbBounds
        {
            get
            {
                int trackLength = TrackLength;
                int range = ScrollableRange;
                int thumbLength = range <= 0
                    ? trackLength
                    : Math.Min(trackLength, Math.Max(MinThumbLength,
                        (int)Math.Round(Viewport * (long)trackLength / (float)Math.Max(Maximum, 1))));
                int thumbOffset = 0;
                if (range > 0 && trackLength > thumbLength)
                {
                    thumbOffset = (int)Math.Round(_value * (trackLength - thumbLength) / (float)range);
                }
                return Direction == ScrollBarDirection.Vertical
                    ? new Rectangle(AbsoluteLocation.X, AbsoluteLocation.Y + thumbOffset, Width, thumbLength)
                    : new Rectangle(AbsoluteLocation.X + thumbOffset, AbsoluteLocation.Y, thumbLength, Height);
            }
        }

        protected override void UpdateCore(GameTime gameTime, ref InputState input)
        {
            base.UpdateCore(gameTime, ref input);
            if (!Visible || !Enabled)
            {
                _thumbGrabbed = false;
                return;
            }
            // base.Update 会派发 OnClicked 等事件，处理器可能移除本控件（如主题切换重建 UI），移除后停止处理
            if (Desktop == null) return;

            Point mouse = Desktop.ScreenLocationToDesign(CurrentMouseState.Position);
            bool pressed = CurrentMouseState.LeftButton == ButtonState.Pressed;
            bool wasPressed = PreviousMouseState.LeftButton == ButtonState.Pressed;

            if (!pressed)
            {
                _thumbGrabbed = false;
            }
            else if (!wasPressed)
            {
                // 本帧刚按下：命中滑块则抓取（锚点偏移），命中轨道则朝点击处翻一页
                if (Bounds.Contains(mouse) && IsInParentArea())
                {
                    Rectangle thumb = ThumbBounds;
                    if (thumb.Contains(mouse))
                    {
                        _thumbGrabbed = true;
                        _grabOffset = (Direction == ScrollBarDirection.Vertical ? mouse.Y : mouse.X)
                            - (Direction == ScrollBarDirection.Vertical ? thumb.Y : thumb.X);
                    }
                    else
                    {
                        bool beforeThumb = Direction == ScrollBarDirection.Vertical
                            ? mouse.Y < thumb.Y
                            : mouse.X < thumb.X;
                        Value += beforeThumb ? -Viewport : Viewport;
                    }
                }
            }
            else if (_thumbGrabbed)
            {
                // 锚点拖动：指针可以暂时滑出滑块/轨道，滑块恒定贴住"指针 - 抓取偏移"
                Rectangle thumb = ThumbBounds;
                int trackStart = Direction == ScrollBarDirection.Vertical ? AbsoluteLocation.Y : AbsoluteLocation.X;
                int pointer = Direction == ScrollBarDirection.Vertical ? mouse.Y : mouse.X;
                int desiredThumbStart = pointer - _grabOffset;
                int trackLength = TrackLength;
                int range = ScrollableRange;
                int thumbLength = Direction == ScrollBarDirection.Vertical ? thumb.Height : thumb.Width;
                if (range > 0 && trackLength > thumbLength)
                {
                    Value = (int)Math.Round((desiredThumbStart - trackStart) * (float)range / (trackLength - thumbLength));
                }
            }
        }

        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            ctx.FillRectangle(Bounds, TrackColor);

            Rectangle thumb = ThumbBounds;
            Color thumbColor = _thumbGrabbed ? ThumbDraggingColor
                : (Desktop?.HoveredControl == this ? ThumbHoverColor : ThumbColor);
            ctx.FillRectangle(thumb, thumbColor);
        }
    }
}
