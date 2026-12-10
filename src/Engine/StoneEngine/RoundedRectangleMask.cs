using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;

namespace StoneEngine
{
    /// <summary>
    /// GUI 圆角的像素级遮罩缓存。
    /// <para>
    /// 不再把一张固定圆形纹理缩放到目标尺寸：缩放会把 1px 边缘放大/采样成模糊带。
    /// 这里按「实际像素矩形 + 半径 + 边框厚度」生成带 1px 覆盖率 alpha 的遮罩，
    /// 背景与边框共用同一套距离场，因此圆角与边框严格同形。
    /// </para>
    /// <para>
    /// 遮罩按尺寸缓存（同一控件/半径只生成一次）；设备重建或超过容量时回收。
    /// 绘制本身只是 1:1 纹理采样，不改变 SpriteBatch 的批次状态。
    /// </para>
    /// </summary>
    public static class RoundedRectangleMask
    {
        private enum MaskKind
        {
            Fill,
            Border,
            Outside,
        }

        private readonly record struct MaskKey(int Width, int Height, int Radius, int Thickness, MaskKind Kind);

        private const int MaxCacheEntries = 96;
        private static readonly Dictionary<MaskKey, Texture2D> Cache = new();
        private static readonly Queue<MaskKey> CacheOrder = new();
        private static GraphicsDevice? _device;

        /// <summary>取填充遮罩纹理（供 RenderTarget 整体 alpha 裁剪；不要手动 Dispose，缓存统一管理）。</summary>
        public static Texture2D GetMaskTexture(GraphicsDevice device, int width, int height, float radius)
        {
            int w = Math.Max(1, width);
            int h = Math.Max(1, height);
            int r = Math.Clamp((int)MathF.Round(radius), 1, Math.Min(w, h) / 2);
            return GetMask(device, w, h, r, 0, MaskKind.Fill);
        }

        /// <summary>填充一个圆角矩形（整数矩形重载）。</summary>
        public static void FillClipped(SpriteBatch batch, Rectangle rectangle, Rectangle clipBounds,
            float radius, Color color, float layerDepth = 0f)
            => FillClipped(batch, (RectangleF)rectangle, (RectangleF)clipBounds, radius, color, layerDepth);

        public static void Fill(SpriteBatch batch, Rectangle rectangle, float radius, Color color,
            float layerDepth = 0f)
            => Fill(batch, (RectangleF)rectangle, radius, color, layerDepth);

        /// <summary>填充一个圆角矩形（像素级 alpha 遮罩，1:1 绘制）。</summary>
        public static void Fill(SpriteBatch batch, RectangleF rectangle, float radius, Color color,
            float layerDepth = 0f)
        {
            if (batch == null || rectangle.Width <= 0f || rectangle.Height <= 0f) return;
            if (radius <= 0.5f)
            {
                batch.FillRectangle(rectangle, color, layerDepth);
                return;
            }

            int width = Math.Max(1, (int)MathF.Ceiling(rectangle.Width));
            int height = Math.Max(1, (int)MathF.Ceiling(rectangle.Height));
            int r = Math.Clamp((int)MathF.Round(radius), 1, Math.Min(width, height) / 2);
            Texture2D mask = GetMask(batch.GraphicsDevice, width, height, r, 0, MaskKind.Fill);
            DrawMask(batch, mask, rectangle, color, layerDepth);
        }

        /// <summary>
        /// 绘制圆角矩形**外部**的四个角区域（用控件背景色覆盖），
        /// 供 GameForm 这类需要把整窗内容裁到整体圆角形状的容器做最后遮罩。
        /// </summary>
        public static void FillOutside(SpriteBatch batch, RectangleF bounds, float radius, Color color,
            float layerDepth = 0f)
        {
            if (batch == null || bounds.Width <= 0f || bounds.Height <= 0f || radius <= 0.5f) return;
            int width = Math.Max(1, (int)MathF.Ceiling(bounds.Width));
            int height = Math.Max(1, (int)MathF.Ceiling(bounds.Height));
            int r = Math.Clamp((int)MathF.Round(radius), 1, Math.Min(width, height) / 2);
            Texture2D mask = GetMask(batch.GraphicsDevice, width, height, r, 0, MaskKind.Outside);
            DrawMask(batch, mask, bounds, color, layerDepth);
        }

