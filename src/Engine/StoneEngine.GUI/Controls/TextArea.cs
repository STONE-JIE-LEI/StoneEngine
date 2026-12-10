using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Rendering.Text;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.GUI.Controls
{
    public partial class TextArea : Control, ITextControl
    {
        protected string text;
        protected List<string> lines;
        protected float lineSpacing;
        protected float verticalOffset = 0;
        protected Control parent;

        public override ControlType ControlType => ControlType.ClippingControl;

        /// <summary>文本与边框的内边距（像素），换行宽度与绘制起点均扣除。</summary>
        protected const float TextPadding = 4f;

        public override IFont Font { get => base.Font; set => base.Font = value; }

        public string Text
        {
            get { return text; }
            set
            {
                text = value;
                UpdateLines();
            }
        }

        public Point TextSize
        {
            get
            {
                if (string.IsNullOrEmpty(text))
                {
                    return Point.Zero;
                }
                return Font.MeasureString(Text).ToPoint();
            }
        }

        public override Control Parent
        {
            get { return parent; }
            set
            {
                parent = value;
                UpdateLines();
            }
        }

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

        /// <summary>文本区背景色主题回退：输入表面色（凹陷感）。</summary>
        protected override Color DefaultBackgroundColor => Theme.SurfaceInput;

        public float LineSpacing { get { return lineSpacing; } }

        public TextAlign TextAlign { get; set; }

        private float TotalHeight
        {
            get
            {
                if (lines.Count > 0)
                {
                    return Font.LineSpacing * lines.Count * lineSpacing;
                }
                return 0;
            }
        }

        public TextArea(IFont font = null, float lineSpacing = 1.0f)
        {
            Font = font;
            this.lineSpacing = lineSpacing;
            BorderStyle = BorderStyle.Normal;
            Size = new Point(512, 256);
            TextAlign = TextAlign.Left;
            lines = new List<string>();
            UpdateLines();
        }

        /// <summary>字体经挂载回退解析赋值后，按新字体重折行。</summary>
        protected override void OnFontChanged()
        {
            UpdateLines();
        }

        protected override void UpdateCore(GameTime gameTime, ref InputState input)
        {
            base.UpdateCore(gameTime, ref input);
            // base.Update 会派发 OnClicked 等事件，处理器可能移除本控件（如主题切换重建 UI），移除后停止处理
            if (Desktop == null) return;
            if (Bounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)) && Desktop.HoveredControl == this)
            {
                int scrollWheelValueDelta = CurrentMouseState.ScrollWheelValue - PreviousMouseState.ScrollWheelValue;
                if (scrollWheelValueDelta != 0)
                {
                    // 内容可滚动时消费本帧滚轮，阻止冒泡到父级滚动容器（Panel AutoScroll）
                    if (TotalHeight > Bounds.Height)
                    {
                        Desktop.WheelConsumed = true;
                    }
                    // clamp 滚动：内容顶部不超过 Bounds.Top，底部不超过 Bounds.Bottom
                    int delta = (int)(scrollWheelValueDelta * 0.1f);
                    float contentTop = Bounds.Y + verticalOffset;
                    float contentBottom = contentTop + TotalHeight;
                    if (delta > 0)
                        delta = Math.Min(delta, Math.Max(0, (int)(Bounds.Top - contentTop)));
                    else
                        delta = Math.Max(delta, Math.Min(0, (int)(Bounds.Bottom - contentBottom)));
                    if (delta != 0)
                    {
                        verticalOffset += delta;
                    }
                }
            }
        }

        protected void UpdateLines()
        {
            // 共享换行器：按可用宽度（扣除两侧内边距）折行，保留空行，\r\n 归一化
            lines = TextWrapping.Wrap(text, Font, Width - TextPadding * 2);
        }

        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            // 内容：裁剪到文本区范围（PushClip 自动与祖先裁剪取交集，滚动出界部分不可见）
            using (ctx.PushClip(Bounds))
            {
                ctx.BeginBatch();
                {
                    ctx.FillRectangle(Bounds, BackgroundColor);
                }
                ctx.EndBatch();

                ctx.BeginBatch();
                {
                    if (lines.Count > 0)
                    {
                        float startX;
                        float startY = Bounds.Y;
                        for (int i = 0; i < lines.Count; i++)
                        {
                            Vector2 lineSize = Font.MeasureString(lines[i]);
                            switch (TextAlign)
                            {
                                case TextAlign.Center:
                                    startX = Bounds.X + TextPadding + (Bounds.Width - TextPadding * 2 - lineSize.X) / 2f;
                                    break;
                                case TextAlign.Right:
                                    startX = Bounds.X + Bounds.Width - TextPadding - lineSize.X;
                                    break;
                                case TextAlign.Left:
                                default:
                                    startX = Bounds.X + TextPadding;
                                    break;
                            }
                            ctx.DrawString(
                                Font,
                                lines[i],
                                new Vector2(startX, startY + verticalOffset + i * Font.LineSpacing * lineSpacing),
                                ForegroundColor
                            );
                        }
                    }
                }
                ctx.EndBatch();
            }

            // 边框（不受裁剪影响）
            if (BorderStyle == BorderStyle.Normal)
            {
                ctx.BeginBatch();
                ctx.DrawRectangle(Bounds, BorderColor, thickness: 1);
                ctx.EndBatch();
            }
        }
    }
}
