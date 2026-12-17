using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 渲染信息契约：描述一次渲染阶段所需的 GPU 资源与上下文
    /// （图形设备、输入纹理、输出目标、相机、相机矩阵、帧序号），供渲染器链式传递与后处理使用。
    /// </summary>
    public interface IRenderInfo
    {
        /// <summary>图形设备。</summary>
        GraphicsDevice GraphicsDevice { get; }

        /// <summary>本阶段输入纹理（可为 null）。</summary>
        Texture2D InputTexture { get; }

        /// <summary>本阶段输出目标（RT，可为 null 表示直接输出到后备缓冲）。</summary>
        RenderTarget2D OutputTarget { get; }

        /// <summary>当前相机。</summary>
        ICamera2D Camera { get; }

        /// <summary>
        /// 本阶段相机的视图矩阵（阶段 3 相机栈）。渲染器一律用它而非从 Camera 现算 ——
        /// 每相机段构造时已定稿，支持视差等给相机附加变换的场景。
        /// </summary>
        Matrix ViewMatrix { get; }

        /// <summary>本阶段相机的投影矩阵（阶段 3 相机栈）。</summary>
        Matrix ProjectionMatrix { get; }

        /// <summary>
        /// 全局帧序号（阶段 3）：阴影抖动等按帧变化的量从此处取，
        /// 不再让每个渲染器各自 ++（多相机轮换时会错乱）。
        /// </summary>
        int FrameIndex { get; }
    }
}
