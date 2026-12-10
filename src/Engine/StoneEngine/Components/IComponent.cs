using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Nodes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Components
{
    /// <summary>
    /// 组件通用契约。任何挂载到 <see cref="StoneEngine.Nodes.Node"/> 上的组件（渲染、物理、音频、动画等）都必须实现本接口，
    /// 提供挂载节点访问与挂载/卸载钩子。引擎的 <see cref="ComponentCollection"/> 会在组件加入/移除节点时自动调用 <see cref="Mount"/>。
    /// </summary>
    public interface IComponent
    {
        /// <summary>组件当前挂载的节点；未挂载时为 null。</summary>
        Node MountNode { get; }

        /// <summary>
        /// 把组件挂载到指定节点（传 null 表示卸载）。由引擎在组件加入/移除节点时自动调用，
        /// 实现类可在此做挂载后的初始化或卸载清理。
        /// </summary>
        /// <param name="node">目标节点；null 表示从当前节点卸载。</param>
        void Mount(Node node);
    }
}
