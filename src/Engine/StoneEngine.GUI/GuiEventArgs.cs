using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System;

namespace StoneEngine.GUI
{
    /// <summary>GUI 鼠标按键。</summary>
    public enum GuiMouseButton
    {
        /// <summary>无按键（用于MouseMove/MouseHover/MouseLeave 等与具体按键无关的派发）。</summary>
        None = 0,
        /// <summary>鼠标左键。</summary>
        Left,
        /// <summary>鼠标右键。</summary>
        Right,
        /// <summary>鼠标中键。</summary>
        Middle
    }

    /// <summary>
    /// GUI 事件参数基类：提供 <see cref="Handled"/> 可取消标记。
    /// 事件订阅者或派生类（覆写 OnXxx）把 <see cref="Handled"/> 置 true 后：
    /// <list type="bullet">
    /// <item><see cref="Control.OnKeyPress"/> 不再向父容器冒泡；</item>
    /// <item>Desktop 集中派发的鼠标/键盘链路中，后续依赖该事件的默认行为（如 Click 判定）可据此跳过。</item>
    /// </list>
    /// </summary>
    public abstract class GuiEventArgs : EventArgs
    {
        /// <summary>
        /// 是否已处理。置 true 表示该事件已被消费，
        /// 后续的默认行为（冒泡/点击判定等）将被跳过。
        /// </summary>
        public bool Handled { get; set; }
    }

    /// <summary>
    /// 鼠标事件参数：携带按键与设计坐标系的指针位置。
    /// 用于 <see cref="Control.MouseDown/MouseUp/MouseMove/MouseHover/MouseLeave"/> 事件。
    /// </summary>
    public class MouseEventArgs : GuiEventArgs
    {
        /// <summary>触发事件的按键（MouseMove/Hover/Leave 等无按键语义的派发为 None）。</summary>
        public GuiMouseButton Button { get; }

        /// <summary>触发事件时的指针位置（设计坐标系，绝对坐标）。</summary>
        public Point Position { get; }

        /// <summary>创建鼠标事件参数。</summary>
        /// <param name="button">触发按键。</param>
        /// <param name="position">指针位置（设计坐标）。</param>
        public MouseEventArgs(GuiMouseButton button, Point position)
        {
            Button = button;
            Position = position;
        }

        /// <summary>创建无按键语义的鼠标事件参数（Move/Hover/Leave 派发用）。</summary>
        /// <param name="position">指针位置（设计坐标）。</param>
        public MouseEventArgs(Point position) : this(GuiMouseButton.None, position)
        {
        }
    }

    /// <summary>
    /// 点击事件参数：按下并在同控件上松开后派发给 <see cref="Control.Click"/> 事件。
    /// </summary>
    public class ClickEventArgs : MouseEventArgs
    {
        /// <summary>创建点击事件参数。</summary>
        /// <param name="button">触发按键。</param>
        /// <param name="position">松开时的指针位置（设计坐标）。</param>
        public ClickEventArgs(GuiMouseButton button, Point position) : base(button, position)
        {
        }
    }

    /// <summary>
    /// 字符输入事件参数：承载本次输入的字符与关联按键（IME 组合字符的按键为 None）。
    /// 替代 MonoGame 内置的 TextInputEventArgs（其无 Handled 能力），
    /// 用于 <see cref="Control.KeyPress"/> 事件。
    /// </summary>
    public class GuiTextInputEventArgs : GuiEventArgs
    {
        /// <summary>输入的字符（含中文输入法组合结果字符）。</summary>
        public char Character { get; }

        /// <summary>关联的物理按键（IME 组合字符无对应物理键时为 <see cref="Keys.None"/>）。</summary>
        public Keys Key { get; }

        /// <summary>创建字符输入事件参数。</summary>
        /// <param name="character">输入字符。</param>
        /// <param name="key">关联按键。</param>
        public GuiTextInputEventArgs(char character, Keys key)
        {
            Character = character;
            Key = key;
        }
    }

    /// <summary>
    /// 键盘按键事件参数：用于 <see cref="Control.KeyDown/KeyUp"/> 事件。
    /// 订阅者可置 <see cref="GuiEventArgs.Handled"/> 为 true 声明消费该按键。
    /// </summary>
    public class KeyEventArgs : GuiEventArgs
    {
        /// <summary>触发事件的按键。</summary>
        public Keys TKey { get; }

        /// <summary>创建键盘事件参数。</summary>
        /// <param name="key">按键。</param>
        public KeyEventArgs(Keys key)
        {
            TKey = key;
        }
    }
}
