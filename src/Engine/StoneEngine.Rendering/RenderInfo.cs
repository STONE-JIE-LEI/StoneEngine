using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// <see cref="IRenderInfo"/> 的默认实现：描述一次渲染阶段的 GPU 资源与相机上下文。
    /// </summary>
    public class RenderInfo : IRenderInfo
    {
        /// <summary>图形设备。</summary>
        public GraphicsDevice GraphicsDevice { get; }

        /// <summary>本阶段输入纹理。</summary>
        public Texture2D InputTexture { get; }

        /// <summary>本阶段输出目标（RT）。</summary>
        public RenderTarget2D OutputTarget { get; }

        /// <summary>当前相机。</summary>
        public ICamera2D Camera { get; }

        /// <summary>构造渲染信息。</summary>
        /// <param name="graphicsDevice">图形设备。</param>
        /// <param name="inputTexutre">输入纹理。</param>
        /// <param name="renderTarget">输出目标。</param>
        /// <param name="camera">相机（可空）。</param>
        public RenderInfo(GraphicsDevice graphicsDevice, Texture2D inputTexutre, RenderTarget2D renderTarget, ICamera2D camera = null)
        {
            GraphicsDevice = graphicsDevice;
            InputTexture = inputTexutre;
            OutputTarget = renderTarget;
            Camera = camera;
        }
    }
}
