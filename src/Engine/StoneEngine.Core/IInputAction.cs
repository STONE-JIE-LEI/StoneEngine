using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Core
{
    /// <summary>输入动作「按下」事件的委托（无载荷）。</summary>
    public delegate void InputActionEventHandler();

    /// <summary>输入动作事件的泛型委托（携带事件参数 <typeparamref name="TEventArgs"/>）。</summary>
    public delegate void InputActionEventHandler<TEventArgs>(object sender, TEventArgs e);

    /// <summary>输入动作事件的泛型委托（携带发送者与事件参数）。</summary>
    public delegate void InputActionEventHandler<TSender, TEventArgs>(TSender sender, TEventArgs e);

    /// <summary>
    /// 输入动作契约。把一个或多个物理按键/轴映射为语义化的「动作」（如 Jump、MoveX），
    /// 供游戏逻辑以与设备无关的方式查询状态，而不必关心具体键位。
    /// 由 <see cref="IInputContext"/> 注册与管理，并在每帧 <see cref="Update"/> 中刷新状态。
    /// </summary>
    public interface IInputAction
    {
        /// <summary>动作名称（在所属上下文中唯一，用于按名解析）。</summary>
        string Name { get; }

        /// <summary>本帧是否刚按下（边沿触发）。</summary>
        bool IsPressed { get; }

        /// <summary>当前是否处于按住状态（电平触发）。</summary>
        bool IsHeld { get; }

        /// <summary>本帧是否刚释放（边沿触发）。</summary>
        bool IsReleased { get; }

        /// <summary>获取动作的标量值（如扳机键 0~1、或按键的 1/-1）。</summary>
        /// <returns>归一化标量值。</returns>
        float GetValue();

        /// <summary>获取动作的二维向量值（如左摇杆方向）。</summary>
        /// <returns>方向向量（未绑定时通常为 <see cref="Vector2.Zero"/>）。</returns>
        Vector2 GetVector();

        /// <summary>
        /// 每帧刷新动作状态。由输入上下文在采样设备输入后调用。
        /// </summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        void Update(GameTime gameTime);

        /// <summary>动作「按下」时触发（边沿）。</summary>
        event InputActionEventHandler Pressed;

        /// <summary>动作「释放」时触发（边沿）。</summary>
        event InputActionEventHandler Released;
    }
}
