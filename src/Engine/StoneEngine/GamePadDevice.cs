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
    /// 手柄输入设备：每帧采样 <see cref="GamePad.GetState"/>（指定玩家槽），
    /// 提供按钮按下/按住/释放与摇杆/扳机轴值查询（Y 轴已按 MonoGame 屏幕坐标取反）。
    /// </summary>
    public class GamePadDevice : IInputDevice
    {
        private GamePadState _current;
        private GamePadState _previous;
        private readonly PlayerIndex _playerIndex;

        /// <summary>设备名称（如 "GamePad One"）。</summary>
        public string Name => $"GamePad {_playerIndex}";

        /// <summary>设备描述。</summary>
        public string? Description => "Basic game controller input processing device";

        /// <summary>手柄当前是否连接。</summary>
        public bool IsConnected => _current.IsConnected;

        /// <summary>构造指定玩家槽的手柄设备。</summary>
        /// <param name="playerIndex">玩家槽（One/Two/Three/Four）。</param>
        public GamePadDevice(PlayerIndex playerIndex)
        {
            _playerIndex = playerIndex;
        }

        /// <summary>每帧采样手柄状态。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        public void Update(GameTime gameTime)
        {
            _previous = _current;
            _current = GamePad.GetState(_playerIndex);
        }

        /// <summary>指定键码本帧是否刚按下（边沿；未连接返回 false）。</summary>
        /// <param name="code">键码。</param>
        /// <returns>刚按下返回 true。</returns>
        public bool IsPressed(InputCode code)
        {
            if (!IsConnected) return false;
            var button = ConvertButton(code);
            return button.HasValue && _current.IsButtonDown(button.Value) && _previous.IsButtonUp(button.Value);
        }

        /// <summary>指定键码当前是否按住（未连接返回 false）。</summary>
        /// <param name="code">键码。</param>
        /// <returns>按住返回 true。</returns>
        public bool IsHeld(InputCode code)
        {
            if (!IsConnected) return false;
            var button = ConvertButton(code);
            return button.HasValue && _current.IsButtonDown(button.Value);
        }

        /// <summary>指定键码本帧是否刚释放（边沿；未连接返回 false）。</summary>
        /// <param name="code">键码。</param>
        /// <returns>刚释放返回 true。</returns>
        public bool IsReleased(InputCode code)
        {
            if (!IsConnected) return false;
            var button = ConvertButton(code);
            return button.HasValue && _current.IsButtonUp(button.Value) && _previous.IsButtonDown(button.Value);
        }

        /// <summary>获取轴值：摇杆（X/Y，Y 取反）、扳机（0~1）；按键返回 1/0。</summary>
        /// <param name="code">键码。</param>
        /// <returns>轴值。</returns>
        public float GetValue(InputCode code) => code switch
        {
            InputCode.LeftStickX => _current.ThumbSticks.Left.X,
            InputCode.LeftStickY => -_current.ThumbSticks.Left.Y,  // MonoGame Y轴向下
            InputCode.RightStickX => _current.ThumbSticks.Right.X,
            InputCode.RightStickY => -_current.ThumbSticks.Right.Y,
            InputCode.LeftTrigger => _current.Triggers.Left,
            InputCode.RightTrigger => _current.Triggers.Right,
            _ => IsHeld(code) ? 1f : 0f
        };

        private Buttons? ConvertButton(InputCode code) => code switch
        {
            InputCode.ButtonA => Buttons.A,
            InputCode.ButtonB => Buttons.B,
            InputCode.ButtonX => Buttons.X,
            InputCode.ButtonY => Buttons.Y,
            InputCode.LeftBumper => Buttons.LeftShoulder,
            InputCode.RightBumper => Buttons.RightShoulder,
            InputCode.DPadUp => Buttons.DPadUp,
            InputCode.DPadDown => Buttons.DPadDown,
            InputCode.DPadLeft => Buttons.DPadLeft,
            InputCode.DPadRight => Buttons.DPadRight,
            _ => null
        };
    }
}
