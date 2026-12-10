using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using StoneEngine.GUI.Controls;
using StoneEngine.Nodes;

namespace StoneEngine.GUI
{
    /// <summary>控件事件分发器（由宿主实现：把方法名解析成脚本/组件上的 [EventCallback] 并调用）。</summary>
    public interface IGuiEventDispatcher
    {
        /// <summary>调用 <paramref name="owner"/> 上的事件方法；找不到/失败只记日志，不抛。</summary>
        void Dispatch(Node? owner, string methodName);
    }

    /// <summary>
    /// <c>.gui</c> 的控件事件键（<see cref="GuiNodeData.Events"/> 的键）。
    /// <para>只存方法名、不序列化 delegate；运行时在事件发生点重新解析（脚本热重载后仍生效）。</para>
    /// <para>
    /// ★★ <b>单一事件目录</b>：编辑器「事件」下拉列出的事件 = 运行时真正挂接的事件，
    /// 两者都只读 <see cref="Bindings"/>，不允许各写一份
    /// （历史问题：基类 14 个事件里只接了 <c>click</c>，编辑器也只列了 click + 少数专属事件）。
    /// </para>
    /// </summary>
    public static class GuiEventKeys
    {
        /// <summary>点击。</summary>
        public const string Click = "click";
        /// <summary>勾选变化（CheckBox）。</summary>
        public const string CheckedChanged = "checkedChanged";
        /// <summary>文本变化（TextBox/InputBox/RichTextBox）。</summary>
        public const string TextChanged = "textChanged";
        /// <summary>进入输入状态（开始编辑）。</summary>
        public const string InputEnter = "inputEnter";
        /// <summary>退出输入状态（结束编辑）。</summary>
        public const string InputExit = "inputExit";
        /// <summary>数值变化（NumericUpDown/TrackBar/HorizontalProgressBar）。</summary>
        public const string ValueChanged = "valueChanged";
        /// <summary>拖动中（TrackBar：拖动滑块持续触发）。</summary>
        public const string Scroll = "scroll";
        /// <summary>选中项变化（ComboBox/ListBox/TabControl）。</summary>
        public const string SelectedChanged = "selectedChanged";

        /// <summary>窗体显示（GameForm）。</summary>
        public const string FormShowing = "formShowing";
        /// <summary>窗体隐藏（GameForm）。</summary>
        public const string FormHiding = "formHiding";
        /// <summary>模态子窗体打开（GameForm）。</summary>
        public const string DialogShowing = "dialogShowing";
        /// <summary>模态子窗体关闭（GameForm）。</summary>
        public const string DialogHiding = "dialogHiding";
        /// <summary>窗体关闭（GameForm：ESC / 关闭按钮 / 代码 Hide 都走这里）。</summary>
        public const string FormClosed = "formClosed";
        /// <summary>ESC 关闭前（GameForm）。</summary>
        public const string FormEscapeClosing = "formEscapeClosing";
        /// <summary>ESC 关闭后（GameForm）。</summary>
        public const string FormEscapeClosed = "formEscapeClosed";

        /// <summary>鼠标按下（基类，所有控件）。</summary>
        public const string MouseDown = "mouseDown";
        /// <summary>鼠标抬起（基类）。</summary>
        public const string MouseUp = "mouseUp";
        /// <summary>鼠标移动（基类）。</summary>
        public const string MouseMove = "mouseMove";
        /// <summary>鼠标移入（基类）。</summary>
        public const string MouseHover = "mouseHover";
        /// <summary>鼠标移出（基类）。</summary>
        public const string MouseLeave = "mouseLeave";
        /// <summary>按键按下（基类，需焦点）。</summary>
        public const string KeyDown = "keyDown";
        /// <summary>按键抬起（基类，需焦点）。</summary>
        public const string KeyUp = "keyUp";
        /// <summary>字符输入（基类，需焦点）。</summary>
        public const string KeyPress = "keyPress";
        /// <summary>获得焦点（基类）。</summary>
        public const string FocusEnter = "focusEnter";
        /// <summary>失去焦点（基类）。</summary>
        public const string FocusLeave = "focusLeave";
        /// <summary>尺寸变化（基类）。</summary>
        public const string Resize = "resize";

        /// <summary>一条事件绑定：键、中文标签、适用控件类型（空 = 所有控件）、挂接动作。</summary>
        internal readonly record struct Binding(string Key, string Label, string[] Types,
            Action<Control, Action> Attach);

        private static readonly string[] Every = Array.Empty<string>();
        private static readonly string[] TextInputs = { "TextBox", "InputBox", "RichTextBox" };
        private static readonly string[] ValueControls = { "NumericUpDown", "TrackBar", "HorizontalProgressBar" };
        private static readonly string[] Selectors = { "ComboBox", "ListBox", "TabControl" };
        private static readonly string[] Forms = { "GameForm" };

