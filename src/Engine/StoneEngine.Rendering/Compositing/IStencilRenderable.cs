namespace StoneEngine.Rendering.Compositing
{
    /// <summary>
    /// 阶段 4：可选契约。只有显式实现本接口且 <see cref="Stencil"/> 非 Disabled 的渲染项
    /// 才会被 RenderManager 拆到独立模板批次；默认项完全不进新桶，行为零变更。
    /// </summary>
    public interface IStencilRenderable
    {
        /// <summary>本渲染项的模板模式（默认场景里不实现本接口即可）。</summary>
        StencilMode Stencil { get; }
    }
}
