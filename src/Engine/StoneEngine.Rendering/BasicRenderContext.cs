using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 基础渲染上下文：包装一个 <see cref="SpriteBatch"/>，向渲染器提供一组与
    /// <see cref="SpriteBatch.Draw(Texture2D, Vector2, Rectangle?, Color, float, Vector2, Vector2, SpriteEffects, float)"/> 对应的
    /// 便捷 <see cref="Draw"/> 重载（隐藏 Batch 细节）。
    /// </summary>
    public class BasicRenderContext : IRenderContext
    {
        /// <summary>内部 SpriteBatch。</summary>
        protected SpriteBatch SpriteBatch;

        internal BasicRenderContext(SpriteBatch spriteBatch)
        {
            SpriteBatch = spriteBatch;
        }

        /// <summary>按位置/源区域/颜色/旋转/原点/向量缩放/翻转/深度绘制纹理。</summary>
        public void Draw(Texture2D texture, Vector2 position, Rectangle? sourceRectangle, Color color, float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
        {
            SpriteBatch.Draw(texture, position, sourceRectangle, color, rotation, origin, scale, effects, layerDepth);
        }

        /// <summary>按位置/源区域/颜色/旋转/原点/标量缩放/翻转/深度绘制纹理。</summary>
        public void Draw(Texture2D texture, Vector2 position, Rectangle? sourceRectangle, Color color, float rotation, Vector2 origin, float scale, SpriteEffects effects, float layerDepth)
        {
            SpriteBatch.Draw(texture, position, sourceRectangle, color, rotation, origin, scale, effects, layerDepth);
        }

        /// <summary>按目标矩形/源区域/颜色/旋转/原点/翻转/深度绘制纹理。</summary>
        public void Draw(Texture2D texture, Rectangle destinationRectangle, Rectangle? sourceRectangle, Color color, float rotation, Vector2 origin, SpriteEffects effects, float layerDepth)
        {
            SpriteBatch.Draw(texture, destinationRectangle, sourceRectangle, color, rotation, origin, effects, layerDepth);
        }

        /// <summary>按位置/源区域/颜色绘制纹理。</summary>
        public void Draw(Texture2D texture, Vector2 position, Rectangle? sourceRectangle, Color color)
        {
            SpriteBatch.Draw(texture, position, sourceRectangle, color);
        }

        /// <summary>按目标矩形/源区域/颜色绘制纹理。</summary>
        public void Draw(Texture2D texture, Rectangle destinationRectangle, Rectangle? sourceRectangle, Color color)
        {
            SpriteBatch.Draw(texture, destinationRectangle, sourceRectangle, color);
        }

        /// <summary>按位置/颜色绘制纹理。</summary>
        public void Draw(Texture2D texture, Vector2 position, Color color)
        {
            SpriteBatch.Draw(texture, position, color);
        }

        /// <summary>按目标矩形/颜色绘制纹理。</summary>
        public void Draw(Texture2D texture, Rectangle destinationRectangle, Color color)
        {
            SpriteBatch.Draw(texture, destinationRectangle, color);
        }
    }
}
