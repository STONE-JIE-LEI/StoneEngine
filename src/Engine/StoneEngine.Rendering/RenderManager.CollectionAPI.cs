using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// <b>RenderManager 的集合访问分类</b>（partial）：渲染器与渲染图层的读取。
    /// <para>
    /// 2026-12-01 起 <c>RenderManager.Renderers</c> / <c>RenderManager.RenderLayers</c> 为 <c>internal</c>：
    /// 两个集合都是运行时管线结构（渲染器按类型去重、图层顺序决定绘制批次并同步全局注册表），
    /// 外部直接 <c>Clear()</c> 会让管线失去必需渲染器或打乱图层顺序。
    /// </para>
    /// <para>
    /// 本类只做<b>只读</b>：注册渲染器/自定义图层走引擎的装配流程与
    /// <see cref="RenderLayer.RegisterCustom"/>；返回值一律是快照。
    /// </para>
    /// </summary>
    public partial class RenderManager
    {
        /// <summary>全部渲染器（<b>快照</b>，注册序）。</summary>
        public IReadOnlyList<IRenderer> GetRenderers() => Renderers.ToArray();

        /// <summary>
        /// 按类型取渲染器（同类型唯一）；<b>不存在返回 null</b>（不抛异常）。
        /// <para>
        /// ★ 历史缺陷：签名声明可空，实现却是 <c>Renderers.Get&lt;T&gt;()</c>（字典索引器）——
        /// 未注册时抛 <see cref="KeyNotFoundException"/>，于是"打开一个可选能力的面板"直接崩。
        /// 12-12 起改走 <see cref="RendererCollection.TryGet{T}"/>：可选能力探测必须能拿到 null。
        /// 装配期"必须有"的渲染器仍走 <c>Renderers.Get&lt;T&gt;()</c>（缺了应当立刻炸）。
        /// </para>
        /// </summary>
        public T? GetRenderer<T>() where T : class, IRenderer
            => Renderers.TryGet<T>(out T? found) ? found : null;

        /// <summary>按可渲染对象解析匹配的渲染器（精确类型缓存 → CanRender 兜底）。</summary>
        public IRenderer? GetRendererFor(IRenderable<IRenderer> renderable)
            => renderable == null ? null : Renderers.Get(renderable);

        /// <summary>全部渲染图层（<b>快照</b>，按 Order 排序）。</summary>
        public IReadOnlyList<RenderLayer> GetRenderLayers() => RenderLayers.ToArray();
    }
}
