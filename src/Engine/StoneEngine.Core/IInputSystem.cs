using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 输入系统契约。管理所有输入设备与输入上下文栈，向上层游戏逻辑提供
    /// 「与设备无关」的动作查询入口。系统级 GameComponent，每帧采样设备并刷新栈顶活动上下文。
    /// </summary>
    public interface IInputSystem
    {
        /// <summary>已注册的输入设备集合。</summary>
        InputDeviceContainer Devices { get; }

        /// <summary>按设备类型获取已注册的设备。</summary>
        /// <typeparam name="T">设备接口类型（如 <c>IKeyboardDevice</c>）。</typeparam>
        /// <returns>匹配设备；未注册返回 null。</returns>
        T GetDevice<T>() where T : IInputDevice;

        /// <summary>当前处于活动（栈顶）的输入上下文。</summary>
        IInputContext ActiveContext { get; }

        /// <summary>按动作名称直接解析当前活动上下文中的动作。</summary>
        /// <param name="actionName">动作名称。</param>
        /// <returns>匹配的动作；不存在返回 null。</returns>
        IInputAction this[string actionName] { get; }

        /// <summary>任一动作被触发时引发（供全局监听/统计使用）。</summary>
        event InputActionEventHandler<IInputAction> ActionTriggered;

        /// <summary>每帧采样设备并刷新活动上下文。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        void Update(GameTime gameTime);

        /// <summary>将上下文压入活动栈顶，使其成为新的活动上下文。</summary>
        /// <param name="context">要激活的上下文。</param>
        void PushContext(IInputContext context);

        /// <summary>弹出当前栈顶活动上下文，恢复其下一个上下文为活动。</summary>
        void PopContext();
    }
}
