using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Skeletal
{
    /// <summary>2026-12-21：pma:true atlas 页纹理加载后反预乘为直通 alpha，继续走既有直通 alpha 渲染管线。</summary>
    public static class SkeletalTexturePma
    {
        public static void UnpremultiplyIfPma(Texture2D? tex, bool pma)
        {
            if (tex == null || !pma) return;
            int w = tex.Width, h = tex.Height; if (w <= 0 || h <= 0) return;
            var data = new Color[w * h];
            tex.GetData(data);
            for (int i = 0; i < data.Length; i++)
            {
                Color c = data[i];
                int a = c.A;
                if (a == 0) { data[i] = new Color(0, 0, 0, 0); continue; }
                if (a == 255) continue;
                int r = Math.Min(255, c.R * 255 / a), g = Math.Min(255, c.G * 255 / a), b = Math.Min(255, c.B * 255 / a);
                data[i] = new Color(r, g, b, a);
            }
            tex.SetData(data);
        }
    }
}
