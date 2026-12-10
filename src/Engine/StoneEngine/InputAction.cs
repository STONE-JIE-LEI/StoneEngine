using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using Vector2 = Microsoft.Xna.Framework.Vector2;

namespace StoneEngine
{
    /// <summary>
    /// 输入动作：把一个或多个物理输入（按键/轴 + 设备 + 缩放）绑定为语义化动作（如 "Jump"、"Horizontal"）。
    /// 每帧 <see cref="Update"/> 汇总各绑定状态，产出按下/按住/释放边沿、标量值（-1~1）与向量值。
    /// 由 <see cref="InputContext"/> 注册管理，引擎在 <see cref="EngineGame"/> 中预置了
    /// Horizontal / Vertical / MouseX / MouseY 四个动作。
    /// </summary>
    public class InputAction : IInputAction
    {
        protected readonly List<InputBinding> _bindings = new();
        private bool _wasPressed;

        private bool _isPressed = false;
        private bool _isHeld = false;
        private bool _isReleased = false;
        private float _value = 0f;
        private Vector2 _vector = Vector2.Zero;

        /// <summary>动作名称（在上下文中唯一）。</summary>
        public string Name { get; }

        /// <summary>本帧是否刚按下（任一绑定触发）。</summary>
        public bool IsPressed => _isPressed;

        /// <summary>本帧是否被按住（任一绑定触发）。</summary>
        public bool IsHeld => _isHeld;

        /// <summary>本帧是否刚释放（任一绑定触发）。</summary>
        public bool IsReleased => _isReleased;

        /// <summary>按下时触发（边沿，由 <see cref="Update"/> 内判定）。</summary>
        public event InputActionEventHandler Pressed;

        /// <summary>释放时触发（边沿）。</summary>
        public event InputActionEventHandler Released;

        /// <summary>构造具名动作。</summary>
        /// <param name="name">动作名称。</param>
        public InputAction(string name)
        {
            Name = name;
        }

        /// <summary>添加单键绑定（可带缩放，如方向键 → ±1 轴）。</summary>
        /// <param name="code">输入键码。</param>
        /// <param name="device">设备。</param>
        /// <param name="scale">值缩放（默认 1）。</param>
        public void AddBinding(InputCode code, IInputDevice device, float scale = 1f)
        {
            _bindings.Add(new InputBinding(code, device, scale));
        }

        /// <summary>添加双键 XY 轴绑定（如 WASD 方向：X 键为 X 轴、Y 键为 Y 轴）。</summary>
        /// <param name="codeX">X 轴键码。</param>
        /// <param name="codeY">Y 轴键码。</param>
        /// <param name="device">设备。</param>
        public void AddBinding(InputCode codeX, InputCode codeY, IInputDevice device)
        {
            _bindings.Add(new InputBinding(codeX, device, 1f, true));
            _bindings.Add(new InputBinding(codeY, device, 1f, false, true));
        }

        /// <summary>添加自定义 <see cref="InputBinding"/>。</summary>
        /// <param name="binding">绑定。</param>
        public void AddBinding(InputBinding binding)
        {
            _bindings.Add(binding);
        }

        /// <summary>每帧刷新：汇总绑定状态、计算值并触发边沿事件。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        public void Update(GameTime gameTime)
        {
            bool pressed = false;
            bool released = false;
            bool held = false;
            float rawValue = 0f;
            float xValue = 0f;
            float yValue = 0f;

            foreach (var binding in _bindings)
            {
                var device = binding.Device;
                var code = binding.Code;

                if (device.IsPressed(code)) pressed = true;
                if (device.IsReleased(code)) released = true;
                if (device.IsHeld(code)) held = true;

                if (held)
                {
                    float val = device.GetValue(code) * binding.Scale;
                    rawValue += val;
                    if (binding.IsXAxis) xValue += val;
                    if (binding.IsYAxis) yValue += val;
                }
            }

            // 更新状态字段
            _isPressed = pressed;
            _isReleased = released;
            _isHeld = held;

            // 计算标量值（钳制到 [-1,1]）
            _value = MathHelper.Clamp(rawValue, -1f, 1f);

            // 计算向量值（归一化，但保持长度不超过1）
            if (xValue != 0 || yValue != 0)
            {
                Vector2 rawVec = new Vector2(xValue, yValue);
                float len = rawVec.Length();
                _vector = len > 1f ? rawVec / len : rawVec;
            }
            else
            {
                _vector = Vector2.Zero;
            }

            // 触发事件（注意使用属性，它们现在返回正确的字段）
            if (IsPressed && !_wasPressed)
            {
                OnPressed();
            }
            if (IsReleased && _wasPressed)
            {
                OnReleased();
            }

            _wasPressed = IsHeld;
        }

        /// <summary>获取标量值（-1~1）。</summary>
        /// <returns>标量值。</returns>
        public float GetValue()
        {
            return _value;
        }

        /// <summary>获取二维向量值（方向）。</summary>
        /// <returns>方向向量。</returns>
        public Vector2 GetVector()
        {
            return _vector;
        }

        /// <summary>触发 <see cref="Pressed"/>。</summary>
        protected internal virtual void OnPressed()
        {
            Pressed?.Invoke();
        }

        /// <summary>触发 <see cref="Released"/>。</summary>
        protected internal virtual void OnReleased()
        {
            Released?.Invoke();
        }        
    }

    /// <summary>
    /// 输入绑定：键码 + 设备 + 值缩放 + 轴标记（X/Y）。
    /// </summary>
    /// <param name="Code">输入键码。</param>
    /// <param name="Device">输入设备。</param>
    /// <param name="Scale">值缩放。</param>
    /// <param name="IsXAxis">是否计入 X 轴分量。</param>
    /// <param name="IsYAxis">是否计入 Y 轴分量。</param>
    public record InputBinding(InputCode Code, IInputDevice Device, float Scale = 1.0f, bool IsXAxis = false, bool IsYAxis = false);
}
