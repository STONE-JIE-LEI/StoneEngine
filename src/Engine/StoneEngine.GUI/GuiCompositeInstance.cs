using System;
using System.Collections.Generic;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 数据驱动的组合控件实例容器（<c>.gui</c> 节点类型 <c>Composite</c>）。
    /// <para>
    /// 与代码式 <see cref="CompositeControl"/> 的区别：本类不写 <c>BuildLayout</c>，
    /// 内容由 <see cref="GuiTreeBuilder"/> 按 <c>properties.template</c> 解析 .comc 后深拷贝并挂进来。
    /// 继承 <see cref="CompositeControl"/> 是为了复用「整体单元」语义：
    /// 实例禁用/隐藏时级联到组合控件子控件，并释放内部焦点。
    /// </para>
    /// <para>
    /// ★ 子控件是在 <see cref="GuiTreeBuilder.ApplyToControl"/> 已写好实例 Enabled/Visible 之后
    /// 才 <c>AddControl</c> 进来的，所以这里记录每个子控件的 authored 状态，并在父级
    /// 禁用/隐藏时立即应用；父级重新启用/显示时恢复 authored 值。
    /// </para>
    /// </summary>
    public sealed class GuiCompositeInstance : CompositeControl
    {
        private readonly Dictionary<Control, (bool Enabled, bool Visible)> _authored = new();

        /// <summary>实例引用的组合控件名（schema Apply 写入；诊断/测试用，构建以 data.Properties 为准）。</summary>
        public string? TemplateName { get; set; }

        /// <summary>实例缩放策略（schema Apply 写入；诊断用，构建以 data.Properties 为准）。</summary>
        public string? ScalePolicy { get; set; }

        /// <summary>外观来源（schema Apply 写入；诊断用，构建以 data.Properties 为准）。</summary>
        public string? Appearance { get; set; }

        /// <summary>
        /// 内容字号缩放比例（构建期写入；1 = 不缩放 = 第二十轮行为）。
        /// <para>★ 只在模板根**未显式设字号**时写入：显式字号已在烘焙阶段乘过，再乘会二次缩放。
        /// 挂载时（<see cref="OnAddedToDesktop"/>）按本控件的实际字号重放，让内容根及其后代
        /// 继承到「宿主字号 × 实例比例」，而不是猜一个固定基数。</para>
        /// </summary>
        public float ContentFontScale { get; set; } = 1f;

        /// <summary>组合控件内容根（构建后写入；没有 .comc/解析失败时为 null）。</summary>
        public Control? ContentRoot { get; internal set; }

        /// <summary>创建实例容器（默认透明、输入穿透由 <see cref="GuiTreeBuilder"/> 写，内部不滚动）。</summary>
        public GuiCompositeInstance() : base(null)
        {
            AutoScroll = false;
        }

        /// <inheritdoc/>
        public override void AddControl(Control control)
        {
            base.AddControl(control);
            TrackAuthored(control);
        }

        /// <inheritdoc/>
        public override void AddControl(Control control, LayoutsFlags flags, int interval = 10)
        {
            base.AddControl(control, flags, interval);
            TrackAuthored(control);
        }

        private void TrackAuthored(Control? control)
        {
            if (control == null) return;
            _authored[control] = (control.Enabled, control.Visible);
            if (!Enabled) control.Enabled = false;
            if (!Visible) control.Visible = false;
        }

        /// <inheritdoc/>
        protected override void OnEnabledChanged()
        {
            base.OnEnabledChanged();
            if (Enabled) RestoreAuthored();
        }

        /// <inheritdoc/>
        protected override void OnVisibleChanged()
        {
            base.OnVisibleChanged();
            if (Visible) RestoreAuthored();
        }

        /// <summary>
        /// 挂载时按实例比例重放内容字号。
        /// <para>★ 时序依据：<c>Control.Desktop</c> 的 setter 先解析本控件字体（父容器已解析）→
        /// 再触发本钩子 → <c>Desktop.PropagateDesktop</c> 才把 Desktop 递归传播给子控件。
        /// 因此这里写 <c>ContentRoot.FontSize</c> 时内容根还没挂载，值会被缓存为「期望字号」，
        /// 在它挂载时覆盖继承值，其子树再继续继承缩放后的字号。</para>
        /// </summary>
        protected internal override void OnAddedToDesktop()
        {
            base.OnAddedToDesktop();
            if (ContentRoot == null) return;
            if (Math.Abs(ContentFontScale - 1f) < 1e-3f) return;
            if (Font == null) return;
            ContentRoot.FontSize = MathF.Max(1f, Font.FontSize * ContentFontScale);
        }

        private void RestoreAuthored()
        {
            foreach (KeyValuePair<Control, (bool Enabled, bool Visible)> pair in _authored)
            {
                if (pair.Key == null) continue;
                pair.Key.Enabled = pair.Value.Enabled;
                pair.Key.Visible = pair.Value.Visible;
            }
        }
    }
}
