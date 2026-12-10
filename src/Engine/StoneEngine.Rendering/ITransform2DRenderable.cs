using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 2D 可渲染对象的空间信息契约：向渲染器暴露本地与世界的 位置/缩放/旋转。
    /// 通常由挂载 <see cref="StoneEngine.Components.Transform"/> 的对象实现。
    /// </summary>
    public interface ITransform2DRenderable
    {
        /// <summary>本地位置（相对父节点）。</summary>
        Vector2 Position { get; set; }

        /// <summary>世界位置（与父级合成后）。</summary>
        Vector2 WorldPosition { get; }

        /// <summary>本地缩放。</summary>
        Vector2 Scale { get; set; }

        /// <summary>世界缩放。</summary>
        Vector2 WorldScale { get; }

        /// <summary>本地旋转（弧度）。</summary>
        float Rotation { get; set; }

        /// <summary>世界旋转（弧度）。</summary>
        float WorldRotation { get; }
    }
}
