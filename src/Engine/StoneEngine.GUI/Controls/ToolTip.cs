using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Text;
using System;
using System.Collections.Generic;

namespace StoneEngine.GUI.Controls
{
    /// <summary>动态提示文本事件参数：事件处理器设置 <see cref="Text"/> 提供运行时计算的提示内容。</summary>
    public class ToolTipTextNeededEventArgs : EventArgs
    {
        /// <summary>请求提示文本的控件（悬停命中或冒泡到的祖先）。</summary>
        public Control Control { get; }

        /// <summary>提示文本。设为非空值即显示提示；保持 null 则继续冒泡/不显示。</summary>
        public string Text { get; set; }

        /// <summary>构造事件参数。</summary>
        /// <param name="control">请求提示文本的控件。</param>
        public ToolTipTextNeededEventArgs(Control control)
        {
            Control = control;
        }
    }

    /// <summary>
    /// 悬停提示服务控件（WinForms ToolTip 组件风格）。
    ///
    /// 用法：创建一个实例加入桌面（顶层覆盖层，不被任何容器裁剪），
    /// 然后为任意控件设置提示文本：
    /// <code>
    /// var toolTip = new ToolTip(font);
    /// desktop.AddControl(toolTip);
    /// toolTip.SetToolTip(button, "点击添加一个新页面");
    /// // 或直接：button.ToolTipText = "点击添加一个新页面";
    /// </code>
    ///
    /// 显示层级由 <see cref="DisplayMode"/> 决定：
    /// - <see cref="ToolTipDisplayMode.TopMost"/>：绘制在所有控件（含模态对话框）之上（默认）；
    /// - <see cref="ToolTipDisplayMode.OwnerContainerTop"/>：紧随宿主所在窗口之后绘制，
    ///   覆盖该窗口内容，但会被更高层的窗口覆盖；同样不会被任何容器裁剪。
    /// 层级与 ZOrder 无关：期间任何控件置顶/新增都不会改变提示的绘制层级。
    ///
    /// 行为：
    /// - 悬停 <see cref="InitialDelay"/> 后在光标附近弹出提示；
    /// - 提示显示中鼠标移到另一个有提示的控件，仅等待 <see cref="ReshowDelay"/> 即重新弹出；
    /// - 显示 <see cref="AutoPopDelay"/> 后自动隐藏，直到悬停目标改变才会再次弹出；
    /// - 长文本按 <see cref="MaxWidth"/> 自动换行（词/CJK 混合贪心折行）；
    /// - 悬停目标自身无提示时向上冒泡查祖先（<see cref="BubbleUp"/>），
    ///   适合给整个容器/列表设置一条提示；
    /// - 命中测试关闭（<see cref="HitTestVisible"/> = false）：鼠标可穿透提示窗口，
    ///   不会遮挡底下的控件交互。
    /// </summary>
    public partial class ToolTip : Control
    {
        private Control _owner;                     // 当前悬停解析出的提示宿主
        private bool _shown;                        // 是否正在显示
        private bool _popped;                       // 本宿主已到达 AutoPopDelay 自动隐藏，悬停不变则不再弹出
        private bool _cameFromVisibleTip;           // 切换宿主时上一个提示是否仍显示（决定 Initial/Reshow 延迟）
        private TimeSpan _hoverElapsed;             // 当前宿主累计悬停时间
        private TimeSpan _visibleElapsed;           // 提示累计显示时间
        private readonly List<string> _lines = new List<string>();   // 换行后的提示文本

        /// <summary>提示文本水平内边距（像素）。</summary>
        protected const float PaddingX = 10f;

        /// <summary>提示文本垂直内边距（像素）。</summary>
        protected const float PaddingY = 8f;

        public override ControlType ControlType => ControlType.SelfRenderControl;

        /// <summary>覆盖层控件：不参与鼠标命中测试，鼠标事件穿透到下方控件。</summary>
        public override bool HitTestVisible => false;

        /// <summary>
        /// 覆盖层控件：不参与普通 ZOrder 绘制排序，
        /// 由 Desktop 按 <see cref="DisplayMode"/> 决定的锚点插入绘制。
        /// </summary>
        public override bool IsOverlay => true;

        /// <summary>提示文本字体（未显式设置时，由挂载回退解析为父容器或桌面默认字体）。</summary>
        public override IFont Font { get => base.Font; set => base.Font = value; }

        /// <summary>
        /// 提示显示层级模式（两种模式下提示都是顶层控件，不会被任何容器裁剪）：
        /// <see cref="ToolTipDisplayMode.TopMost"/>——绘制在所有控件（含模态对话框）之上；
        /// <see cref="ToolTipDisplayMode.OwnerContainerTop"/>——紧随宿主所在窗口之后绘制，
        /// 覆盖该窗口内容，但会被更高层的窗口覆盖。
        /// </summary>
        public ToolTipDisplayMode DisplayMode { get; set; } = ToolTipDisplayMode.TopMost;

