using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Sprites;
using System;

namespace StoneEngine.Rendering.Text
{
    /// <summary>文本渲染对象在提交渲染调用前触发的事件委托。</summary>
    public delegate void TextRenderableEventHandler(object sender, TextRenderableEventArgs e);

    /// <summary>
    /// 文本可渲染对象接口。由 <see cref="TextRenderer"/> 消费，
    /// 设计上与 <see cref="Sprites.ISpriteRenderable"/> 平行：
    /// 文本对象只暴露 Font/Value/对齐/变换等只读字段给渲染器，
    /// 具体如何绘制（DrawString 参数）由组件自己在 SubmitRenderCall 内决定。
    /// </summary>
    public interface ITextRenderable : IRenderable<IRenderer>, ITransform2DRenderable
    {
        /// <summary>
        /// 当前使用的字体抽象（由外部注入，渲染器只读）。
        /// 可以是 <see cref="MonoGameSpriteFont"/>（Content Pipeline 加载）
        /// 或 <see cref="FontStashSharpFont"/>（运行时 TTF 加载）。
        /// </summary>
        IFont Font { get; }

        /// <summary>要渲染的文本内容。命名为 Value 以避免与封闭类型 Text 同名（C# 不允许）。</summary>
        string Value { get; set; }

        /// <summary>文字颜色 tint（会与 Opacity 相乘）。</summary>
        Color Color { get; set; }

        /// <summary>不透明度 [0,1]。</summary>
        float Opacity { get; set; }

        /// <summary>
        /// 锚点（0~1，相对于 MeasureString 的尺寸）。与对齐枚举联动：
        /// 设置 <see cref="HorizontalAlignment"/> / <see cref="VerticalAlignment"/> 会更新 Pivot，
        /// 反之亦然。需要非预设值（如 0.25）时直接设置 Pivot 即可。
        /// </summary>
        Vector2 Pivot { get; set; }

        TextHorizontalAlignment HorizontalAlignment { get; set; }

        TextVerticalAlignment VerticalAlignment { get; set; }

        SpriteEffects SpriteEffects { get; set; }

        TextRenderConfiguration RenderConfiguration { get; set; }

        /// <summary>
        /// 用户自定义材质/着色器（可选）。设置后 TextRenderer 走"内置 + 自定义"叠加渲染：
        /// 第一遍由自定义着色器渲染文本，第二遍仍由引擎内置文本基础着色器合成，
        /// 用户着色器决定文本基础外观，但无法覆盖内置基础渲染（1 + 1 叠加）。
        /// </summary>
        Tex2DMaterial Material { get; }

        /// <summary>
        /// 文本基础特效配置（描边/阴影/发光），由引擎内置文本基础着色器消费。
        /// 永远生效（不可通过自定义着色器移除）；全关时走默认渲染管线。
        /// </summary>
        TextEffects Effects { get; }

        /// <summary>渲染提交前事件：外部可在每次 Draw 前修改文本状态（如打字机效果）。</summary>
        event TextRenderableEventHandler BeforeSubmitRenderCalled;

        /// <summary>
        /// 渲染器在 Begin 之后、SubmitRenderCall 之前调用。
        /// 组件可在此处刷新依赖状态（如缓存 MeasureString 结果）。
        /// </summary>
        void BeforeSubmitRenderCall(TextRenderConfiguration configuration);

        /// <summary>
        /// 提交实际绘制调用。渲染器已 Begin 完 SpriteBatch，组件直接调用
        /// <see cref="TextRenderContext.DrawString"/>。
        /// </summary>
        void SubmitRenderCall(TextRenderContext context, GameTime gameTime);

        /// <summary>获取当前 Font+Value 的 MeasureString 结果（无字体或空文本返回 Zero）。</summary>
        Vector2 GetMeasuredSize();
    }

    /// <summary>BeforeSubmitRenderCalled 事件参数。</summary>
    public class TextRenderableEventArgs : EventArgs
    {
        public TextRenderConfiguration Configuration { get; }

        public TextRenderableEventArgs(TextRenderConfiguration configuration)
        {
            Configuration = configuration;
        }
    }
}
