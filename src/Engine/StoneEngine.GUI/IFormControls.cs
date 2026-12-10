using System;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 窗体类控件契约：在 <see cref="IControl"/> 基础上增加显示/隐藏与对话框模式的生命周期事件。
    /// 由 GameForm 等顶层窗体控件实现。
    /// </summary>
    public interface IFormControls : IControl
    {
        /// <summary>窗体开始隐藏时触发。</summary>
        event EventHandler Hiding;

        /// <summary>对话框模式窗体开始隐藏时触发。</summary>
        event EventHandler DialogHiding;

        /// <summary>窗体开始显示时触发。</summary>
        event EventHandler Showing;

        /// <summary>对话框模式窗体开始显示时触发。</summary>
        event EventHandler DialogShowing;

        /// <summary>显示窗体（非模态）。</summary>
        void Show();

        /// <summary>以对话框（模态）方式显示窗体，阻塞父窗体交互。</summary>
        void ShowDialog();

        /// <summary>隐藏窗体。</summary>
        void Hide();
    }
}
