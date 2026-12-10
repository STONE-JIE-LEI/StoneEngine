using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Text;
using System;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 文本控件契约：在 <see cref="IControl"/> 基础上提供 <see cref="Font"/> 与 <see cref="Text"/>。
    /// 由 Label、Button、InputBox、TextArea 等文本类控件实现。
    /// </summary>
    public interface ITextControl : IControl
    {
        /// <summary>
        /// 文本控件使用的字体。使用引擎统一的 <see cref="IFont"/> 抽象，
        /// 支持 <see cref="MonoGameSpriteFont"/>（Content Pipeline）和
        /// <see cref="FontStashSharpFont"/>（运行时 TTF，支持中文字符）。
        /// </summary>
        IFont Font { get; set; }

        /// <summary>控件显示的文本内容。</summary>
        string Text { get; set; }
    }
}
