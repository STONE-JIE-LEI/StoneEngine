using Microsoft.Xna.Framework;
using StoneEngine.Rendering.Text;

namespace StoneEngine.GUI
{
    /// <summary>
    /// WinForms UserControl 风格的组合控件基座：把多个现有控件（Button/Label/CheckBox 等）
    /// 声明式组合成一个可复用的新控件，避免逐控件过程式摆放的重复代码。
    ///
    /// 组合控件是 <see cref="Panel"/> 的子类，直接获得容器控件的全部能力：
    /// 子控件裁剪、自动滚动、锚定布局、递归 Update/Draw、命中测试递归（Desktop 对
    /// ContainerControl 自动下钻）——组合后的子控件无需任何自定义粘合代码即可
    /// 正常交互与绘制。
    ///
    /// 相对 Panel 额外提供组合语义：
    /// <list type="bullet">
    /// <item><description><see cref="BuildLayout"/>：构造期一次性构建子控件布局与内部事件接线的模板钩子
    /// （等价 WinForms InitializeComponent 模式）；</description></item>
    /// <item><description>整体单元语义：<see cref="Control.Enabled"/> / <see cref="Control.Visible"/>
    /// 变更级联到全部子控件，并释放内部焦点（WinForms 风格：父禁用/隐藏即整体不可交互）；</description></item>
    /// <item><description><see cref="FitToContent"/>：尺寸自适应为当前内容范围。</description></item>
    /// </list>
    /// </summary>
    public class CompositeControl : Panel
    {
        /// <summary>创建组合控件（默认 480×270，子类通常在 <see cref="BuildLayout"/> 后
        /// 调用 <see cref="FitToContent"/> 或自行设置尺寸）。</summary>
        /// <param name="font">字体（可为 null，挂载时回退父容器或桌面默认字体）。</param>
        protected CompositeControl(IFont font = null) : base(font)
        {
            // 模板钩子：子类在 BuildLayout() 中一次性创建/摆放子控件并接线内部事件。
            // 子类字段初始化器先于基类构造执行，因此 BuildLayout() 中可安全访问。
            BuildLayout();
        }

        /// <summary>
        /// 构建子控件布局与内部事件接线的钩子（仅构造期调用一次）。
        /// 约定：子类在这里创建子控件，用 <c>AddControl(...)</c>（含带
        /// <c>LayoutsFlags</c> 的自动排布重载）摆放，并订阅子控件事件转发到
        /// 本组合控件暴露的逻辑事件；不要在子类构造函数体内构建（构造函数体在 BuildLayout()
        /// 之后执行，会覆盖此处设置的布局）。
        /// </summary>
        protected virtual void BuildLayout() { }

        /// <summary>
        /// 整体单元语义：本控件禁用时级联禁用到全部子控件，并释放内部焦点。
        /// 子控件若自身是 <see cref="CompositeControl"/>，其 OnEnabledChanged 会继续级联到它的子控件。
        /// 与引擎 GameForm 模态禁用子控件的既有先例一致：直接改写子控件状态，简单可预期。
        /// </summary>
        protected override void OnEnabledChanged()
        {
            base.OnEnabledChanged();
            foreach (var child in Controls)
            {
                child.Enabled = Enabled;
            }
            if (!Enabled) Desktop?.ReleaseFocusIfContained(this);
        }

        /// <summary>
        /// 整体单元语义：本控件隐藏时级联隐藏到全部子控件，并释放内部焦点。
        /// 隐藏的容器子树仍会执行 Draw（Desktop 不跳过），子控件 Visible=false 才能在
        /// 绘制与命中测试两个层面同时屏蔽整棵子树。
        /// </summary>
        protected override void OnVisibleChanged()
        {
            base.OnVisibleChanged();
            foreach (var child in Controls)
            {
                child.Visible = Visible;
            }
            if (!Visible) Desktop?.ReleaseFocusIfContained(this);
        }

        /// <summary>
        /// 把当前外观行为传播到内部子控件（递归）。组合控件自身没有独立背景时，
        /// 让内部输入框/按钮也按同一工作区圆角公式绘制，避免外部圆角、内部方角。
        /// </summary>
        internal void SyncAppearanceToChildren()
        {
            foreach (Control child in Controls)
            {
                child.AppearanceEffect.Kind = AppearanceEffect.Kind;
                child.AppearanceEffect.CornerRadius = AppearanceEffect.CornerRadius;
                if (child is CompositeControl nested) nested.SyncAppearanceToChildren();
            }
        }

        /// <summary>尺寸自适应为当前内容范围（<see cref="Panel.ContentExtent"/>：可见子控件的最右/最下缘）。</summary>
        public void FitToContent()
        {
            var extent = ContentExtent;
            Size = new Point(extent.X, extent.Y);
        }
    }
}