        /// <summary>
        /// 全量事件目录（顺序 = 编辑器显示顺序：常用 → 控件专属 → 窗体 → 指针 → 键盘 → 焦点 → 尺寸）。
        /// <para>★ 每条 <c>Attach</c> 自己用 <c>is</c> 守卫类型；<c>Types</c> 只用于编辑器列表过滤。</para>
        /// </summary>
        internal static readonly Binding[] Bindings =
        {
            new(Click, "点击", Every, (c, fire) => c.Click += (_, _) => fire()),
            new(CheckedChanged, "勾选变化", new[] { "CheckBox" },
                (c, fire) =>
                {
                    if (c is CheckBox box) box.CheckChanged += (_, _) => fire();
                }),
            new(TextChanged, "文本变化", TextInputs,
                (c, fire) =>
                {
                    switch (c)
                    {
                        case TextBox t: t.TextChange += (_, _) => fire(); break;
                        case InputBox i: i.TextChange += (_, _) => fire(); break;
                        case RichTextBox r: r.TextChange += (_, _) => fire(); break;
                    }
                }),
            new(InputEnter, "进入输入状态", TextInputs,
                (c, fire) =>
                {
                    switch (c)
                    {
                        case TextBox t: t.EnterInputState += (_, _) => fire(); break;
                        case InputBox i: i.EnterInputState += (_, _) => fire(); break;
                        case RichTextBox r: r.EnterInputState += (_, _) => fire(); break;
                    }
                }),
            new(InputExit, "退出输入状态", TextInputs,
                (c, fire) =>
                {
                    switch (c)
                    {
                        case TextBox t: t.ExitInputState += (_, _) => fire(); break;
                        case InputBox i: i.ExitInputState += (_, _) => fire(); break;
                        case RichTextBox r: r.ExitInputState += (_, _) => fire(); break;
                    }
                }),
            new(ValueChanged, "数值变化", ValueControls,
                (c, fire) =>
                {
                    switch (c)
                    {
                        case NumericUpDown n: n.ValueChanged += (_, _) => fire(); break;
                        case TrackBar t: t.ValueChanged += (_, _) => fire(); break;
                        case HorizontalProgressBar p: p.ValueChanged += (_, _) => fire(); break;
                    }
                }),
            new(Scroll, "拖动中", new[] { "TrackBar" },
                (c, fire) =>
                {
                    if (c is TrackBar bar) bar.Scroll += (_, _) => fire();
                }),
            new(SelectedChanged, "选中项变化", Selectors,
                (c, fire) =>
                {
                    switch (c)
                    {
                        case ComboBox cb: cb.SelectedIndexChanged += (_, _) => fire(); break;
                        case ListBox lb: lb.SelectedIndexChanged += (_, _) => fire(); break;
                        case TabControl tc: tc.SelectedIndexChanged += (_, _) => fire(); break;
                    }
                }),
            new(FormShowing, "窗体显示", Forms,
                (c, fire) =>
                {
                    if (c is GameForm f) f.Showing += (_, _) => fire();
                }),
            new(FormHiding, "窗体隐藏", Forms,
                (c, fire) =>
                {
                    if (c is GameForm f) f.Hiding += (_, _) => fire();
                }),
            new(DialogShowing, "模态打开", Forms,
                (c, fire) =>
                {
                    if (c is GameForm f) f.DialogShowing += (_, _) => fire();
                }),
            new(DialogHiding, "模态关闭", Forms,
                (c, fire) =>
                {
                    if (c is GameForm f) f.DialogHiding += (_, _) => fire();
                }),
            new(FormClosed, "窗体关闭", Forms,
                (c, fire) =>
                {
                    if (c is GameForm f) f.FormClosed += (_, _) => fire();
                }),
            new(FormEscapeClosing, "ESC 关闭前", Forms,
                (c, fire) =>
                {
                    if (c is GameForm f) f.EscapeClosing += (_, _) => fire();
                }),
            new(FormEscapeClosed, "ESC 关闭后", Forms,
                (c, fire) =>
                {
                    if (c is GameForm f) f.EscapeClosed += (_, _) => fire();
                }),
            new(MouseDown, "鼠标按下", Every, (c, fire) => c.MouseDown += (_, _) => fire()),
            new(MouseUp, "鼠标抬起", Every, (c, fire) => c.MouseUp += (_, _) => fire()),
            new(MouseMove, "鼠标移动", Every, (c, fire) => c.MouseMove += (_, _) => fire()),
            new(MouseHover, "鼠标移入", Every, (c, fire) => c.MouseHover += (_, _) => fire()),
            new(MouseLeave, "鼠标移出", Every, (c, fire) => c.MouseLeave += (_, _) => fire()),
            new(KeyDown, "按键按下", Every, (c, fire) => c.KeyDown += (_, _) => fire()),
            new(KeyUp, "按键抬起", Every, (c, fire) => c.KeyUp += (_, _) => fire()),
            new(KeyPress, "字符输入", Every, (c, fire) => c.KeyPress += (_, _) => fire()),
            new(FocusEnter, "获得焦点", Every, (c, fire) => c.Enter += (_, _) => fire()),
            new(FocusLeave, "失去焦点", Every, (c, fire) => c.Leave += (_, _) => fire()),
            new(Resize, "尺寸变化", Every, (c, fire) => c.Resize += (_, _) => fire()),
        };

