using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine
{
    /// <summary>
    /// 默认输入系统实现：管理键盘/鼠标/手柄设备、输入上下文栈（栈顶为活动上下文），
    /// 每帧采样设备并刷新活动上下文；同时把上下文中动作的 Pressed/Released 转发为全局
    /// <see cref="ActionTriggered"/> 事件。由引擎启动期创建并通过 <see cref="Input.SetInput"/> 注入。
    /// </summary>
    public class InputSystem : IInputSystem
    {
        private readonly InputDeviceContainer _devices = new InputDeviceContainer();
        private readonly Stack<IInputContext> _contextStack = new Stack<IInputContext>();
        private readonly Dictionary<IInputAction, (InputActionEventHandler Pressed, InputActionEventHandler Released)> _actionHandlers = new();

        /// <summary>按动作名解析当前活动上下文中的动作。</summary>
        /// <param name="actionName">动作名称。</param>
        /// <returns>匹配动作；不存在返回 null。</returns>
        public IInputAction this[string actionName]
        {
            get
            {
                return ActiveContext?.GetAction(actionName);
            }
        }

        /// <summary>已注册设备集合（键盘/鼠标/手柄）。</summary>
        public InputDeviceContainer Devices { get { return _devices; } }

        /// <summary>当前活动（栈顶）输入上下文。</summary>
        public IInputContext ActiveContext => _contextStack.Count > 0 ? _contextStack.Peek() : null;

        /// <summary>任一动作触发（按下/释放）时引发（全局监听）。</summary>
        public event InputActionEventHandler<IInputAction> ActionTriggered;

        /// <summary>构造输入系统：注册键盘、鼠标与 1P 手柄设备。</summary>
        public InputSystem()
        {
            Devices.Add(new KeyboardDevice());
            Devices.Add(new MouseDevice());
            Devices.Add(new GamePadDevice(PlayerIndex.One)); 
        }

        /// <summary>按设备类型获取已注册设备。</summary>
        /// <typeparam name="T">设备类型。</typeparam>
        /// <returns>匹配设备；未注册返回 null。</returns>
        public T GetDevice<T>() where T : IInputDevice
        {
            return _devices.OfType<T>().FirstOrDefault();
        }

        /// <summary>弹出当前活动上下文，恢复其下一个上下文为活动。</summary>
        public void PopContext()
        {
            if (_contextStack.Count > 0)
            {
                var context = _contextStack.Pop();
                context.Registered -= ActiveContext_Registered;
                context.Unregistered -= Context_Unregistered;
                context.Active = false;              
                if (ActiveContext != null)
                {
                    ActiveContext.Active = true;
                }
            }
        }

        /// <summary>压入上下文成为新的活动上下文（原活动上下文置非活动）。</summary>
        /// <param name="context">要激活的上下文。</param>
        public void PushContext(IInputContext context)
        {
            if (ActiveContext != null)
            {
                ActiveContext.Active = false;               
            }
            _contextStack.Push(context);
            context.Registered += ActiveContext_Registered;
            context.Unregistered += Context_Unregistered;
            context.Active = true;  
        }

        /// <summary>
        /// 窗口输入焦点提供者（宿主注入，如 <c>EngineGame.IsInputFocused</c>）；
        /// 为 null 时视为「始终有焦点」（保持旧行为）。
        /// </summary>
        public Func<bool>? InputFocusProvider { get; set; }

        /// <summary>每帧采样全部设备并刷新活动上下文（焦点门控设备在失焦时按键类量置零）。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        public void Update(GameTime gameTime)
        {
            bool focused = InputFocusProvider?.Invoke() ?? true;
            foreach(var device in _devices)
            {
                if (device is IFocusGatedInputDevice gated)
                    gated.Update(gameTime, focused);
                else
                    device?.Update(gameTime);
            }
            var inputContext = ActiveContext;
            inputContext?.Update(gameTime);
        }

        /// <summary>触发 <see cref="ActionTriggered"/>。</summary>
        protected internal virtual void OnActionTriggered(object sender, IInputAction inputAction)
        {
            ActionTriggered?.Invoke(sender, inputAction);
        }

        private void ActiveContext_Registered(object sender, InputContextEventArgs e)
        {
            InputActionEventHandler pressedHandler = () => OnActionTriggered(sender, e.Action);
            InputActionEventHandler releasedHandler = () => OnActionTriggered(sender, e.Action);

            e.Action.Pressed += pressedHandler;
            e.Action.Released += releasedHandler;

            _actionHandlers[e.Action] = (pressedHandler, releasedHandler);
        }

        private void Context_Unregistered(object sender, InputContextEventArgs e)
        {
            if (_actionHandlers.TryGetValue(e.Action, out var handlers))
            {
                e.Action.Pressed -= handlers.Pressed;
                e.Action.Released -= handlers.Released;
                _actionHandlers.Remove(e.Action);
            }
        }
    }
}
