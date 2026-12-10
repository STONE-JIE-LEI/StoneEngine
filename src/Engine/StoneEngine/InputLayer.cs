using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Core;
using System;

namespace StoneEngine
{
    /// <summary>
    /// InputLayer 抽象基类：提供过滤版输入查询方法（自动跳过已被高优先级层消费的输入）。
    ///
    /// 子类重写 <see cref="OnProcessInput"/> 决定消费哪些输入；
    /// 也可通过 <see cref="GetKeyDown"/>/<see cref="GetKey"/>/<see cref="GetAxis"/> 等方法轮询，
    /// 或直接订阅 <see cref="MouseDown"/>/<see cref="KeyDown"/> 等事件（两种取法语义一致，均遵循消费模型）。
    /// </summary>
    public abstract class InputLayer : IInputLayer
    {
        public string Name { get; }
        public int Priority { get; set; }
        public bool Enabled { get; set; } = true;

        /// <summary>本帧快照（由 Pipeline 在 ProcessInput 前设置）。</summary>
        protected InputSnapshot Snapshot { get; private set; }

        /// <summary>本帧消费追踪器（由 Pipeline 在 ProcessInput 前设置）。</summary>
        protected IConsumedInput Consumed { get; private set; }

        /// <summary>本帧 GameTime（由 Pipeline 在 ProcessInput 前设置）。</summary>
        protected GameTime GameTime { get; private set; }

        protected InputLayer(string name, int priority)
        {
            Name = name;
            Priority = priority;
        }

        /// <summary>
        /// 核心方法（模板方法，由 Pipeline 每帧调用）：
        /// 先执行子类 <see cref="OnProcessInput"/>（决定本层消费），再派发本帧输入事件。
        /// <para>
        /// 事件在「本层消费逻辑之后」派发，因此自动遵循消费模型：
        /// 若更高优先级层（或本层自身）已消费某输入，对应的事件不会触发。
        /// 例如 UI 层 hover 在控件上消费了鼠标左键，则 GamePlayer 层的 <see cref="MouseDown"/> 不会触发。
        /// </para>
        /// </summary>
        public void ProcessInput(in InputSnapshot snapshot, IConsumedInput consumed)
        {
            Snapshot = snapshot;
            Consumed = consumed;
            OnProcessInput(snapshot, consumed);
            RaiseFrameEvents();
        }

        /// <summary>
        /// 子类扩展点：每帧处理输入并标记消费。默认空实现。
        /// 与原 <see cref="ProcessInput"/> 语义一致，只是不再需要关心事件派发。
        /// 游戏逻辑也可完全不碰此方法，改为订阅本层的 MouseDown / KeyDown 等事件。
        /// </summary>
        protected virtual void OnProcessInput(in InputSnapshot snapshot, IConsumedInput consumed) { }

        // ── 输入事件（与轮询方法并行；订阅即用"事件风格"，不订阅可继续用 GetXxx 轮询）──
        // 事件在 OnProcessInput 之后派发，自动遵循消费模型：被更高优先级层（或本层）消费的输入不会触发。
        // sender 恒为 this（触发事件的 InputLayer 实例）。

        /// <summary>鼠标按钮本帧刚按下（已被消费则不触发）。</summary>
        public event EventHandler<InputLayerMouseButtonEventArgs> MouseDown;

        /// <summary>鼠标按钮本帧刚松开（已被消费则不触发）。</summary>
        public event EventHandler<InputLayerMouseButtonEventArgs> MouseUp;

        /// <summary>鼠标移动（位移非零且鼠标未被全消费）。</summary>
        public event EventHandler<InputLayerMouseMoveEventArgs> MouseMove;

        /// <summary>滚轮滚动（增量非零）。<see cref="InputLayerMouseWheelEventArgs.Delta"/> 为滚轮增量。</summary>
        public event EventHandler<InputLayerMouseWheelEventArgs> MouseWheel;

        /// <summary>键盘按键本帧刚按下（已被消费则不触发）。</summary>
        public event EventHandler<InputLayerKeyEventArgs> KeyDown;

        /// <summary>键盘按键本帧刚松开（已被消费则不触发）。</summary>
        public event EventHandler<InputLayerKeyEventArgs> KeyUp;

        // ── 过滤版查询（子类和外部调用者使用）──

        /// <summary>本帧刚按下（边沿触发）。被消费则返回 false。</summary>
        public bool GetKeyDown(Keys key)
        {
            if (Consumed?.IsKeyConsumed(key) ?? false) return false;
            return Snapshot.KeyboardCurrent.IsKeyDown(key) && Snapshot.KeyboardPrevious.IsKeyUp(key);
        }

