using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 渲染配置契约（标记接口）。具体渲染器（Sprite/Text/Light 等）用自己的配置类型实现本接口，
    /// 承载材质、采样、shader 参数等渲染选项（见 <c>SpriteRenderConfiguration</c>、<c>TextRenderConfiguration</c> 等）。
    /// </summary>
    public interface IRenderConfiguration
    {

    }
}
