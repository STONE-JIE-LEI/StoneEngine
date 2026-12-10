using StoneEngine.Core;

namespace StoneEngine.ImGui
{
    /// <summary>
    /// 把 ImGui 作为<b>UI 输入层</b>接入输入管线（Priority 200，介于 DebugConsole 100 与 GamePlayer 300 之间）。
    /// <para>
    /// 动机：本引擎的游戏场景占满<b>整个窗口</b>，ImGui 只是叠在场景之上的 UI。
    /// 若 ImGui 需要的输入不在地管线里被消费，下层的游戏层会照样拿到 ——
    /// 表现就是「点 ImGui 面板同时驱动游戏」（输入穿透）。
    /// </para>
    /// <para>
    /// 与 <c>StoneEngine.GUI</c> 的 <c>UIInputLayer</c> 同模型、同优先级：
    /// GUI 模块那层由 <c>UIDesktop</c> 懒注册（游戏内自绘 UI 用），本层由<b>嵌入 ImGui 的宿主</b>注册
    /// （编辑器 / 调试工具）。<b>两层可共存</b>：各自按自己的可见性消费。
    /// </para>
    /// <para>
    /// ⚠ 消费模型只对「经输入管线查询」的代码生效
    /// （<c>InputLayer.GetMouseButtonDown/GetKey/GetAxis</c> 等已按消费过滤）。
    /// 若游戏代码直接读 <c>Mouse.GetState()</c>/<c>Keyboard.GetState()</c>，管线<b>无法</b>拦截 ——
    /// 那类代码应改用管线，或查询 <c>InputPipeline.CurrentConsumed</c>。
    /// </para>
    /// </summary>
    public sealed class ImGuiInputLayer : StoneEngine.InputLayer
    {
        private readonly IImGuiSystem? _imgui;

        /// <summary>构造并绑定 ImGui 系统。</summary>
        /// <param name="imgui">ImGui 系统（可空：为空时不消费任何输入）。</param>
        public ImGuiInputLayer(IImGuiSystem? imgui) : base("ImGuiUI", 200)
        {
            _imgui = imgui;
        }

        /// <summary>测试接缝：强制鼠标捕获状态（null = 用 ImGui 真实状态）。</summary>
        public bool? CaptureMouseOverride { get; set; }

        /// <summary>
        /// <b>视口矩形</b>（屏幕像素；宿主每帧设置，如编辑器视口面板）。
        /// <para>
        /// 设了它 ⇒ 鼠标分流<b>按矩形判断</b>：视口内放行（游戏/编辑器视口处理），视口外消费（UI 面板）。
        /// 这是「RT 视口」架构下的正确规则 —— 视口本身也是 ImGui 窗口，
        /// 用 <c>WantCaptureMouse</c> 判断会让游戏永远收不到鼠标。
        /// </para>
        /// <para>未设置（宽或高 ≤0）⇒ 退回 <c>WantCaptureMouse</c>（整窗游戏 + ImGui 浮层的旧模型）。</para>
        /// </summary>
        public Microsoft.Xna.Framework.Rectangle ViewportRect { get; set; }

        /// <summary>
        /// <b>视口窗口是否是"鼠标下最顶层窗口"</b>（宿主每帧设置，如编辑器的 <c>ViewportPanel</c>）。
        /// <para>
        /// ★ 堵住「按 rect 分流」的<b>固有缺口</b>：浮动面板 / 弹窗 / 下拉 / 停靠标签只要盖在视口上，
        /// 鼠标就仍在视口 rect 内 —— 但那一击是给 UI 的，<b>不该</b>放行给游戏，否则就是输入穿透
        /// （点面板按钮同时驱动游戏）。
        /// </para>
        /// <para>
        /// 取值来源：视口窗口的 <c>IsWindowHovered()</c>（默认 flags 要求"当前窗口被 hover
        /// 且未被其它窗口 / popup 遮挡"）—— 正是"鼠标下最顶层就是视口本身"这一判断。
        /// </para>
        /// <para>默认 <c>true</c>：未接入该信息的宿主行为与旧版完全一致（向后兼容、opt-in）。</para>
        /// </summary>
        public bool ViewportHoveredByMouse { get; set; } = true;

