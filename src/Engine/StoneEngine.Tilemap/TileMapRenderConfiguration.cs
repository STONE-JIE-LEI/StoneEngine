using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// 瓦片地图渲染配置。对标 <see cref="SpriteRenderConfiguration"/>。
    /// 默认 <see cref="SpriteSortMode.Deferred"/>（保留图层调用顺序，后绘制覆盖先绘制）+
    /// <see cref="BlendState.AlphaBlend"/> + <see cref="SpriteRenderConfiguration.DefaultSamplerState"/>
    /// （PointClamp，像素风友好，对齐引擎默认）。
    /// </summary>
    public struct TileMapRenderConfiguration : IRenderConfiguration
    {
        /// <summary>排序模式（默认 <see cref="SpriteSortMode.Deferred"/>）。</summary>
        public SpriteSortMode SortMode;

        /// <summary>混合状态（默认 AlphaBlend）。</summary>
        public BlendState BlendState;

        /// <summary>采样器状态（默认 PointClamp）。</summary>
        public SamplerState SamplerState;

        /// <summary>深度/模板状态（默认 None）。</summary>
        public DepthStencilState DepthStencilState;

        /// <summary>光栅状态（默认 CullNone）。</summary>
        public RasterizerState RasterizerState;

        /// <summary>构造默认配置：Deferred + AlphaBlend + PointClamp + None + CullNone。</summary>
        public TileMapRenderConfiguration()
        {
            SortMode = SpriteSortMode.Deferred;
            BlendState = BlendState.AlphaBlend;
            SamplerState = SpriteRenderConfiguration.DefaultSamplerState;
            DepthStencilState = DepthStencilState.None;
            RasterizerState = RasterizerState.CullNone;
        }
    }
}
