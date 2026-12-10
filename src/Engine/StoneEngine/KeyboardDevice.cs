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
    /// 键盘输入设备：每帧采样 <see cref="Keyboard.GetState"/>，提供 <see cref="InputCode"/>
    /// 统一寻址的按下/按住/释放与轴值查询，并暴露原始 <see cref="CurrentState"/> 供 UI 等使用。
    /// </summary>
    public class KeyboardDevice : IInputDevice, IFocusGatedInputDevice
    {
        private KeyboardState _currentState;
        private KeyboardState _previousState;

        /// <summary>设备名称（"Keyboard"）。</summary>
        public string Name => "Keyboard";

        /// <summary>设备描述。</summary>
        public string? Description => "Basic keyboard input processing equipment";

        /// <summary>键盘始终连接。</summary>
        public bool IsConnected => true;

        /// <summary>当前帧的原始键盘状态（供 UI 等需要完整 KeyboardState 的模块读取）。</summary>
        public KeyboardState CurrentState => _currentState;

        /// <summary>上一帧的原始键盘状态。</summary>
        public KeyboardState PreviousState => _previousState;

        /// <summary>指定键本帧是否刚按下（边沿）。</summary>
        /// <param name="code">键码。</param>
        /// <returns>刚按下返回 true。</returns>
        public bool IsPressed(InputCode code)
        {
            var key = ConvertToKey(code);
            return _currentState.IsKeyDown(key) && _previousState.IsKeyUp(key);
        }

        /// <summary>指定键当前是否被按住。</summary>
        /// <param name="code">键码。</param>
        /// <returns>按住返回 true。</returns>
        public bool IsHeld(InputCode code)
        {
            var key = ConvertToKey(code);
            return _currentState.IsKeyDown(key);
        }

        /// <summary>指定键本帧是否刚释放（边沿）。</summary>
        /// <param name="code">键码。</param>
        /// <returns>刚释放返回 true。</returns>
        public bool IsReleased(InputCode code)
        {
            var key = ConvertToKey(code);
            return _currentState.IsKeyUp(key) && _previousState.IsKeyDown(key);
        }

        /// <summary>按键轴值：按住为 1，否则 0。</summary>
        /// <param name="code">键码。</param>
        /// <returns>1 或 0。</returns>
        public float GetValue(InputCode code) => IsHeld(code) ? 1f : 0f;

        /// <summary>每帧采样键盘状态（放行焦点：等价于 <see cref="Update(GameTime, bool)"/> 传 true）。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        public void Update(GameTime gameTime) => Update(gameTime, true);

        /// <summary>
        /// 带焦点状态的采样：窗口失焦 / 被遮挡时全部按键视为抬起
        /// （防"按住键切窗口"后粘键；<c>_previousState</c> 先滚再采样保证无边沿残留）。
        /// </summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        /// <param name="inputFocused">窗口是否为输入焦点。</param>
        public void Update(GameTime gameTime, bool inputFocused)
        {
            _previousState = _currentState;
            _currentState = Keyboard.GetState();
            if (!inputFocused)
                _currentState = InputNeutralizer.Neutralize(_currentState);
        }

        private Keys ConvertToKey(InputCode code) => code switch
        {
            InputCode.KeyF1 => Keys.F1,
            InputCode.KeyF2 => Keys.F2,
            InputCode.KeyF3 => Keys.F3,
            InputCode.KeyF4 => Keys.F4,
            InputCode.KeyF5 => Keys.F5,
            InputCode.KeyF6 => Keys.F6,
            InputCode.KeyF7 => Keys.F7,
            InputCode.KeyF8 => Keys.F8,
            InputCode.KeyF9 => Keys.F9,
            InputCode.KeyF10 => Keys.F10,
            InputCode.KeyF11 => Keys.F11,
            InputCode.KeyF12 => Keys.F12,
            InputCode.KeyA => Keys.A,
            InputCode.KeyB => Keys.B,
            InputCode.KeyC => Keys.C,
            InputCode.KeyD => Keys.D,
            InputCode.KeyE => Keys.E,
            InputCode.KeyF => Keys.F,
            InputCode.KeyG => Keys.G,
            InputCode.KeyH => Keys.H,
            InputCode.KeyI => Keys.I,
            InputCode.KeyJ => Keys.J,
            InputCode.KeyK => Keys.K,
            InputCode.KeyL => Keys.L,
            InputCode.KeyM => Keys.M,
            InputCode.KeyN => Keys.N,
            InputCode.KeyO => Keys.O,
            InputCode.KeyP => Keys.P,
            InputCode.KeyQ => Keys.Q,
            InputCode.KeyR => Keys.R,
            InputCode.KeyS => Keys.S,
            InputCode.KeyT => Keys.T,
            InputCode.KeyU => Keys.U,
            InputCode.KeyV => Keys.V,
            InputCode.KeyW => Keys.W,
            InputCode.KeyX => Keys.X,
            InputCode.KeyY => Keys.Y,
            InputCode.KeyZ => Keys.Z,
            InputCode.KeyTilde => Keys.OemTilde,
            InputCode.KeyD0 => Keys.D0,
            InputCode.KeyD1 => Keys.D1,
            InputCode.KeyD2 => Keys.D2,
            InputCode.KeyD3 => Keys.D3,
            InputCode.KeyD4 => Keys.D4,
            InputCode.KeyD5 => Keys.D5,
            InputCode.KeyD6 => Keys.D6,
            InputCode.KeyD7 => Keys.D7,
            InputCode.KeyD8 => Keys.D8,
            InputCode.KeyD9 => Keys.D9,
            InputCode.KeyNumLock => Keys.NumLock,
            InputCode.KeyNumPad0 => Keys.NumPad0,
            InputCode.KeyNumPad1 => Keys.NumPad1,
            InputCode.KeyNumPad2 => Keys.NumPad2,
            InputCode.KeyNumPad3 => Keys.NumPad3,
            InputCode.KeyNumPad4 => Keys.NumPad4,
            InputCode.KeyNumPad5 => Keys.NumPad5,
            InputCode.KeyNumPad6 => Keys.NumPad6,
            InputCode.KeyNumPad7 => Keys.NumPad7,
            InputCode.KeyNumPad8 => Keys.NumPad8,
            InputCode.KeyNumPad9 => Keys.NumPad9,
            InputCode.KeySemicolon => Keys.OemSemicolon,
            InputCode.KeyQuotes => Keys.OemQuotes,
            InputCode.KeyQuestion => Keys.OemQuestion,
            InputCode.KeyPeriod => Keys.OemPeriod,
            InputCode.KeyComma => Keys.OemComma,
            InputCode.KeyPipe => Keys.OemPipe,
            InputCode.KeyOpenBrackets => Keys.OemOpenBrackets,
            InputCode.KeyCloseBrackets => Keys.OemCloseBrackets,
            InputCode.KeyLeft => Keys.Left,
            InputCode.KeyRight => Keys.Right,
            InputCode.KeyUp => Keys.Up,
            InputCode.KeyDown => Keys.Down,
            InputCode.KeySpace => Keys.Space,
            InputCode.KeyEnter => Keys.Enter,
            InputCode.KeyEscape => Keys.Escape,
            InputCode.KeyLeftShift => Keys.LeftShift,
            InputCode.KeyRightShift => Keys.RightShift,
            InputCode.KeyLeftAlt => Keys.LeftAlt,
            InputCode.KeyRightAlt => Keys.RightAlt,
            InputCode.KeyLeftControl => Keys.LeftControl,
            InputCode.KeyRightControl => Keys.RightControl,
            InputCode.KeyTab => Keys.Tab,
            InputCode.KeyCapsLock => Keys.CapsLock,
            InputCode.KeyLeftWindows => Keys.LeftWindows,
            InputCode.KeyRightWindows => Keys.RightWindows,
            _ => Keys.None
        };
    }
}
