using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Text;

namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// 适配 MonoGame Content Pipeline 编译的 <see cref="Microsoft.Xna.Framework.Graphics.SpriteFont"/>。
    /// 适用于：通过 .spritefont → .xnb 编译流程加载的传统 MonoGame 字体。
    /// </summary>
    /// <remarks>
    /// 使用 <see cref="EngineGame.LoadSpriteFont"/>（Content Pipeline）后，
    /// 返回的即为本适配器实例，可直接赋值给 <see cref="Text.Font"/>。
    /// </remarks>
    public sealed class MonoGameSpriteFont : IFont
    {
        private readonly SpriteFont _inner;
        private float _requestedSize;

        /// <summary>被包装的 MonoGame SpriteFont 实例（不为 null）。</summary>
        public SpriteFont InnerFont => _inner;

        /// <summary>
        /// 字体重载工厂（默认 null）。MonoGame 编译字体尺寸固定不可变；若显式设置本属性，
        /// <see cref="FontSize"/> 改变时可经工厂取得不同字号的字体。默认不触发 <see cref="FontChanged"/>。
        /// </summary>
        public Func<FontRequest, IFont> FontFactory { get; set; }

        /// <summary>
        /// 记录的请求渲染字号（像素）。MonoGame 编译字体尺寸不可变，写操作不会真正改变字形尺寸，
        /// 仅缓存请求值供布局/外部逻辑参考。
        /// </summary>
        public float FontSize
        {
            get => _requestedSize;
            set => _requestedSize = value;
        }

        /// <summary>MonoGame 编译字体不可变，重载事件默认不触发。</summary>
        public event Action FontChanged;

        /// <summary>标准行高：MonoGame SpriteFont.LineSpacing。</summary>
        public float LineSpacing => _inner.LineSpacing;

        /// <summary>度量恒定（.spritefont 编译后不可变），恒返回 0。</summary>
        public int FontMetricsVersion => 0;

        public MonoGameSpriteFont(SpriteFont spriteFont)
        {
            _inner = spriteFont ?? throw new ArgumentNullException(nameof(spriteFont));
        }

        public Vector2 MeasureString(string text) => _inner.MeasureString(text);

        public Vector2 MeasureString(StringBuilder text) => _inner.MeasureString(text);

        public void DrawString(SpriteBatch spriteBatch, string text, Vector2 position, Color color,
            float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
        {
            spriteBatch.DrawString(_inner, text, position, color, rotation, origin, scale, effects, layerDepth);
        }

        public void DrawString(SpriteBatch spriteBatch, StringBuilder text, Vector2 position, Color color,
            float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
        {
            spriteBatch.DrawString(_inner, text, position, color, rotation, origin, scale, effects, layerDepth);
        }

        /// <summary>隐式包装：可以直接把 SpriteFont 赋给 IStoneEngineFont 字段。</summary>
        public static implicit operator MonoGameSpriteFont(SpriteFont font)
            => font == null ? null : new MonoGameSpriteFont(font);
    }
}
