using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;

namespace StoneEngine.GUI
{
    /// <summary>
    /// GUI 控件统一契约：定义控件必须实现的鼠标/键盘/焦点事件与每帧 <see cref="Update"/>、<see cref="Draw"/> 入口。
    /// 实际控件通常继承 <see cref="Control"/> 基类获得默认实现，而非直接实现本接口。
    /// </summary>
    public interface IControl
    {
        /// <summary>鼠标进入控件区域时触发（参数含指针设计坐标）。</summary>
        event EventHandler<MouseEventArgs> MouseHover;

        /// <summary>鼠标离开控件区域时触发（参数含指针设计坐标）。</summary>
        event EventHandler<MouseEventArgs> MouseLeave;

        /// <summary>鼠标按键按下时触发（参数含按键与指针设计坐标）。</summary>
        event EventHandler<MouseEventArgs> MouseDown;

        /// <summary>鼠标按键松开时触发（参数含按键与指针设计坐标）。</summary>
        event EventHandler<MouseEventArgs> MouseUp;

        /// <summary>鼠标在控件区域内移动时触发（参数含指针设计坐标）。</summary>
        event EventHandler<MouseEventArgs> MouseMove;

        /// <summary>键盘按键按下时触发（订阅者可置 e.Handled 消费按键）。</summary>
        event EventHandler<KeyEventArgs> KeyDown;

        /// <summary>键盘按键松开时触发（订阅者可置 e.Handled 消费按键）。</summary>
        event EventHandler<KeyEventArgs> KeyUp;

        /// <summary>字符输入（含中文输入法组合字符）时触发；e.Handled = true 后不再向父容器冒泡。</summary>
        event EventHandler<GuiTextInputEventArgs> KeyPress;

        /// <summary>控件获得焦点时触发。</summary>
        event EventHandler Enter;

        /// <summary>控件失去焦点时触发。</summary>
        event EventHandler Leave;

        /// <summary>控件被点击（按下并在同控件上松开）时触发。</summary>
        event EventHandler<ClickEventArgs> Click;

        /// <summary>控件尺寸变化时触发。</summary>
        event EventHandler Resize;

        /// <summary>控件被添加到 Desktop 时触发。</summary>
        event EventHandler GotDesktop;

        // ★ 2026-12-03：本接口不再暴露 Update / Draw。
        //   它们是控件的**生命周期驱动入口**，只能由 Desktop 的输入派发与绘制链调用；
        //   放进公开接口等于允许任意代码手动推一帧 UI（伪造输入、重复绘制、破坏焦点状态机）。
        //   子类要写逻辑请覆写 protected UpdateCore / DrawCore。
    }
}
