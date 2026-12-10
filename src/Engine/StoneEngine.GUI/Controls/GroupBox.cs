using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Text;
using System;

namespace StoneEngine.GUI.Controls
{
    /// <summary>
    /// 分组容器（WinForms GroupBox 风格）：带标题的边框面板。
    ///
    /// - 标题文本嵌在顶部边框线上（用背景色断开边框线），可设置 <see cref="Text"/>；
    /// - 内容工作区（滚动/裁剪范围）从标题下方开始，四周留内边距——
    ///   子控件超出工作区会被裁剪；继承 <see cref="Panel"/> 的滚动基座，
    ///   需要滚动行为时开启 <see cref="Panel.AutoScroll"/>；
    /// - 支持嵌套（内层 GroupBox 的裁剪与祖先裁剪自动取交集）。
    /// </summary>
    public partial class GroupBox : Panel
    {
        /// <summary>标题与边框左缘/文本与断线区边缘的间距（像素）。</summary>
        public const int TitlePadding = 14;

        /// <summary>工作区水平内边距（像素）。</summary>
        public const int ContentPadding = 10;

        /// <summary>分组标题文本。</summary>
        public string Text { get; set; } = "GroupBox";

        private Color? _titleColor;

        /// <summary>标题文本颜色（null = 跟随主题 Text）。</summary>
        public Color TitleColor { get => _titleColor ?? Theme.Text; set => _titleColor = value; }

        /// <summary>分组容器背景色主题回退：默认表面色（覆盖 Panel 的凸起表面）。</summary>
        protected override Color DefaultBackgroundColor => Theme.Surface;

        public override ControlType ControlType => ControlType.ContainerControl;

        /// <summary>标题行高度：内容工作区顶部相对容器顶部的偏移。</summary>
        public int HeaderHeight => Font == null ? 0 : (int)Font.LineSpacing + 4;

        public GroupBox(IFont font = null) : base(font)
        {
            AutoScroll = false;                 // 分组容器默认不滚动，溢出仅裁剪
            BorderStyle = BorderStyle.Normal;   // 边框是分组视觉的一部分，默认开启
        }

        /// <summary>滚动/裁剪工作区：从标题下方开始，四周留内边距。</summary>
        protected override Rectangle GetScrollViewport()
            => new Rectangle(
                Bounds.X + ContentPadding,
                Bounds.Y + HeaderHeight,
                Math.Max(0, Bounds.Width - ContentPadding * 2),
                Math.Max(0, Bounds.Height - HeaderHeight - 8));

        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            if (!Visible) return;
            // 基类绘制：背景 / 内容子控件（裁剪到工作区）/ 边框
            base.DrawCore(gameTime, ctx);
            if (Desktop == null || Font == null || string.IsNullOrEmpty(Text)) return;

            // 标题嵌在顶部边框线上：先用背景色填充断开边框线，再绘制文本
            var titleSize = Font.MeasureString(Text);
            var titleBounds = new Rectangle(
                Bounds.X + TitlePadding,
                Bounds.Y - (int)(Font.LineSpacing / 2f) - 1,
                (int)(titleSize.X + TitlePadding),
                (int)Font.LineSpacing + 2);

            ctx.BeginBatch();
            {
                ctx.FillRectangle(titleBounds, BackgroundColor);
                ctx.DrawString(Font, Text,
                    new Vector2(titleBounds.X + TitlePadding / 2f, titleBounds.Y),
                    TitleColor);
            }
            ctx.EndBatch();
        }
    }
}