        /// <summary>首次悬停到弹出的延迟（默认 0.5 秒）。</summary>
        public TimeSpan InitialDelay { get; set; } = TimeSpan.FromMilliseconds(500);

        /// <summary>提示间切换延迟：从一个有提示的控件移到另一个时的再弹出延迟（默认 0.12 秒）。</summary>
        public TimeSpan ReshowDelay { get; set; } = TimeSpan.FromMilliseconds(120);

        /// <summary>显示持续时间：到时自动隐藏（默认 5 秒）。</summary>
        public TimeSpan AutoPopDelay { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>提示窗口最大宽度（像素），超宽文本自动换行。</summary>
        public float MaxWidth { get; set; } = 420f;

        /// <summary>悬停目标自身无提示文本时是否冒泡查祖先控件。</summary>
        public bool BubbleUp { get; set; } = true;

        /// <summary>
        /// 提示窗口相对宿主控件锚点的偏移（设计像素）。
        /// <see cref="FollowCursor"/> = false（默认）时，锚点取宿主控件右下外侧，
        /// 偏移叠加在宿主 <see cref="Control.Bounds"/> 的对应角上；
        /// <see cref="FollowCursor"/> = true 时，锚点取光标，偏移叠加在光标上。
        /// </summary>
        public Point CursorOffset { get; set; } = new Point(18, 20);

        /// <summary>
        /// 是否跟随光标定位（默认 false）。
        /// false：提示框锚定到被悬停控件（<see cref="Control.Bounds"/>），
        ///   同一控件每次悬停的提示位置恒定、可预测，不随光标在控件内移动而跳变；
        /// true：提示框每帧跟随光标（标准 WinForms 风格），位置随光标移动。
        /// </summary>
        public bool FollowCursor { get; set; } = false;

        private Color? _foregroundColor;

        /// <summary>提示文本颜色（null = 跟随主题 Text）。</summary>
        public Color ForegroundColor { get => _foregroundColor ?? Theme.Text; set => _foregroundColor = value; }

        /// <summary>提示框背景色主题回退：标题栏表面色。</summary>
        protected override Color DefaultBackgroundColor => Theme.TitleBar;

        /// <summary>提示框边框色主题回退：强调色（覆盖基类的主题边框色）。</summary>
        protected override Color DefaultBorderColor => Theme.Accent;

        /// <summary>动态提示内容：悬停时触发，处理器设置 e.Text 提供运行时计算的提示。</summary>
        public event EventHandler<ToolTipTextNeededEventArgs> ToolTipTextNeeded;

        /// <summary>创建悬停提示服务（初始隐藏，需 AddControl 到桌面后生效）。</summary>
        /// <param name="font">提示文本字体（可为 null，挂载时回退父容器或桌面默认字体）。</param>
        public ToolTip(IFont font = null)
        {
            Font = font;
            Name = "ToolTip";
            Visible = false;
        }

        /// <summary>为控件设置提示文本（等价于直接设置 control.ToolTipText）。</summary>
        public void SetToolTip(Control control, string text) => control.ToolTipText = text;

        protected override void UpdateCore(GameTime gameTime, ref InputState input)
        {
            if (Desktop == null) return;
            base.UpdateCore(gameTime, ref input);   // 填充 _input（取鼠标位置）
            if (Desktop == null) return;        // 防御：base 派发的事件可能重建 UI 移除本控件

            var (owner, text) = Resolve(Desktop.HoveredControl);
            if (!ReferenceEquals(owner, _owner))
            {
                _cameFromVisibleTip = _shown;
                _owner = owner;
                _hoverElapsed = TimeSpan.Zero;
                HideCore();
                _popped = false;
            }

            if (owner == null) return;

            _hoverElapsed += gameTime.ElapsedGameTime;
            if (!_shown && !_popped)
            {
                TimeSpan delay = _cameFromVisibleTip ? ReshowDelay : InitialDelay;
                if (_hoverElapsed >= delay)
                {
                    Show(text);
                }
            }
            else if (_shown)
            {
                _visibleElapsed += gameTime.ElapsedGameTime;
                // 显示期间每帧重定位：锚定控件时让提示框随宿主移动/布局变化保持贴合；
                // 跟随光标时让提示框紧贴实时光标。
                Position();
                if (_visibleElapsed >= AutoPopDelay)
                {
                    HideCore();
                    _popped = true;
                }
            }
        }

        /// <summary>
        /// 解析悬停控件的提示：优先控件自身的 ToolTipText，为空时触发
        /// <see cref="ToolTipTextNeeded"/> 事件，仍为空则按 <see cref="BubbleUp"/> 冒泡查祖先。
        /// </summary>
        private (Control owner, string text) Resolve(Control hovered)
        {
            bool hasSubscribers = ToolTipTextNeeded != null;
            Control current = hovered;
            while (current != null)
            {
                string text = current.ToolTipText;
                if (string.IsNullOrEmpty(text) && hasSubscribers)
                {
                    var e = new ToolTipTextNeededEventArgs(current);
                    ToolTipTextNeeded?.Invoke(this, e);
                    text = e.Text;
                }
                if (!string.IsNullOrEmpty(text))
                {
                    return (current, text);
                }
                if (!BubbleUp) break;
                current = current.Parent;
            }
            return (null, null);
        }

        private void HideCore()
        {
            _shown = false;
            Visible = false;
        }

        /// <summary>测量换行文本、计算窗口尺寸、定位到光标附近并置顶。</summary>
        protected void Show(string text)
        {
            _lines.Clear();
            _lines.AddRange(TextWrapping.Wrap(text, Font, Math.Max(60f, MaxWidth - PaddingX * 2)));

            float maxLineWidth = 0f;
            foreach (string line in _lines)
            {
                maxLineWidth = Math.Max(maxLineWidth, Font.MeasureString(line).X);
            }

            Size = new Point(
                (int)(maxLineWidth + PaddingX * 2),
                (int)(_lines.Count * Font.LineSpacing + PaddingY * 2));

            Position();
            _shown = true;
            Visible = true;
            _visibleElapsed = TimeSpan.Zero;
            // 层级不靠 ZOrder：本控件是覆盖层（IsOverlay），Desktop.Draw 按 DisplayMode
            // 决定的锚点插入绘制，期间任何控件 ZOrder 变化都不会影响提示层级。
        }

        /// <summary>
        /// 覆盖层绘制锚点：
        /// TopMost → null（绘制在所有控件之后，含模态对话框）；
        /// OwnerContainerTop → 当前宿主的顶层祖先（紧随其后绘制，覆盖该窗口内容
        /// 但被更高层窗口覆盖）；无宿主时退化为全局最顶层。
        /// </summary>
        internal override Control GetOverlayDrawAnchor()
        {
            if (DisplayMode == ToolTipDisplayMode.TopMost || _owner == null)
            {
                return null;
            }
            return _owner.GetTopParent();
        }

        /// <summary>按 <see cref="FollowCursor"/> 选择定位策略：跟随光标或锚定宿主控件。</summary>
        protected void Position()
        {
            if (FollowCursor || _owner == null)
            {
                PositionAtCursor();
            }
            else
            {
                PositionAtOwner();
            }
        }

        /// <summary>定位到光标右下方；越出桌面边界时翻转到光标左侧/上方并钳制。</summary>
        protected void PositionAtCursor()
        {
            Point mouse = Desktop.ScreenLocationToDesign(CurrentMouseState.Position);
            int x = mouse.X + CursorOffset.X;
            int y = mouse.Y + CursorOffset.Y;
            if (x + Width > Desktop.Width)
            {
                x = Math.Max(0, mouse.X - Width - CursorOffset.X);
            }
            if (y + Height > Desktop.Height)
            {
                y = Math.Max(0, mouse.Y - Height - CursorOffset.Y / 2);
            }
            Location = new Point(x, y);
        }

        /// <summary>
        /// 锚定到宿主控件（<see cref="_owner"/>）附近：默认置于宿主右下外侧
        /// （叠加 <see cref="CursorOffset"/>），越出桌面边界时翻转到宿主左侧/上方并钳制到可视区。
        /// 与跟随光标相比，同一控件的提示位置恒定、可预测，不随光标在控件内移动而跳变。
        /// </summary>
        protected void PositionAtOwner()
        {
            Rectangle b = _owner.Bounds;
            int x = b.Left + CursorOffset.X;
            int y = b.Bottom + CursorOffset.Y;
            if (x + Width > Desktop.Width)
            {
                x = Math.Max(0, b.Right - Width);
            }
            if (x < 0)
            {
                x = 0;
            }
            if (y + Height > Desktop.Height)
            {
                y = Math.Max(0, b.Top - Height - CursorOffset.Y);
            }
            if (y < 0)
            {
                y = 0;
            }
            Location = new Point(x, y);
        }

        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            // 只有真正弹出时才绘制：ToolTip 作为根层覆盖控件常驻，未悬停时不能占一块背景。
            if (!_shown || !Visible || Font == null || Desktop == null) return;

            // 裁剪到自身范围（PushClip 自动与祖先裁剪取交集，离开作用域自动恢复）
            using (ctx.PushClip(Bounds))
            {
                ctx.BeginBatch();
                {
                    ctx.FillRectangle(Bounds, BackgroundColor);
                    ctx.DrawRectangle(Bounds, BorderColor, Theme.BorderThickness);

                    float y = Bounds.Y + PaddingY;
                    foreach (string line in _lines)
                    {
                        if (line.Length > 0)
                        {
                            ctx.DrawString(Font, line, new Vector2(Bounds.X + PaddingX, y), ForegroundColor);
                        }
                        y += Font.LineSpacing;
                    }
                }
                ctx.EndBatch();
            }
        }
    }
}
