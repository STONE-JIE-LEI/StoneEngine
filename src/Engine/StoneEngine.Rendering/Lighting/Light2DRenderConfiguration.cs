using Microsoft.Xna.Framework.Graphics;


namespace StoneEngine.Rendering.Lighting
{
    /// <summary>
    /// 2D 光照渲染配置：指定光照批次的排序模式、混合状态与采样器。
    /// 由 <see cref="Light2DRenderer"/> 在绘制光照时使用。
    /// </summary>
    public struct Light2DRenderConfiguration : IRenderConfiguration
    {
        /// <summary>精灵排序模式。</summary>
        public SpriteSortMode SortMode;

        /// <summary>混合状态（光照通常用加法/乘法混合）。</summary>
        public BlendState BlendState;

        /// <summary>采样器状态。</summary>
        public SamplerState SamplerState;
    }
}
