using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Rendering.Text;

namespace StoneEngine.GUI.Controls
{
    /// <summary>
    /// 按钮控件：带文本的单按钮，支持悬停变色（背景/前景）、边框与三种文本对齐方式。
    /// 默认尺寸贴合文本（宽 = 文本宽 + 50，高 = 文本高 + 25），鼠标悬停显示手型光标。
    /// 点击事件由基类 <see cref="Control"/> 的 Click 体系派发。
    /// </summary>
    public partial class Button : Control, ITextControl
    {
        private readonly UITextRenderable _textRenderable = new UITextRenderable();

        /// <summary>获取或设置按钮的前景色。
        /// 注意：必须用独立字段支撑，不能直接落到 _textRenderable.Color——
        /// Draw 每帧会把"悬停色/正常色"写进渲染对象，若属性与其共用存储，
        /// 悬停一次后原色就被悬停色永久覆盖，离开后无法恢复。</summary>
        private Color? _foregroundColor;

        /// <summary>按钮前景色（null = 跟随主题 Text）。
        /// 注意：必须用独立字段支撑，不能直接落到 _textRenderable.Color——
        /// Draw 每帧会把"悬停色/正常色"写进渲染对象，若属性与其共用存储，
        /// 悬停一次后原色就被悬停色永久覆盖，离开后无法恢复。</summary>
        public Color ForegroundColor { get => _foregroundColor ?? Theme.Text; set => _foregroundColor = value; }

        private Color? _mouseHoverBackgroundColor;

        /// <summary>获取或设置鼠标悬停在按钮时的背景颜色（null = 跟随主题 AccentSubtle）。</summary>
        public Color MouseHoverBackgroundColor { get => _mouseHoverBackgroundColor ?? Theme.AccentSubtle; set => _mouseHoverBackgroundColor = value; }

        private Color? _mouseHoverForegroundColor;

        /// <summary>获取或设置鼠标悬停在按钮时的前景颜色（null = 跟随主题 Text）。</summary>
        public Color MouseHoverForegroundColor { get => _mouseHoverForegroundColor ?? Theme.Text; set => _mouseHoverForegroundColor = value; }

        private int? _borderThickness;

        /// <summary>获取或设置按钮的边框粗细（null = 跟随主题 BorderThickness）。</summary>
        public int BorderThickness { get => _borderThickness ?? Theme.BorderThickness; set => _borderThickness = value; }

        /// <summary>按钮背景色主题回退：凸起表面色。</summary>
        protected override Color DefaultBackgroundColor => Theme.SurfaceElevated;

        /// <summary>按钮文本使用的字体。</summary>
        public override IFont Font
        {
            get => _textRenderable.Font;
            set => _textRenderable.Font = value;
        }

        /// <summary>按钮文本测量尺寸（像素）。</summary>
        public Point TextSize => _textRenderable.GetMeasuredSize().ToPoint();

        /// <summary>
        /// 按钮尺寸：实际尺寸不会小于文本测量尺寸（过小时自动扩展贴合文本）。
        /// 赋值直接走基类 <see cref="Control.Size"/>，保留 OnResize → PerformLayout → 子控件锚定链路
        /// （旧实现用本地字段遮蔽基类，导致锚定不联动，已修复）。
        /// </summary>
        public override Point Size
        {
            get
            {
                var s = base.Size;
                var ts = TextSize;
                return new Point(Math.Max(s.X, ts.X), Math.Max(s.Y, ts.Y));
            }
            set => base.Size = value;
        }

        /// <summary>按钮文本内容。</summary>
        public string Text
        {
            get => _textRenderable.Value;
            set => _textRenderable.Value = value;
        }

        /// <summary>获取或设置按钮文本的对齐方式</summary>
        public TextAlign TextAlign { get; set; }

        /// <inheritdoc/>
        public override ControlType ControlType => ControlType.SelfRenderControl;

        /// <summary>创建按钮（默认文本 "Button"，主题配色，手型光标）。</summary>
        /// <param name="font">按钮文本字体（可为 null，挂载时回退父容器或桌面默认字体）。</param>
        public Button(IFont font = null)
        {
            Font = font;
            BorderStyle = BorderStyle.Normal;
            TextAlign = TextAlign.Center;
            Text = "Button";
            base.Size = new Point(TextSize.X + 50, TextSize.Y + 25);
            DefaultCursor = MouseCursor.Hand;
        }

        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            if (!Visible) return;

            bool isHover = Desktop.HoveredControl == this;
            Color bg = isHover ? MouseHoverBackgroundColor : BackgroundColor;
            Color fg = isHover ? MouseHoverForegroundColor : ForegroundColor;

            // 1. 背景 + 边框（自管批次；裁剪光标状态自动尊重祖先裁剪链）
            ctx.BeginBatch();
            {
                ctx.FillRectangle(
                    new Rectangle(
                        Bounds.Location + new Point(BorderThickness, BorderThickness),
                        Bounds.Size - new Point(BorderThickness, BorderThickness)),
                    bg);

                // 背景纹理（九宫格/拉伸等）画在底色之上、边框之下
                DrawBackgroundImageLayer(ctx.SpriteBatch, Bounds);

                if (BorderStyle == BorderStyle.Normal)
                {
                    ctx.DrawRectangle(Bounds, isHover ? Theme.BorderFocused : BorderColor, BorderThickness);
                }
            }
            ctx.EndBatch();

            // 2. 文本（TextRenderer.Render，内部管理自己的 Begin/End）
            if (Desktop?.TextRenderer != null && Font != null && !string.IsNullOrEmpty(Text))
            {
                // 根据对齐方式设置文本位置和锚点
                switch (TextAlign)
                {
                    case TextAlign.Center:
                        _textRenderable.Position = new Vector2(
                            Bounds.X + Bounds.Width / 2f,
                            Bounds.Y + Bounds.Height / 2f);
                        _textRenderable.Pivot = new Vector2(0.5f, 0.5f);
                        break;
                    case TextAlign.Left:
                        _textRenderable.Position = new Vector2(
                            Bounds.X + 10,
                            Bounds.Y + Bounds.Height / 2f);
                        _textRenderable.Pivot = new Vector2(0f, 0.5f);
                        break;
                    case TextAlign.Right:
                        _textRenderable.Position = new Vector2(
                            Bounds.X + Bounds.Width - 10,
                            Bounds.Y + Bounds.Height / 2f);
                        _textRenderable.Pivot = new Vector2(1f, 0.5f);
                        break;
                    default:
                        _textRenderable.Position = new Vector2(
                            Bounds.X + Bounds.Width / 2f,
                            Bounds.Y + Bounds.Height / 2f);
                        _textRenderable.Pivot = new Vector2(0.5f, 0.5f);
                        break;
                }
                _textRenderable.Color = fg;
                var config = _textRenderable.RenderConfiguration;
                config.TransformMatrix = ctx.Transform;
                config.RasterizerState = TextScissorRasterizer;   // 尊重父容器裁剪
                _textRenderable.RenderConfiguration = config;
                Desktop.TextRenderer.Render(_textRenderable, gameTime, null);
            }
        }
    }
}