        /// <summary>整数矩形重载。</summary>
        public static void FillOutside(SpriteBatch batch, Rectangle bounds, float radius, Color color,
            float layerDepth = 0f)
            => FillOutside(batch, (RectangleF)bounds, radius, color, layerDepth);

        /// <summary>
        /// 在圆角工作区内填充一个子矩形（列表行高亮/选中条等）。
        /// 取圆角控件遮罩的对应子区域作为 alpha，防止高亮穿出控件圆角。
        /// </summary>
        public static void FillClipped(SpriteBatch batch, RectangleF rectangle, RectangleF clipBounds,
            float radius, Color color, float layerDepth = 0f)
        {
            if (batch == null || rectangle.Width <= 0f || rectangle.Height <= 0f
                || clipBounds.Width <= 0f || clipBounds.Height <= 0f) return;

            Rectangle clip = new(
                (int)MathF.Round(clipBounds.X), (int)MathF.Round(clipBounds.Y),
                Math.Max(1, (int)MathF.Round(clipBounds.Width)),
                Math.Max(1, (int)MathF.Round(clipBounds.Height)));
            Rectangle fill = new(
                (int)MathF.Round(rectangle.X), (int)MathF.Round(rectangle.Y),
                Math.Max(1, (int)MathF.Round(rectangle.Width)),
                Math.Max(1, (int)MathF.Round(rectangle.Height)));
            Rectangle visible = Rectangle.Intersect(fill, clip);
            if (visible.Width <= 0 || visible.Height <= 0) return;

            if (radius <= 0.5f)
            {
                batch.FillRectangle((RectangleF)visible, color, layerDepth);
                return;
            }

            int r = Math.Clamp((int)MathF.Round(radius), 1, Math.Min(clip.Width, clip.Height) / 2);
            Texture2D mask = GetMask(batch.GraphicsDevice, clip.Width, clip.Height, r, 0, MaskKind.Fill);
            var source = new Rectangle(visible.X - clip.X, visible.Y - clip.Y,
                visible.Width, visible.Height);
            batch.Draw(mask, new Vector2(visible.X, visible.Y), source, color, 0f,
                Vector2.Zero, 1f, SpriteEffects.None, layerDepth);
        }

        /// <summary>绘制圆角矩形边框（整数矩形重载）。</summary>
        public static void DrawBorder(SpriteBatch batch, Rectangle rectangle, float radius, Color color,
            float thickness, float layerDepth = 0f)
            => DrawBorder(batch, (RectangleF)rectangle, radius, color, thickness, layerDepth);

        /// <summary>绘制圆角矩形边框（与填充共用同一距离场；边框严格贴合外轮廓）。</summary>
        public static void DrawBorder(SpriteBatch batch, RectangleF rectangle, float radius, Color color,
            float thickness, float layerDepth = 0f)
        {
            if (batch == null || rectangle.Width <= 0f || rectangle.Height <= 0f || thickness <= 0f) return;
            if (radius <= 0.5f)
            {
                batch.DrawRectangle(rectangle, color, thickness, layerDepth);
                return;
            }

            int width = Math.Max(1, (int)MathF.Ceiling(rectangle.Width));
            int height = Math.Max(1, (int)MathF.Ceiling(rectangle.Height));
            int r = Math.Clamp((int)MathF.Round(radius), 1, Math.Min(width, height) / 2);
            int t = Math.Clamp((int)MathF.Ceiling(thickness), 1, Math.Min(width, height));
            Texture2D mask = GetMask(batch.GraphicsDevice, width, height, r, t, MaskKind.Border);
            DrawMask(batch, mask, rectangle, color, layerDepth);
        }