        /// <summary>
        /// 鼠标是否<b>真的在视口上</b>：坐标落在视口 rect 内，<b>且</b>视口窗口是鼠标下最顶层
        /// （未被浮动面板 / 弹窗 / 下拉 / 停靠标签遮挡）。
        /// <para>
        /// ★ 这是"视口交互该不该响应鼠标"的<b>唯一权威定义</b>：
        /// 编辑器视口交互（滚轮缩放 / 中键平移 / 左键拾取 / Gizmo 命中）与输入管线都走它。
        /// </para>
        /// <para>
        /// 各处各写一份"rect 包含判断"正是<b>输入穿透</b>的成因 —— 浮动面板浮在视口上时，
        /// 鼠标坐标仍落在视口 rect 内，于是"点面板"和"操作视口"同时发生。
        /// </para>
        /// </summary>
        public static bool IsMouseOverViewportAt(Microsoft.Xna.Framework.Vector2 mouse,
            Microsoft.Xna.Framework.Rectangle viewport, bool viewportHovered)
        {
            if (viewport.Width <= 0 || viewport.Height <= 0) return false;
            if (!viewportHovered) return false;
            return mouse.X >= viewport.Left && mouse.X < viewport.Right
                && mouse.Y >= viewport.Top && mouse.Y < viewport.Bottom;
        }

        /// <summary>
        /// 鼠标分流规则（<b>纯函数</b>，便于自检断言）：
        /// <list type="bullet">
        /// <item>无视口 ⇒ 按 ImGui 捕获状态消费；</item>
        /// <item>有视口 ⇒ 与 <see cref="IsMouseOverViewportAt"/> <b>完全互补</b>：
        /// 鼠标在视口上则放行，其余（视口外、或被 UI 遮挡）一律消费。</item>
        /// </list>
        /// </summary>
        /// <param name="mouse">鼠标位置（屏幕像素）。</param>
        /// <param name="viewport">视口矩形（宽或高 ≤0 视为未设置）。</param>
        /// <param name="imGuiWantsMouse">无视口时的回退依据（ImGui 是否要鼠标）。</param>
        /// <param name="viewportHovered">视口窗口是否为鼠标下最顶层（见 <see cref="ViewportHoveredByMouse"/>）。</param>
        public static bool ShouldConsumeMouseAt(Microsoft.Xna.Framework.Vector2 mouse,
            Microsoft.Xna.Framework.Rectangle viewport, bool imGuiWantsMouse, bool viewportHovered = true)
        {
            bool hasViewport = viewport.Width > 0 && viewport.Height > 0;
            if (!hasViewport) return imGuiWantsMouse;
            return !IsMouseOverViewportAt(mouse, viewport, viewportHovered);
        }

        /// <summary>测试接缝：强制键盘捕获状态（null = 用 ImGui 真实状态）。</summary>
        public bool? CaptureKeyboardOverride { get; set; }

        /// <summary>当前是否应消费鼠标（视口内且未被 UI 遮挡时放行；无视口时回退 ImGui 捕获状态）。</summary>
        public bool ShouldConsumeMouse(Microsoft.Xna.Framework.Vector2 mouse)
            => ShouldConsumeMouseAt(mouse, ViewportRect,
                                    CaptureMouseOverride ?? (_imgui?.WantCaptureMouse ?? false),
                                    ViewportHoveredByMouse);

        /// <summary>
        /// 当前是否应消费键盘。
        /// <para>
        /// ★ 不用 <c>WantCaptureKeyboard</c>：编辑器开了 NavEnableKeyboard，它常年为真，
        /// 会导致<b>游戏永远收不到键盘</b>。只有「真正在文本框里输入」才该吞键盘；
        /// 无视口的旧模型（整窗游戏 + ImGui 浮层）才回退到 WantCaptureKeyboard。
        /// </para>
        /// </summary>
        public bool ShouldConsumeKeyboard
        {
            get
            {
                if (CaptureKeyboardOverride.HasValue) return CaptureKeyboardOverride.Value;
                bool hasViewport = ViewportRect.Width > 0 && ViewportRect.Height > 0;
                bool typing = ImGuiNET.ImGui.GetCurrentContext() != IntPtr.Zero
                              && ImGuiNET.ImGui.GetIO().WantTextInput;
                if (typing) return true;
                return !hasViewport && (_imgui?.WantCaptureKeyboard ?? false);
            }
        }

        /// <inheritdoc />
        protected override void OnProcessInput(in InputSnapshot snapshot, IConsumedInput consumed)
        {
            // 鼠标：视口外（编辑器 UI 区域）消费，视口内放行给游戏/视口
            var mouse = snapshot.MousePosition;
            if (ShouldConsumeMouse(new Microsoft.Xna.Framework.Vector2(mouse.X, mouse.Y)))
                consumed.ConsumeAllMouse();

            // 键盘被 ImGui 捕获（文本输入框获得焦点等）→ 连游戏动作轴一并消费，
            // 否则 GetAxis("Horizontal") 仍会驱动角色移动
            if (ShouldConsumeKeyboard)
            {
                consumed.ConsumeAllKeyboard();
                consumed.Consume("Horizontal");
                consumed.Consume("Vertical");
            }
        }
    }
}
