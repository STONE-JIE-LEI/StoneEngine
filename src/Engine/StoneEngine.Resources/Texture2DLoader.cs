using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;

namespace StoneEngine.Resources
{
    /// <summary>从文件或嵌入资源加载 <see cref="Texture2D"/>（引擎此前缺失的统一纹理加载器）。</summary>
    public sealed class Texture2DLoader : IAssetLoader<Texture2D>
    {
        /// <summary>后台 IO：读取纹理原始字节。</summary>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>纹理字节。</returns>
        public byte[] LoadBytes(ResourceContext ctx) =>
            ResourceHelper.LoadBytes(ctx.Uri, ctx.BaseDirectory, ctx.ResAssembly);

        /// <summary>主线程构造：从内存流解码 <see cref="Texture2D"/>（需 GraphicsDevice）。</summary>
        /// <param name="raw">纹理字节。</param>
        /// <param name="ctx">加载上下文（需含 GraphicsDevice）。</param>
        /// <returns>纹理。</returns>
        public Texture2D Construct(byte[] raw, ResourceContext ctx)
        {
            using var ms = new MemoryStream(raw);
            Texture2D texture = Texture2D.FromStream(ctx.GraphicsDevice, ms);

            // 线性工作流：PNG/JPG 的字节本身就是 sRGB 编码，只需把纹理标成 ColorSRgb，
            // 采样阶段由 GPU 解码为线性 —— 等价于在着色器里逐像素 pow(2.2)，但零 shader 改动、零 ALU。
            // 默认 Legacy 模式直接返回原纹理（行为与历史完全一致）。
            if (!RenderingSettings.Current.IsLinear || texture.Format == SurfaceFormat.ColorSRgb)
                return texture;

            try
            {
                var pixels = new Color[texture.Width * texture.Height];
                texture.GetData(pixels);

                var srgb = new Texture2D(ctx.GraphicsDevice, texture.Width, texture.Height, false, SurfaceFormat.ColorSRgb);
                srgb.SetData(pixels);

                texture.Dispose();
                return srgb;
            }
            catch
            {
                // 设备/驱动不支持 sRGB 纹理：保留原纹理（画面会偏亮，但不会崩）。
                return texture;
            }
        }

        /// <summary>释放 GPU 纹理资源。</summary>
        /// <param name="asset">纹理。</param>
        public void Release(Texture2D asset) => asset.Dispose();
    }
}