        /// <summary>持续按住。被消费则返回 false。</summary>
        public bool GetKey(Keys key)
        {
            if (Consumed?.IsKeyConsumed(key) ?? false) return false;
            return Snapshot.KeyboardCurrent.IsKeyDown(key);
        }

        /// <summary>本帧刚释放（边沿触发）。被消费则返回 false。</summary>
        public bool GetKeyUp(Keys key)
        {
            if (Consumed?.IsKeyConsumed(key) ?? false) return false;
            return Snapshot.KeyboardCurrent.IsKeyUp(key) && Snapshot.KeyboardPrevious.IsKeyDown(key);
        }

        /// <summary>鼠标按钮本帧刚按下。被消费则返回 false。</summary>
        public bool GetMouseButtonDown(MouseButton button)
        {
            if (Consumed?.IsMouseButtonConsumed(button) ?? false) return false;
            return IsMousePressed(button, Snapshot.MouseCurrent, Snapshot.MousePrevious);
        }

        /// <summary>鼠标按钮持续按住。被消费则返回 false。</summary>
        public bool GetMouseButton(MouseButton button)
        {
            if (Consumed?.IsMouseButtonConsumed(button) ?? false) return false;
            return IsMouseHeld(button, Snapshot.MouseCurrent);
        }

        /// <summary>鼠标按钮本帧刚释放。被消费则返回 false。</summary>
        public bool GetMouseButtonUp(MouseButton button)
        {
            if (Consumed?.IsMouseButtonConsumed(button) ?? false) return false;
            return IsMouseReleased(button, Snapshot.MouseCurrent, Snapshot.MousePrevious);
        }

        /// <summary>鼠标位置（屏幕像素）。</summary>
        public Point MousePosition => Snapshot.MousePosition;

        /// <summary>鼠标位移增量。</summary>
        public Point MouseDelta
        {
            get
            {
                if (Consumed?.IsAllMouseConsumed ?? false) return Point.Zero;
                return Snapshot.MouseDelta;
            }
        }

        /// <summary>滚轮增量。</summary>
        public int ScrollWheelDelta => Snapshot.ScrollWheelDelta;

        /// <summary>
        /// 过滤版 GetAxis：如果该动作名被消费，或所有键盘输入被消费，则返回 0。
        /// 否则返回引擎 InputSystem 上下文中该动作的轴值。
        /// </summary>
        public float GetAxis(string actionName)
        {
            if (Consumed?.IsActionConsumed(actionName) ?? false) return 0f;
            if (Consumed?.IsAllKeyboardConsumed ?? false) return 0f;
            return Input.GetAxis(actionName);
        }

        /// <summary>
        /// 过滤版 GetButtonDown：动作是否本帧刚触发。被消费则返回 false。
        /// </summary>
        public bool GetButtonDown(string actionName)
        {
            if (Consumed?.IsActionConsumed(actionName) ?? false) return false;
            if (Consumed?.IsAllKeyboardConsumed ?? false) return false;
            return Input.GetButtonDown(actionName);
        }

        /// <summary>
        /// 过滤版 GetButton：动作是否持续按住。被消费则返回 false。
        /// </summary>
        public bool GetButton(string actionName)
        {
            if (Consumed?.IsActionConsumed(actionName) ?? false) return false;
            if (Consumed?.IsAllKeyboardConsumed ?? false) return false;
            return Input.GetButton(actionName);
        }

        /// <summary>
        /// 过滤版 GetButtonUp：动作是否本帧刚释放。被消费则返回 false。
        /// </summary>
        public bool GetButtonUp(string actionName)
        {
            if (Consumed?.IsActionConsumed(actionName) ?? false) return false;
            if (Consumed?.IsAllKeyboardConsumed ?? false) return false;
            return Input.GetButtonUp(actionName);
        }

        // ── 内部：由 Pipeline 每帧设置上下文 ──

        private static readonly MouseButton[] _mouseButtons =
            { MouseButton.Left, MouseButton.Right, MouseButton.Middle, MouseButton.X1, MouseButton.X2 };

