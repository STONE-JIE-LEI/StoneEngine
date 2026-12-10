using StoneEngine.Nodes;

namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>
    /// 后处理"幻影"可渲染体：与 <see cref="Light2DRenderer"/> 内部的 <c>AmbientVirtualLight</c> 同理，
    /// 唯一职责是让 <see cref="RenderLayer.PostProcessing"/> 桶非空——否则 <see cref="RenderManager"/> 会因
    /// 空桶跳过该层，导致后处理永不执行。
    /// 它本身不携带任何渲染数据，<see cref="PostProcessingRenderer.BatchRender"/> 只把它当作"触发信号"，
    /// 真正的全屏后处理 Pass 读的是上一图层（Lighting）累积出的场景 RT。
    /// 由 PostProcessingRenderer 在场景切换时自动挂到当前 Scene 的 hidden host node 上。
    /// </summary>
    internal sealed class PostProcessingPass : RenderableComponent<PostProcessingRenderer>, IRenderable<IRenderer>
    {
        public PostProcessingPass()
        {
            Layer = RenderLayer.PostProcessing;   // 必须在 PostProcessing 层才能进正确的 bucket
            Visible = true;                // CollectRenderablesFromScene 需 Visible=true 才收集
        }
    }
}
