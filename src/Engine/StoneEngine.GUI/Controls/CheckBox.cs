using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Rendering.Text;
using System;


namespace StoneEngine.GUI.Controls
{
    /// <summary>
    /// 复选框控件：方框 + 右侧文本，点击方框区域切换勾选状态（<see cref="CheckResult"/>）。
    /// 尺寸完全从字体度量派生（方框边长 = max(16, 行高)），无固定尺寸。
    /// 状态变化触发 <see cref="CheckChanged"/> 事件。
    /// </summary>
    public partial class CheckBox : Control, ITextControl
    {
        private readonly UITextRenderable _textRenderable = new UITextRenderable();

        /// <summary>内部勾选变化事件（对外暴露为 <see cref="CheckChanged"/>）。</summary>
        protected event EventHandler<CheckEventArgs> _checkChanged;

        /// <summary>复选框不绘制边框（视觉由方框本身承载）。</summary>
        public override BorderStyle BorderStyle => BorderStyle.None;

        /// <summary>当前是否勾选。</summary>
        public bool CheckResult { get; private set; }

        /// <summary>
        /// 勾选状态（可写：资产/代码初始化用；运行时点击仍走 <see cref="Control.OnClicked"/>）。
        /// 写入会触发 <see cref="CheckChanged"/> 与绑定通知，与点击路径一致。
        /// </summary>
        public bool Checked
        {
            get => CheckResult;
            set
            {
                if (CheckResult == value) return;
                CheckResult = value;
                OnCheckChanged(this, new CheckEventArgs(CheckResult));
            }
        }

        /// <summary>标签文本字体。</summary>
        public override IFont Font
        {
            get => _textRenderable.Font;
            set
            {
                _textRenderable.Font = value;
                // 字体就绪后把"先于字体到达的文本"落地（见 Text setter 的说明）。
                if (!string.IsNullOrEmpty(_pendingText) && value != null && value.LineSpacing > 0)
                    _textRenderable.Value = _pendingText;
            }
        }

        /// <summary>标签文本。</summary>
        /// <remarks>
        /// 字体未就绪时**暂存**而不是丢弃：<see cref="GuiTreeBuilder"/> 是"先设 Text、后挂载继承字体"，
        /// 旧实现在这里直接 return，导致资产里配的文本永远设不进去（CheckBox 预览长期无文字的真因）。
        /// </remarks>
        public string Text
        {
            get => string.IsNullOrEmpty(_textRenderable.Value) ? _pendingText : _textRenderable.Value;
            set
            {
                _pendingText = value ?? string.Empty;
                if (Font == null || Font.LineSpacing <= 0) return;
                _textRenderable.Value = _pendingText;
            }
        }

        /// <summary>字体到达前暂存的文本（Font 就绪后落到 <see cref="_textRenderable"/>）。</summary>
        private string _pendingText = string.Empty;

        /// <summary>标签文本测量尺寸（像素）。</summary>
        public Point TextSize => _textRenderable.GetMeasuredSize().ToPoint();

        /// <inheritdoc/>
        public override ControlType ControlType => ControlType.TextControl | ControlType.SelfRenderControl;

        /// <summary>标签文本颜色。</summary>
        public Color ForegroundColor
        {
            get => _textRenderable.Color;
            set => _textRenderable.Color = value;
        }

        private Color? _checkEnableColor;

        /// <summary>勾选时的方框边框颜色（null = 跟随主题 Accent）。</summary>
        public Color CheckEnableColor { get => _checkEnableColor ?? Theme.Accent; set => _checkEnableColor = value; }

        private Color? _checkBoundsColor;

        /// <summary>勾选时的方框内部填充颜色（null = 跟随主题 Accent）。</summary>
        public Color CheckBoundsColor { get => _checkBoundsColor ?? Theme.Accent; set => _checkBoundsColor = value; }

        /// <summary>
        /// 复选框方框边长，从字体行高派生，保证视觉比例一致。
        /// </summary>
        private int BoxSize => Math.Max(16, (int)(Font?.LineSpacing ?? 20));

        private const int TextPadding = 10;

        /// <summary>
        /// 复选框方框区域：垂直居中于控件，左侧对齐。
        /// 从 Bounds 和 BoxSize 直接计算，无循环依赖。
        /// </summary>
        private Rectangle BorderBounds => new Rectangle(
            Bounds.X,
            Bounds.Y + (Bounds.Height - BoxSize) / 2,
            BoxSize,
            BoxSize);

