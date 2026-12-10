using System;
using System.Collections.Generic;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 文本输入法类型（<see cref="ITextInputControl.CurrentInputMethodType"/> 的可选扩展）。
    /// </summary>
    public enum TextInputMethod
    {
        /// <summary>未启用/未知的输入法类型。</summary>
        None = 0,

        /// <summary>输入法编辑器（IME，如中文输入法）。</summary>
        Ime = 1,

        /// <summary>纯硬件键盘（英文/数字直接输入，不经过输入法）。</summary>
        HardwareKeyboard = 2,
    }

    /// <summary>
    /// 文本输入控件契约：暴露控件当前的<b>输入状态</b>，供引擎（Desktop）按需启用/停用 IME。
    /// </summary>
    /// <remarks>
    /// 目的：游戏在玩家操作（移动/交互）时不应保持输入法挂起，以免输入字母时弹出候选词框或被迫
    /// 手动切换到英文输入法。控件在<b>进入输入状态</b>时通知引擎启用输入法，<b>退出输入状态</b>时
    /// 通知引擎停用输入法；引擎据 <see cref="IsInputting"/> 决定是否启用。
    /// </remarks>
    public interface ITextInputControl
    {
        /// <summary>
        /// （必须）是否处于文本输入状态。为 true 时应启用输入法，false 时应停用以避免候选框弹出。
        /// </summary>
        bool IsInputting { get; }

        /// <summary>（必须）进入输入状态时触发（把输入法挂载到当前窗口）。</summary>
        event EventHandler EnterInputState;

        /// <summary>（必须）退出输入状态时触发（把输入法从当前窗口卸载）。</summary>
        event EventHandler ExitInputState;

        /// <summary>（可选）当前输入法类型。默认 <see cref="TextInputMethod.None"/>。</summary>
        TextInputMethod CurrentInputMethodType => TextInputMethod.None;

        /// <summary>（可选）当前候选词列表（供需要自绘候选框的场景使用）。默认为空。</summary>
        IReadOnlyList<string> Candidates => Array.Empty<string>();
    }
}