        private static void DrawMask(SpriteBatch batch, Texture2D mask, RectangleF rectangle,
            Color color, float layerDepth)
        {
            Vector2 scale = new(
                rectangle.Width / Math.Max(1, mask.Width),
                rectangle.Height / Math.Max(1, mask.Height));
            batch.Draw(mask, rectangle.Location, null, color, 0f, Vector2.Zero, scale,
                SpriteEffects.None, layerDepth);
        }

        private static Texture2D GetMask(GraphicsDevice device, int width, int height, int radius,
            int thickness, MaskKind kind)
        {
            if (!ReferenceEquals(_device, device))
            {
                foreach (Texture2D texture in Cache.Values) texture.Dispose();
                Cache.Clear();
                CacheOrder.Clear();
                _device = device;
            }

            var key = new MaskKey(width, height, radius, thickness, kind);
            if (Cache.TryGetValue(key, out Texture2D? cached) && !cached.IsDisposed)
                return cached;

            Texture2D created = CreateMask(device, width, height, radius, thickness, kind);
            Cache[key] = created;
            CacheOrder.Enqueue(key);
            while (CacheOrder.Count > MaxCacheEntries)
            {
                MaskKey old = CacheOrder.Dequeue();
                if (!Cache.Remove(old, out Texture2D? oldTexture)) continue;
                oldTexture.Dispose();
            }
            return created;
        }

        private static Texture2D CreateMask(GraphicsDevice device, int width, int height, int radius,
            int thickness, MaskKind kind)
        {
            var data = new Color[width * height];
            float r = radius;
            float t = thickness;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float dOuter = RoundedDistance(x + 0.5f, y + 0.5f, width, height, r);
                    float coverage = Math.Clamp(0.5f - dOuter, 0f, 1f);
                    if (kind == MaskKind.Border)
                    {
                        // inner rect 与外层共用圆心/半径语义：边框厚度向内收。
                        float inset = Math.Min(t, Math.Min(width, height) * 0.5f);
                        float innerW = width - inset * 2f;
                        float innerH = height - inset * 2f;
                        float innerR = Math.Max(0f, r - inset);
                        float dInner = RoundedDistance(x + 0.5f - inset, y + 0.5f - inset,
                            innerW, innerH, innerR);
                        float innerCoverage = Math.Clamp(0.5f - dInner, 0f, 1f);
                        coverage *= 1f - innerCoverage;
                    }
                    else if (kind == MaskKind.Outside)
                    {
                        coverage = 1f - coverage;
                    }

                    if (coverage <= 0f) continue;
                    // 预乘 alpha：与 SpriteBatch AlphaBlend 的状态一致，避免白色边缘发灰。
                    byte a = (byte)Math.Clamp((int)MathF.Round(coverage * 255f), 0, 255);
                    data[y * width + x] = new Color(a, a, a, a);
                }
            }

            var texture = new Texture2D(device, width, height, false, SurfaceFormat.Color);
            texture.SetData(data);
            return texture;
        }

        /// <summary>圆角矩形的有符号距离（负 = 内部；单位 = 像素）。</summary>
        private static float RoundedDistance(float px, float py, float width, float height, float radius)
        {
            float hx = width * 0.5f;
            float hy = height * 0.5f;
            float qx = MathF.Abs(px - hx) - (hx - radius);
            float qy = MathF.Abs(py - hy) - (hy - radius);
            float outside = MathF.Sqrt(MathF.Max(qx, 0f) * MathF.Max(qx, 0f)
                                       + MathF.Max(qy, 0f) * MathF.Max(qy, 0f));
            return outside + MathF.Min(MathF.Max(qx, qy), 0f) - radius;
        }
    }
}