        /// <summary>
        /// 勾选填充区域：方框内部缩进 4px。
        /// </summary>
        private Rectangle CheckBounds
        {
            get
            {
                var bb = BorderBounds;
                int inset = 4;
                return new Rectangle(bb.X + inset, bb.Y + inset, bb.Width - inset * 2, bb.Height - inset * 2);
            }
        }

        /// <summary>
        /// 控件尺寸：宽 = 方框 + 间距 + 文本宽，高 = max(方框高, 文本高)。
        /// 完全从字体度量派生，无循环依赖。
        /// </summary>
        public override Point Size
        {
            get
            {
                int h = Math.Max(BoxSize, TextSize.Y);
                int w = BoxSize + TextPadding + TextSize.X;
                return new Point(w, h);
            }
            set { base.Size = value; }
        }

        /// <summary>创建复选框（默认文本 "CheckBox"，主题配色）。</summary>
        /// <param name="font">标签文本字体（可为 null，挂载时回退父容器或桌面默认字体）。</param>
        public CheckBox(IFont font = null)
        {
            Font = font;
            Text = "CheckBox";
        }

        /// <summary>勾选状态变化时触发（携带新状态）。</summary>
        public event EventHandler<CheckEventArgs> CheckChanged
        {
            add { _checkChanged += value; }
            remove { _checkChanged -= value; }
        }

        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            if (!Visible) return;

            // 1. 复选框图形（自己的批次；自动尊重祖先裁剪链）
            ctx.BeginBatch();
            {
                int radius = AppearanceEffect.EffectiveRadius(BorderBounds);
                if (CheckResult)
                {
                    if (radius > 0)
                    {
                        ctx.DrawRoundedRectangle(BorderBounds, radius, CheckEnableColor, 2);
                        ctx.FillRoundedRectangle(CheckBounds, Math.Max(1, radius - 2), CheckBoundsColor);
                    }
                    else
                    {
                        ctx.DrawRectangle(BorderBounds, CheckEnableColor, 2);
                        ctx.FillRectangle(CheckBounds, CheckBoundsColor);
                    }
                }
                else
                {
                    if (radius > 0)
                        ctx.DrawRoundedRectangle(BorderBounds, radius, BorderColor, 2);
                    else
                        ctx.DrawRectangle(BorderBounds, BorderColor, 2);
                }
            }
            ctx.EndBatch();

            // 2. 文本（TextRenderer.Render，内部管理自己的 Begin/End）
            if (Desktop?.TextRenderer != null && Font != null && !string.IsNullOrEmpty(Text))
            {
                var bb = BorderBounds;
                _textRenderable.Position = new Vector2(
                    bb.X + bb.Width + TextPadding,
                    bb.Y + bb.Height / 2f);
                _textRenderable.Pivot = new Vector2(0f, 0.5f);
                _textRenderable.Color = ForegroundColor;   // 绘制时解析主题（或本地覆盖）色
                var config = _textRenderable.RenderConfiguration;
                config.TransformMatrix = ctx.Transform;
                // 根控件（无父容器）没有可用的裁剪矩形：此时用 null，否则 scissor 为空会把文字整段裁掉
                // （主题编辑器离屏预览就是把 CheckBox 当根控件渲染的）。
                config.RasterizerState = Parent == null ? null : TextScissorRasterizer;
                _textRenderable.RenderConfiguration = config;
                Desktop.TextRenderer.Render(_textRenderable, gameTime, null);
            }
        }

        protected internal override void OnClicked(object sender, ClickEventArgs e)
        {
            base.OnClicked(sender, e);
            if (BorderBounds.Contains(Desktop.ScreenLocationToDesign(CurrentMouseState.Position)))
            {
                CheckResult = !CheckResult;
                OnCheckChanged(this, new CheckEventArgs(CheckResult));
            }
        }

        private void OnCheckChanged(object sender, CheckEventArgs e)
        {
            _checkChanged?.Invoke(sender, e);
            RaiseBindablePropertyChanged(nameof(CheckResult));
        }
    }

    /// <summary>勾选状态变化事件参数。</summary>
    public class CheckEventArgs : EventArgs
    {
        /// <summary>变更后的勾选状态。</summary>
        public bool CheckResult { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="key">新的勾选状态。</param>
        public CheckEventArgs(bool key)
        {
            CheckResult = key;
        }
    }
}
