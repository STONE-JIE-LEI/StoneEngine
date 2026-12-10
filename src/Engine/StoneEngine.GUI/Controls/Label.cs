using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Rendering.Text;

namespace StoneEngine.GUI.Controls
{
    /// <summary>
    /// 文本标签控件：只读显示一行文本，尺寸自动贴合文本大小（<see cref="Size"/> == <see cref="TextSize"/>）。
    /// 支持字体、前景色、背景色配置，背景为透明时不绘制背景。
    /// </summary>
    public partial class Label : Control, ITextControl
    {
        private readonly UITextRenderable _textRenderable = new UITextRenderable();

        /// <summary>文本使用的字体。</summary>
        public override IFont Font
        {
            get => _textRenderable.Font;
            set
            {
                var old = _textRenderable.Font;
                if (ReferenceEquals(old, value)) return;
                // 退订旧字体的就地重载事件（FontSize 改变），订阅新字体
                if (old != null) old.FontChanged -= HandleFontChanged;
                _textRenderable.Font = value;
                if (value != null) value.FontChanged += HandleFontChanged;
                // 已挂载到桌面时，字体变化导致 TextSize 变化，需重新锚定布局
                if (Desktop != null)
                    ReapplyAnchorLayout();
            }
        }

        /// <summary>显示的文本内容。</summary>
        public string Text
        {
            get => _textRenderable.Value;
            set
            {
                var old = _textRenderable.Value;
                var v = value ?? string.Empty;
                if (string.Equals(old, v, StringComparison.Ordinal)) return;
                _textRenderable.Value = v;
                // 已挂载到桌面时，文本变化导致 TextSize 变化，需重新锚定布局
                if (Desktop != null)
                    ReapplyAnchorLayout();
            }
        }

        /// <summary>
        /// 字体就地重载（字号变化）回调：Label 的 Size 恒等于 TextSize，
        /// 字号变化会改变 Size，必须重新捕获锚点基准距离并重新布局，
        /// 否则 Right/Bottom 等锚点会基于旧尺寸的错误基准计算位置。
        /// </summary>
        private void HandleFontChanged()
        {
            if (Desktop != null)
                ReapplyAnchorLayout();
        }

        /// <summary>
        /// 相对父容器的布局位置。Label 重写以在手动改位置后重新捕获锚点基准距离：
        /// 由于 <see cref="Size"/> 恒等于 <see cref="TextSize"/>（随文本/字体变化），
        /// 用户常在运行时设置文本后再手动调整 Location 实现靠右/靠下对齐，
        /// 此时必须以新位置重新捕获 <c>_anchorRightDist/_anchorBottomDist</c>，
        /// 否则窗口 resize 时锚定计算仍基于旧位置的基准，位置会跳回。
        /// </summary>
        public override Point Location
        {
            get => base.Location;
            set
            {
                base.Location = value;
                if (Desktop != null)
                {
                    if (Parent != null)
                        CaptureAnchorDistances();
                    else
                        CaptureAnchorDistancesAgainstDesktop();
                }
            }
        }

        /// <summary>
        /// 文本/字体变化导致尺寸变化时，重新捕获锚点基准距离并重新应用锚定布局。
        /// Label 的 <see cref="Size"/> 恒等于 <see cref="TextSize"/>，字体或文本变化会改变 Size，
        /// 若不重新捕获锚点基准距离（_anchorRightDist/_anchorBottomDist），
        /// Right/Bottom 等锚点会基于旧尺寸的错误基准计算位置（例如 Right 锚点偏左一个文本宽度）。
        /// </summary>
        private void ReapplyAnchorLayout()
        {
            if (Parent != null)
            {
                CaptureAnchorDistances();
                Parent.PerformChildLayout(this);
            }
            else if (Desktop != null)
            {
                CaptureAnchorDistancesAgainstDesktop();
                ApplyAnchorsAgainstSize(Desktop.Width, Desktop.Height);
            }
        }

        /// <inheritdoc/>
        public override ControlType ControlType => ControlType.TextControl | ControlType.SelfRenderControl;

        /// <summary>文本测量尺寸（像素）。</summary>
        public Point TextSize => _textRenderable.GetMeasuredSize().ToPoint();

        /// <summary>控件尺寸（恒等于文本测量尺寸）。</summary>
        public override Point Size => TextSize;

        /// <inheritdoc/>
        public override int Width => Size.X;

        /// <inheritdoc/>
        public override int Height => Size.Y;

        private Color? _foregroundColor;

        /// <summary>文本前景色（null = 跟随主题 Text）。</summary>
        public Color ForegroundColor
        {
            get => _foregroundColor ?? Theme.Text;
            set => _foregroundColor = value;
        }

        /// <summary>创建标签控件（默认文本 "Label"，背景透明）。</summary>
        /// <param name="font">文本字体（可为 null，挂载时回退父容器或桌面默认字体）。</param>
        public Label(IFont font = null)
        {
            Font = font;
            Text = "Label";
        }

        /// <inheritdoc/>
        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            if (!Visible) return;

            // 1. 背景（自己的批次；自动尊重祖先裁剪链）
            if (BackgroundColor != Color.Transparent)
            {
                ctx.BeginBatch();
                ctx.FillRectangle(Bounds, BackgroundColor, 0);
            DrawBackgroundImageLayer(ctx.SpriteBatch, Bounds);
                ctx.EndBatch();
            }

            // 2. 文本（TextRenderer.Render，内部管理自己的 Begin/End）
            if (Desktop?.TextRenderer != null && Font != null && !string.IsNullOrEmpty(Text))
            {
                // Label 是“文本图章”控件：Size == TextSize，
                // 文本块左上角（Pivot 0,0）对齐控件左上角 AbsoluteLocation。
                _textRenderable.Position = AbsoluteLocation.ToVector2();
                _textRenderable.Pivot = Vector2.Zero;
                _textRenderable.Color = ForegroundColor;   // 绘制时解析主题（或本地覆盖）色
                var config = _textRenderable.RenderConfiguration;
                config.TransformMatrix = ctx.Transform;
                config.RasterizerState = TextScissorRasterizer;   // 尊重父容器裁剪
                _textRenderable.RenderConfiguration = config;
                Desktop.TextRenderer.Render(_textRenderable, gameTime, null);
            }
        }
    }
}
