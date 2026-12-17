using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Text;

namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// 文本渲染上下文：对 SpriteBatch 的 DrawString 做封装，
    /// 接收引擎统一的 <see cref="IFont"/> 而非具体的 SpriteFont / SpriteFontBase。
    /// </summary>
    /// <remarks>
    /// 实现策略：所有重载最终都委托给 <see cref="IFont.DrawString"/>，
    /// 由适配器内部决定调用哪个 SpriteBatch.DrawString 重载
    /// （MonoGame 实例方法 vs FontStashSharp 扩展方法）。
    /// </remarks>
    public class TextRenderContext : BasicRenderContext
    {
        internal TextRenderContext(SpriteBatch spriteBatch) : base(spriteBatch) { }

        /// <summary>
        /// 当前"设计→屏幕"缩放（0 = 不做采样补偿）。由 TextRenderer 按变换矩阵设置。
        /// 补偿只改字形栅格密度与绘制缩放，不改布局/位置（见 <see cref="TextSupersample"/>）。
        /// </summary>
        public float SupersampleScale { get; set; }

        // ====== 主重载（Vector2 scale）======

        public void DrawString(IFont font, string text, Vector2 position, Color color,
            float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
        {
            // ★ 动态采样补偿：字号 × k' 的派生字体 + origin × k' + scale / k' ⇒ 位置/几何逐项不变。
            if (SupersampleScale > 0f && !string.IsNullOrEmpty(text)
                && TextSupersample.TryGetCompensated(font, SupersampleScale, out float ds, out float os) is { } big)
            {
                big.DrawString(SpriteBatch, text, position, color, rotation,
                    origin * os, scale * ds, effects, layerDepth);
                return;
            }
            font.DrawString(SpriteBatch, text, position, color, rotation, origin, scale, effects, layerDepth);
        }

        public void DrawString(IFont font, StringBuilder text, Vector2 position, Color color,
            float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
        {
            if (SupersampleScale > 0f && text != null && text.Length > 0
                && TextSupersample.TryGetCompensated(font, SupersampleScale, out float ds, out float os) is { } big)
            {
                big.DrawString(SpriteBatch, text, position, color, rotation,
                    origin * os, scale * ds, effects, layerDepth);
                return;
            }
            font.DrawString(SpriteBatch, text, position, color, rotation, origin, scale, effects, layerDepth);
        }

        // ====== 便捷重载（float scale）======

        public void DrawString(IFont font, string text, Vector2 position, Color color,
            float rotation, Vector2 origin, float scale, SpriteEffects effects, float layerDepth)
        {
            var scaleVec = new Vector2(scale, scale);
            font.DrawString(SpriteBatch, text, position, color, rotation, origin, scaleVec, effects, layerDepth);
        }

        public void DrawString(IFont font, StringBuilder text, Vector2 position, Color color,
            float rotation, Vector2 origin, float scale, SpriteEffects effects, float layerDepth)
        {
            var scaleVec = new Vector2(scale, scale);
            font.DrawString(SpriteBatch, text, position, color, rotation, origin, scaleVec, effects, layerDepth);
        }

        // ====== 最简重载（仅位置 + 颜色，其余用默认值）======

        public void DrawString(IFont font, string text, Vector2 position, Color color)
        {
            font.DrawString(SpriteBatch, text, position, color, 0f, Vector2.Zero, Vector2.One,
                SpriteEffects.None, 0f);
        }

        public void DrawString(IFont font, StringBuilder text, Vector2 position, Color color)
        {
            font.DrawString(SpriteBatch, text, position, color, 0f, Vector2.Zero, Vector2.One,
                SpriteEffects.None, 0f);
        }
    }
}
