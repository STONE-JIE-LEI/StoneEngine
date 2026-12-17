using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;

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

        /// <inheritdoc/>
        public Matrix ViewMatrix { get; }

        /// <inheritdoc/>
        public Matrix ProjectionMatrix { get; }

        /// <inheritdoc/>
        public int FrameIndex { get; }

        /// <summary>
        /// 构造渲染信息（兼容重载）：从相机派生矩阵、FrameIndex=0。
        /// <para>
        /// ★ 供不感知帧序号的调用点（TextRenderer/GridRenderer/ParticleRenderer 的 3 参构造）使用；
        /// 主链每相机会走下面的显式重载填入真实矩阵与帧序号。
        /// </para>
        /// </summary>
        public RenderInfo(GraphicsDevice graphicsDevice, Texture2D inputTexture, RenderTarget2D renderTarget, ICamera2D camera = null)
            : this(graphicsDevice, inputTexture, renderTarget, camera,
                   camera?.GetViewMatrix() ?? Matrix.Identity,
                   camera?.GetProjectionMatrix() ?? Matrix.Identity, 0)
        {
        }

        /// <summary>
        /// 构造渲染信息（阶段 3 相机栈）：矩阵与帧序号由渲染主链显式提供。
        /// </summary>
        public RenderInfo(GraphicsDevice graphicsDevice, Texture2D inputTexture, RenderTarget2D renderTarget,
            ICamera2D camera, Matrix viewMatrix, Matrix projectionMatrix, int frameIndex)
        {
            GraphicsDevice = graphicsDevice;
            InputTexture = inputTexture;
            OutputTarget = renderTarget;
            Camera = camera;
            ViewMatrix = viewMatrix;
            ProjectionMatrix = projectionMatrix;
            FrameIndex = frameIndex;
        }
    }
}
