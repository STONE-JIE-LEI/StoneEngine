using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Text;

namespace StoneEngine.GUI
{
    /// <summary>
    /// SpriteBatch 的 IFont 扩展方法：让 UI 控件可以用 IFont 直接调用 DrawString，
    /// 无需关心底层是 SpriteFont 还是 FontStashSharp。
    /// </summary>
    internal static class SpriteBatchUIExtensions
    {
        /// <summary>等效于 SpriteBatch.DrawString(SpriteFont, string, Vector2, Color)。</summary>
        public static void DrawString(this SpriteBatch spriteBatch, IFont font, string text, Vector2 position, Color color)
        {
            font.DrawString(spriteBatch, text, position, color, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, 0f);
        }
    }
}
