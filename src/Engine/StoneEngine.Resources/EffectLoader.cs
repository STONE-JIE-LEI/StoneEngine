using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;

namespace StoneEngine.Resources
{
    /// <summary>从 .mgfxo 字节构造 MonoGame <see cref="Effect"/>（不依赖 Rendering 的 Shader 包装，保持模块解耦）。</summary>
    public sealed class EffectLoader : IAssetLoader<Effect>
    {
        /// <summary>后台 IO：读取 .mgfxo 原始字节。</summary>
        /// <param name="ctx">加载上下文。</param>
        /// <returns>效果字节。</returns>
        public byte[] LoadBytes(ResourceContext ctx) =>
            ResourceHelper.LoadBytes(ctx.Uri, ctx.BaseDirectory, ctx.ResAssembly);

        /// <summary>主线程构造：用 GraphicsDevice 创建 <see cref="Effect"/>。</summary>
        /// <param name="raw">效果字节。</param>
        /// <param name="ctx">加载上下文（需含 GraphicsDevice）。</param>
        /// <returns>Effect。</returns>
        public Effect Construct(byte[] raw, ResourceContext ctx) => new Effect(ctx.GraphicsDevice, raw);

        /// <summary>释放 GPU 效果资源。</summary>
        /// <param name="asset">Effect。</param>
        public void Release(Effect asset) => asset.Dispose();
    }
}
