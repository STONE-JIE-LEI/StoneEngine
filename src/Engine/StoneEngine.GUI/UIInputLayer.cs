using Microsoft.Xna.Framework.Input;
using StoneEngine.Core;

namespace StoneEngine.GUI
{
    /// <summary>
    /// UI 输入层（Priority 200，介于 DebugConsole 和 GamePlayer 之间）。
    ///
    /// 每帧 ProcessInput：
    /// 1. 调用 Desktop.Update 处理控件树（hover/focus/事件派发/裁剪等）
    /// 2. 层自决消费：根据 Desktop 更新后的状态标记消费的输入
    ///    - 模态对话框打开 → 消费全部键盘+鼠标+游戏动作
    ///    - 控件获得焦点（如 TextBox）→ 消费全部键盘+游戏动作轴
    ///    - 鼠标 hover 在控件上 → 消费鼠标按钮
    ///
    /// 下层 GamePlayerLayer 通过过滤版查询方法自动跳过已消费的输入。
    /// </summary>
    public class UIInputLayer : InputLayer
    {
        private Desktop _desktop;

        public UIInputLayer() : base("UI", 200) { }

        /// <summary>设置当前场景的 UI 桌面。由 UIDesktop 组件在 Initialize / 场景恢复 Active 时调用。</summary>
        public void SetDesktop(Desktop desktop)
        {
            _desktop = desktop;
        }

        /// <summary>清除桌面引用。由 UIDesktop 组件在 Dispose 时调用。</summary>
        public void ClearDesktop()
        {
            _desktop = null;
        }

        /// <summary>
        /// 仅当传入桌面与当前持有桌面引用相同时才清除。
        /// 用于场景冻结/退出时安全注销：避免误清除其他场景（栈顶）已注册的 Desktop。
        /// </summary>
        /// <param name="desktop">期望被清除的桌面。</param>
        public void ClearDesktop(Desktop desktop)
        {
            if (desktop != null && ReferenceEquals(_desktop, desktop))
            {
                _desktop = null;
            }
        }

        protected override void OnProcessInput(in InputSnapshot snapshot, IConsumedInput consumed)
        {
            if (_desktop == null || !_desktop.IsEnable || !_desktop.IsVisible)
                return;

            // 先快照“本帧开始时是否处于模态”：Desktop.Update 内部可能因输入事件
            // （例如 Esc 关闭对话框）把模态对话框关闭；若用更新后的状态判断，会出现
            // “同帧内先关模态 → 本层不再消费键盘 → 游戏侧又在同一帧把菜单重新打开”的重入 Bug。
            // 以帧初状态为准，可保持整帧输入消费的一致性。
            bool wasModal = _desktop.HasModalDialog;

            // 1. 驱动 Desktop 控件树更新（输入采集/hover/focus/事件派发）
            _desktop.Update(GameTime, snapshot);

            // ⚠️ Desktop.Update 派发的事件（如按钮 Click 回调）可能触发场景切换，
            // 导致本场景的 UIDesktop 被 Dispose → ClearDesktop() 在同帧内把 _desktop 置空。
            // 必须在继续访问 _desktop 之前复查引用，否则后续 FocusedControl/HoveredControl 抛 NRE。
            if (_desktop == null) return;

            // 2. 层自决：根据 Desktop 状态决定消费哪些输入
            if (wasModal)
            {
                // 模态对话框打开时（含本帧初处于模态、更新中被关闭的情形）消费全部输入，完全阻断游戏层
                consumed.ConsumeAllKeyboard();
                consumed.ConsumeAllMouse();
                consumed.Consume("Horizontal");
                consumed.Consume("Vertical");
                return;
            }

            // 只有文本输入控件获得焦点才吞键盘/动作轴；Button/Label/Panel 获得焦点不阻断玩家操作。
            if (_desktop.FocusedControl is ITextInputControl)
            {
                consumed.ConsumeAllKeyboard();
                // 同时消费游戏动作轴，使 GamePlayerLayer.GetAxis("Horizontal") 返回 0
                consumed.Consume("Horizontal");
                consumed.Consume("Vertical");
            }

            // 鼠标 hover 在 UI 控件上 → 消费鼠标按钮（避免穿透到游戏）
            if (_desktop.HoveredControl != null)
            {
                consumed.Consume(MouseButton.Left);
                consumed.Consume(MouseButton.Right);
                consumed.Consume(MouseButton.Middle);
            }
        }
    }
}
