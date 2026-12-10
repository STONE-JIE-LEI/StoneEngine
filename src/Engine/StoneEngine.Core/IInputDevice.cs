using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Core
{
    /// <summary>
    /// 输入设备契约。抽象键盘、鼠标、手柄等物理设备，向上层提供统一的按下/按住/释放与轴值查询。
    /// 由 <see cref="IInputSystem"/> 收集并以 <see cref="InputCode"/> 统一寻址，避免上层耦合具体设备。
    /// </summary>
    public interface IInputDevice
    {
        /// <summary>设备名称（如 "Keyboard"、"Mouse"、"GamePad1"）。</summary>
        string Name { get; }

        /// <summary>设备描述（可为空）。</summary>
        string? Description { get; }

        /// <summary>设备是否已连接/可用。</summary>
        bool IsConnected { get; }

        /// <summary>每帧刷新设备原始状态。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        void Update(GameTime gameTime);

        /// <summary>指定键码本帧是否刚按下（边沿）。</summary>
        /// <param name="code">键码。</param>
        /// <returns>刚按下返回 true。</returns>
        bool IsPressed(InputCode code);

        /// <summary>指定键码当前是否被按住（电平）。</summary>
        /// <param name="code">键码。</param>
        /// <returns>按住返回 true。</returns>
        bool IsHeld(InputCode code);

        /// <summary>指定键码本帧是否刚释放（边沿）。</summary>
        /// <param name="code">键码。</param>
        /// <returns>刚释放返回 true。</returns>
        bool IsReleased(InputCode code);

        /// <summary>获取指定键码的轴值（如扳机/摇杆分量）。</summary>
        /// <param name="code">键码。</param>
        /// <returns>轴值。</returns>
        float GetValue(InputCode code);
    }

    /// <summary>统一输入键码。聚合键盘、鼠标、手柄的按键与轴，供 <see cref="IInputDevice"/> 与动作映射使用。</summary>
    public enum InputCode
    {
        // 键盘
        KeyA = 0, KeyB, KeyC, KeyD, KeyE, KeyF, KeyG, KeyH, KeyI, KeyJ, KeyK, KeyL, KeyM,
        KeyN, KeyO, KeyP, KeyQ, KeyR, KeyS, KeyT, KeyU, KeyV, KeyW, KeyX, KeyY, KeyZ,
        KeyNumLock, KeyNumPad1, KeyNumPad2, KeyNumPad3, KeyNumPad4, KeyNumPad5, KeyNumPad6, KeyNumPad7, KeyNumPad8, KeyNumPad9, KeyNumPad0,
        KeyTilde, KeyD1, KeyD2, KeyD3, KeyD4, KeyD5, KeyD6, KeyD7, KeyD8, KeyD9, KeyD0, KeyMinus, KeyPlus, KeyBack,
        KeyF1, KeyF2, KeyF3, KeyF4, KeyF5, KeyF6, KeyF7, KeyF8, KeyF9, KeyF10, KeyF11, KeyF12,
        KeySemicolon, KeyQuotes, KeyQuestion, KeyPeriod, KeyComma, KeyPipe, KeyOpenBrackets, KeyCloseBrackets,
        KeyLeft, KeyRight, KeyUp, KeyDown,
        KeySpace, KeyEnter, KeyEscape,
        KeyLeftShift, KeyLeftControl,
        KeyRightShift, KeyRightControl,
        KeyLeftAlt, KeyRightAlt,
        KeyTab, KeyCapsLock,
        KeyLeftWindows, KeyRightWindows,

        // 鼠标
        MouseLeft = 88, MouseRight, MouseMiddle,
        MouseX, MouseY, MouseWheel,
        MouseDeltaX, MouseDeltaY,

        // 手柄按钮
        ButtonA = 96, ButtonB, ButtonX, ButtonY,
        LeftBumper, RightBumper,
        DPadUp, DPadDown, DPadLeft, DPadRight,

        // 手柄轴
        LeftStickX = 106, LeftStickY,
        RightStickX, RightStickY,
        LeftTrigger, RightTrigger
    }

    /// <summary>键盘按键枚举（与 <see cref="InputCode"/> 键盘段一一对应，单独列出便于强类型键盘键位）。</summary>
    public enum KeyCode
    {
        A = 0,
        B, C, D, E, F, G, H, I, J, K, L, M,
        N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
        NumLock, NumPad1, NumPad2, NumPad3, NumPad4, NumPad5,
        NumPad6, NumPad7, NumPad8, NumPad9, NumPad0,
        Tilde, D1, D2, D3, D4, D5, D6, D7, D8, D9, D0,
        Minus, Plus, Back,
        F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
        Semicolon, Quotes, Question, Period, Comma, Pipe,
        OpenBrackets, CloseBrackets,
        Left, Right, Up, Down,
        Space, Enter, Escape,
        LeftShift, LeftControl,
        RightShift, RightControl,
        LeftAlt, RightAlt,
        Tab, CapsLock,
        LeftWindows, RightWindows
    }

    /// <summary>鼠标按键与轴枚举。</summary>
    public enum MouseCode
    {
        Left = 88,
        Right,
        Middle,
        X,
        Y,
        Wheel,
        DeltaX,
        DeltaY
    }

    /// <summary>手柄按键与轴枚举。</summary>
    public enum GamePadCode
    {
        // 按钮
        ButtonA = 96,
        ButtonB,
        ButtonX,
        ButtonY,
        LeftBumper,
        RightBumper,
        DPadUp,
        DPadDown,
        DPadLeft,
        DPadRight,

        // 轴
        LeftStickX = 106,
        LeftStickY,
        RightStickX,
        RightStickY,
        LeftTrigger,
        RightTrigger
    }
}
