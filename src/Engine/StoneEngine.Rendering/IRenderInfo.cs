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
    /// 渲染信息契约：描述一次渲染阶段所需的 GPU 资源与上下文
    /// （图形设备、输入纹理、输出目标、相机），供渲染器链式传递与后处理使用。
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
    }
}
