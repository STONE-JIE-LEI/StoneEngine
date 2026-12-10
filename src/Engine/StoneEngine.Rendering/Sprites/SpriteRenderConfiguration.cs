using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering.Sprites
{
    public struct SpriteRenderConfiguration : IRenderConfiguration
    {
        /// <summary>
        /// 引擎全局默认采样器状态。默认 PointClamp（最近邻过滤），
        /// 适合像素风游戏。如需平滑缩放，设为 LinearClamp。
        /// </summary>
        public static SamplerState DefaultSamplerState { get; set; } = SamplerState.PointClamp;

        public SpriteSortMode SortMode;

        public BlendState BlendState;

        public SamplerState SamplerState;

        public DepthStencilState DepthStencilState;

        public RasterizerState RasterizerState;

        public SpriteRenderConfiguration()
        {
            SortMode = SpriteSortMode.Deferred;
        }
    }
}
