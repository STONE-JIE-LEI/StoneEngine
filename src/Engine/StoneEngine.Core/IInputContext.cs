using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Core
{
    /// <summary>输入上下文状态变化事件的委托。</summary>
    public delegate void InputContextEventHandler(object sender, InputContextEventArgs e);

    /// <summary>
    /// 输入上下文契约。一组语义相关输入动作的集合（如「游戏内」「菜单内」各一个上下文），
    /// 在 <see cref="IInputSystem"/> 中以栈形式管理，只有栈顶（活动）上下文响应输入。
    /// </summary>
    public interface IInputContext
    {
        /// <summary>上下文名称（用于调试与按名查找）。</summary>
        string Name { get; }

        /// <summary>当前是否处于活动（栈顶）状态。非活动上下文不刷新动作、不触发事件。</summary>
        bool Active { get; set; }

        /// <summary>有动作注册到该上下文时触发。</summary>
        event InputContextEventHandler Registered;

        /// <summary>有动作从上下文注销时触发。</summary>
        event InputContextEventHandler Unregistered;

        /// <summary>
        /// 每帧刷新上下文内所有动作的状态。仅当 <see cref="Active"/> 为真时实际更新。
        /// </summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        void Update(GameTime gameTime);

        /// <summary>按动作名称获取已注册的动作。</summary>
        /// <param name="actionName">动作名称。</param>
        /// <returns>匹配的动作；不存在时返回 null。</returns>
        IInputAction GetAction(string actionName);

        /// <summary>注册一个输入动作到该上下文。</summary>
        /// <param name="action">要注册的动作。</param>
        void Register(IInputAction action);

        /// <summary>从上下文注销指定动作。</summary>
        /// <param name="action">要注销的动作。</param>
        /// <returns>成功注销返回 true；未找到返回 false。</returns>
        bool Unregister(IInputAction action);
    }

    /// <summary>输入上下文注册/注销事件参数，携带发生变化的动作。</summary>
    public class InputContextEventArgs : EventArgs
    {
        /// <summary>发生注册或注销的输入动作。</summary>
        public IInputAction Action { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="action">相关输入动作。</param>
        public InputContextEventArgs(IInputAction action)
        {
            Action = action;
        }
    }
}