        /// <summary>根据本帧快照与消费状态派发输入事件（在 OnProcessInput 之后调用）。</summary>
        private void RaiseFrameEvents()
        {
            if (MouseDown != null || MouseUp != null)
            {
                foreach (var b in _mouseButtons)
                {
                    if (GetMouseButtonDown(b))
                        MouseDown?.Invoke(this, new InputLayerMouseButtonEventArgs(b, MousePosition));
                    if (GetMouseButtonUp(b))
                        MouseUp?.Invoke(this, new InputLayerMouseButtonEventArgs(b, MousePosition));
                }
            }
            if (MouseMove != null)
            {
                Point delta = MouseDelta;
                if (delta != Point.Zero)
                    MouseMove?.Invoke(this, new InputLayerMouseMoveEventArgs(MousePosition, delta));
            }
            if (MouseWheel != null && ScrollWheelDelta != 0)
            {
                MouseWheel?.Invoke(this, new InputLayerMouseWheelEventArgs(MousePosition, ScrollWheelDelta));
            }
            if (KeyDown != null)
            {
                foreach (var k in Snapshot.KeyboardCurrent.GetPressedKeys())
                    if (GetKeyDown(k)) KeyDown?.Invoke(this, new InputLayerKeyEventArgs(k));
            }
            if (KeyUp != null)
            {
                foreach (var k in Snapshot.KeyboardPrevious.GetPressedKeys())
                    if (GetKeyUp(k)) KeyUp?.Invoke(this, new InputLayerKeyEventArgs(k));
            }
        }

        internal void SetContext(in InputSnapshot snapshot, IConsumedInput consumed, GameTime gameTime)
        {
            Snapshot = snapshot;
            Consumed = consumed;
            GameTime = gameTime;
        }

        // ── 鼠标按钮状态辅助 ──

        private static ButtonState GetButtonState(MouseButton button, MouseState state)
        {
            return button switch
            {
                MouseButton.Left => state.LeftButton,
                MouseButton.Right => state.RightButton,
                MouseButton.Middle => state.MiddleButton,
                MouseButton.X1 => state.XButton1,
                MouseButton.X2 => state.XButton2,
                _ => ButtonState.Released
            };
        }

        private static bool IsMousePressed(MouseButton button, MouseState current, MouseState previous)
        {
            return GetButtonState(button, current) == ButtonState.Pressed &&
                   GetButtonState(button, previous) == ButtonState.Released;
        }

        private static bool IsMouseHeld(MouseButton button, MouseState current)
        {
            return GetButtonState(button, current) == ButtonState.Pressed;
        }

        private static bool IsMouseReleased(MouseButton button, MouseState current, MouseState previous)
        {
            return GetButtonState(button, current) == ButtonState.Released &&
                   GetButtonState(button, previous) == ButtonState.Pressed;
        }
    }

    /// <summary>鼠标按钮按下/松开事件参数（<see cref="MouseDown"/> / <see cref="MouseUp"/>）。</summary>
    public sealed class InputLayerMouseButtonEventArgs : EventArgs
    {
        /// <summary>触发的鼠标按钮。</summary>
        public MouseButton Button { get; }

        /// <summary>触发时的屏幕坐标（像素）。</summary>
        public Point Position { get; }

        public InputLayerMouseButtonEventArgs(MouseButton button, Point position)
        {
            Button = button;
            Position = position;
        }
    }

    /// <summary>鼠标移动事件参数（<see cref="MouseMove"/>）。</summary>
    public sealed class InputLayerMouseMoveEventArgs : EventArgs
    {
        /// <summary>当前屏幕坐标（像素）。</summary>
        public Point Position { get; }

        /// <summary>本帧位移增量（屏幕像素）。</summary>
        public Point Delta { get; }

        public InputLayerMouseMoveEventArgs(Point position, Point delta)
        {
            Position = position;
            Delta = delta;
        }
    }

    /// <summary>鼠标滚轮事件参数（<see cref="MouseWheel"/>）。</summary>
    public sealed class InputLayerMouseWheelEventArgs : EventArgs
    {
        /// <summary>当前屏幕坐标（像素）。</summary>
        public Point Position { get; }

        /// <summary>滚轮增量（非屏幕位移）。</summary>
        public int Delta { get; }

        public InputLayerMouseWheelEventArgs(Point position, int delta)
        {
            Position = position;
            Delta = delta;
        }
    }

    /// <summary>键盘按键按下/松开事件参数（<see cref="KeyDown"/> / <see cref="KeyUp"/>）。</summary>
    public sealed class InputLayerKeyEventArgs : EventArgs
    {
        /// <summary>触发的按键。</summary>
        public Keys Key { get; }

        public InputLayerKeyEventArgs(Keys key)
        {
            Key = key;
        }
    }
}
