using Microsoft.Xna.Framework;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 可渲染对象契约（泛型：<typeparamref name="T"/> 为该对象对应的渲染器类型）。
    /// 渲染器（<see cref="IRenderer"/>）据此收集图层/排序/可见性信息，并按类型匹配绘制。
    /// </summary>
    /// <typeparam name="T">匹配的渲染器类型（<see cref="IRenderer"/>）。</typeparam>
    public interface IRenderable<T> where T : IRenderer
    {
        /// <summary>所属渲染图层（决定渲染批次与顺序）。</summary>
        RenderLayer Layer { get; set; }

        /// <summary>层内排序值（数值越小越先绘制）。</summary>
        int Order { get; set; }

        /// <summary>深度值（用于混合/层次，含义由渲染器决定）。</summary>
        float Depth { get; set; }

        /// <summary>是否可见（不可见的可渲染对象不参与绘制）。</summary>
        bool Visible { get; set; }

        /// <summary>获取匹配的渲染器类型（默认返回当前实现类的精确类型）。</summary>
        /// <returns>渲染器类型。</returns>
        public Type GetMatchRendererType();

        /// <summary>图层变化时触发。</summary>
        event EventHandler<EventArgs> RenderLayerChanged;

        /// <summary>排序值变化时触发。</summary>
        event EventHandler<EventArgs> RenderOrderChanged;

        /// <summary>深度值变化时触发。</summary>
        event EventHandler<EventArgs> RenderDepthChanged;

        /// <summary>可见性变化时触发。</summary>
        event EventHandler<EventArgs> VisableChanged;
    }
}
