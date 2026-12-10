using Microsoft.Xna.Framework;
using StoneEngine.Core;

namespace StoneEngine.Rendering.Presentation
{
    /// <summary>
    /// 输出变换层的幻影可渲染体：只为让 <c>OutputTransform</c> 图层非空（RenderManager 会跳过空层），
    /// 本身不承载任何业务数据。与 <c>PostProcessingPass</c> 同构。
    /// </summary>
    internal sealed class OutputTransformPass : RenderableComponent<OutputTransformRenderer>, IRenderable<IRenderer>
    {
        public OutputTransformPass()
        {
            Layer = RenderLayer.OutputTransform;
            Visible = true;
        }
    }
}
