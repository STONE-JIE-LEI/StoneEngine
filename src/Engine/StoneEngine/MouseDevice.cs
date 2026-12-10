using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine
{
    /// <summary>
    /// 鼠标输入设备：每帧采样 <see cref="Mouse.GetState"/>，提供位置/位移增量/滚轮值、
    /// 按键按下/按住/释放查询，以及 <see cref="SetPosition"/> 光标定位。
    /// </summary>
    public class MouseDevice : IInputDevice, IFocusGatedInputDevice
    {
        private MouseState _currentState;
        private MouseState _previousState;

        private Point _position;

        /// <summary>设备名称（"Mouse"）。</summary>
        public string Name => "Mouse";

        /// <summary>设备描述。</summary>
        public string? Description => "Basic mouse input processing device";

        /// <summary>鼠标始终连接。</summary>
        public bool IsConnected => true;

        /// <summary>当前鼠标位置（屏幕像素）。</summary>
        public Point Position => _position;

        /// <summary>鼠标位移增量（本帧 - 上一帧）。</summary>
        public Point Delta => _currentState.Position - _previousState.Position;

        /// <summary>当前帧的原始鼠标状态（供 UI 等需要完整 MouseState 的模块读取）。</summary>
        public MouseState CurrentState => _currentState;

        /// <summary>上一帧的原始鼠标状态。</summary>
        public MouseState PreviousState => _previousState;

        /// <summary>把系统光标移动到指定屏幕位置。</summary>
        /// <param name="position">目标位置。</param>
        public void SetPosition(Point position)
        {
            Mouse.SetPosition(position.X, position.Y);
            _position = position;
        }

        /// <summary>把系统光标移动到指定屏幕位置。</summary>
        /// <param name="x">X。</param>
        /// <param name="y">Y。</param>
        public void SetPosition(int x, int y)
        {
            Mouse.SetPosition(x, y);
            _position = new Point(x, y);
        }

        /// <summary>获取鼠标轴值：位置（X/Y）、位移增量（DeltaX/DeltaY）、滚轮增量；按键返回 1/0。</summary>
        /// <param name="code">键码。</param>
        /// <returns>轴值。</returns>
        public float GetValue(InputCode code)
        {
            return code switch
            {
                InputCode.MouseX => _position.X,
                InputCode.MouseY => _position.Y,
                InputCode.MouseDeltaX => Delta.X,      // 返回 X 轴增量（像素）
                InputCode.MouseDeltaY => Delta.Y,      // 返回 Y 轴增量（像素）
                InputCode.MouseWheel => _currentState.ScrollWheelValue - _previousState.ScrollWheelValue,
                _ => IsHeld(code) ? 1f : 0f
            };
        }

        /// <summary>指定鼠标键当前是否按住。</summary>
        /// <param name="code">键码。</param>
        /// <returns>按住返回 true。</returns>
        public bool IsHeld(InputCode code)
        {
            return code switch
            {
                InputCode.MouseLeft => _currentState.LeftButton == ButtonState.Pressed,
                InputCode.MouseRight => _currentState.RightButton == ButtonState.Pressed,
                InputCode.MouseMiddle => _currentState.MiddleButton == ButtonState.Pressed,
                _ => false
            };
        }

        /// <summary>指定鼠标键本帧是否刚按下（边沿）。</summary>
        /// <param name="code">键码。</param>
        /// <returns>刚按下返回 true。</returns>
        public bool IsPressed(InputCode code)
        {
            return code switch
            {
                InputCode.MouseLeft => 
                _currentState.LeftButton == ButtonState.Pressed && 
                _previousState.LeftButton == ButtonState.Released,

                InputCode.MouseMiddle => 
                _currentState.MiddleButton == ButtonState.Pressed &&
                _previousState.MiddleButton == ButtonState.Released,

                InputCode.MouseRight => 
                _currentState.RightButton == ButtonState.Pressed &&
                _previousState.RightButton != ButtonState.Released,

                _ => false
            };
        }

        /// <summary>指定鼠标键本帧是否刚释放（边沿）。</summary>
        /// <param name="code">键码。</param>
        /// <returns>刚释放返回 true。</returns>
        public bool IsReleased(InputCode code)
        {
            return code switch
            {
                InputCode.MouseLeft =>                
                _currentState.LeftButton == ButtonState.Released &&
                _previousState.LeftButton == ButtonState.Pressed,

                InputCode.MouseMiddle => 
                _currentState.MiddleButton == ButtonState.Released &&
                _previousState.MiddleButton == ButtonState.Pressed,

                InputCode.MouseRight => 
                _currentState.RightButton == ButtonState.Released &&
                _previousState.RightButton != ButtonState.Pressed,
                _ => false
            };
        }

        /// <summary>每帧采样鼠标状态并更新位置（放行焦点：等价于 <see cref="Update(GameTime, bool)"/> 传 true）。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        public void Update(GameTime gameTime) => Update(gameTime, true);

        /// <summary>
        /// 带焦点状态的采样：<b>仍采样</b>（保持 prev 滚动语义），但窗口失焦 / 被遮挡时
        /// 把按钮与滚轮置零上报（位置保留）——消除输入穿透并避免粘键。
        /// </summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        /// <param name="inputFocused">窗口是否为输入焦点（前台 + 鼠标悬停本窗口）。</param>
        public void Update(GameTime gameTime, bool inputFocused)
        {
            // ★ 顺序不可换：先滚 prev 再采样 ⇒ 失效期间 prev 恒为置零态、无边沿残留
            _previousState = _currentState;
            _currentState = Mouse.GetState();
            if (!inputFocused)
                _currentState = InputNeutralizer.Neutralize(_currentState);
            _position = _currentState.Position;
        }
    }
}