        /// <summary>
        /// 某控件类型支持的事件（键 + 中文标签；顺序 = 面板显示顺序）。
        /// <para>组合实例是布局容器：事件绑定在模板内控件上（所有实例共享），实例本身不提供事件。</para>
        /// </summary>
        public static IReadOnlyList<(string Key, string Label)> For(string? type)
        {
            if (string.Equals(type, GuiComposite.NodeType, StringComparison.Ordinal))
                return Array.Empty<(string Key, string Label)>();
            var list = new List<(string, string)>();
            foreach (Binding binding in Bindings)
            {
                if (binding.Types.Length > 0 && Array.IndexOf(binding.Types, type) < 0) continue;
                list.Add((binding.Key, binding.Label));
            }
            return list;
        }

        /// <summary>某控件类型是否支持该事件键。</summary>
        public static bool IsSupported(string? type, string key)
        {
            foreach (Binding binding in Bindings)
            {
                if (!string.Equals(binding.Key, key, StringComparison.Ordinal)) continue;
                return binding.Types.Length == 0
                       || (!string.IsNullOrEmpty(type) && Array.IndexOf(binding.Types, type) >= 0);
            }
            return false;
        }

        /// <summary>给一个控件挂上**目录里全部**事件（不适用的由各自的 <c>is</c> 守卫空转）。</summary>
        internal static void Attach(Control control, Action<string> fire)
        {
            foreach (Binding binding in Bindings)
                binding.Attach(control, () => fire(binding.Key));
        }
    }

    /// <summary>
    /// 把资产里的 <see cref="GuiNodeData.Events"/> 挂到运行时控件事件上。
    /// <para>
    /// ★ 每个控件只挂一次（<see cref="ConditionalWeakTable{TKey,TValue}"/>）；事件触发时**重新读取**
    /// 节点的 <see cref="GuiNodeData.Events"/>，所以编辑器里改方法名不需要重建控件树。
    /// </para>
    /// <para>★ 构建/重建后调用 <see cref="AttachAll"/>；没有 dispatcher 时只是空转（不抛）。</para>
    /// </summary>
    public static class GuiControlEvents
    {
        /// <summary>
        /// 为 true 时不派发任何控件事件（GUI 编辑模式只渲染，属性变更也不触发脚本回调）。
        /// 由编辑器按「GUI 编辑 && 未运行」每帧设置；运行时默认 false。
        /// </summary>
        public static bool SuppressDispatch { get; set; }

        /// <summary>可重入抑制深度（绑定写入期间 → 不派发脚本事件；与 <see cref="SuppressDispatch"/> 叠加）。</summary>
        private static int _suppressDepth;

        /// <summary>进入抑制区（必须与 <see cref="EndSuppress"/> 配对，建议 try/finally）。</summary>
        internal static void BeginSuppress() => _suppressDepth++;

        /// <summary>离开抑制区。</summary>
        internal static void EndSuppress()
        {
            if (_suppressDepth > 0) _suppressDepth--;
        }

        private static readonly ConditionalWeakTable<Control, object> Attached = new();

        /// <summary>给整棵树挂接事件（map = 数据节点 → 控件）。</summary>
        public static void AttachAll(IDictionary<GuiNodeData, Control>? map, Func<Node?>? owner,
            IGuiEventDispatcher? dispatcher)
        {
            if (map == null || map.Count == 0) return;
            foreach (KeyValuePair<GuiNodeData, Control> pair in map)
            {
                if (pair.Value == null) continue;
                Attach(pair.Value, pair.Key, owner, dispatcher);
            }
        }

        /// <summary>给单个控件挂接目录里的全部事件（回调时再看事件表里有没有方法）。</summary>
        public static void Attach(Control control, GuiNodeData data, Func<Node?>? owner,
            IGuiEventDispatcher? dispatcher)
        {
            if (control == null || data == null) return;
            if (Attached.TryGetValue(control, out _)) return;
            Attached.Add(control, new object());

            void Fire(string key)
            {
                if (SuppressDispatch || _suppressDepth > 0) return;
                if (data.Events == null || !data.Events.TryGetValue(key, out string? method)
                    || string.IsNullOrWhiteSpace(method))
                {
                    return;
                }
                if (dispatcher == null)
                {
                    StoneEngine.Core.DebugLog.Warn(
                        $"[GUI] 控件事件「{key}」未接线（宿主没有设置 IGuiEventDispatcher）。");
                    return;
                }
                dispatcher.Dispatch(owner?.Invoke(), method!);
            }

            GuiEventKeys.Attach(control, Fire);
        }
    }
}
