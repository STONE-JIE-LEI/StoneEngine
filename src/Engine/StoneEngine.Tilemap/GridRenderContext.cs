using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// 网格渲染上下文：SpriteBatch + 相机 + 视口尺寸。
    /// 供 <see cref="TileMapRenderer.SubmitRenderCall"/> 计算可见瓦片范围（相机可见世界矩形 ÷ 瓦片尺寸）。
    /// <para>注：不继承 <c>BasicRenderContext</c>（其构造函数 internal，跨程序集不可用），
    /// 作为独立包装类直接暴露 <see cref="SpriteBatch"/>。</para>
    /// </summary>
    public sealed class GridRenderContext
    {
        /// <summary>引擎共享 SpriteBatch（已由 <see cref="GridRenderer"/> 在 Begin/End 内启动）。</summary>
        public SpriteBatch SpriteBatch { get; }

        /// <summary>当前相机（可为空）。</summary>
        public ICamera2D? Camera { get; }

        /// <summary>视口像素宽。</summary>
        public int ViewportWidth { get; }

        /// <summary>视口像素高。</summary>
        public int ViewportHeight { get; }

        /// <summary>构造渲染上下文。</summary>
        /// <param name="spriteBatch">引擎共享 SpriteBatch。</param>
        /// <param name="camera">当前相机（可空）。</param>
        /// <param name="viewportWidth">视口像素宽。</param>
        /// <param name="viewportHeight">视口像素高。</param>
        public GridRenderContext(SpriteBatch spriteBatch, ICamera2D? camera, int viewportWidth, int viewportHeight)
        {
            SpriteBatch = spriteBatch ?? throw new ArgumentNullException(nameof(spriteBatch));
            Camera = camera;
            ViewportWidth = viewportWidth;
            ViewportHeight = viewportHeight;
        }
    }
}
