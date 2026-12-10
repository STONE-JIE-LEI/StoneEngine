using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 渲染上下文契约（标记接口）。具体渲染器用自己的上下文类型实现本接口，
    /// 承载单帧绘制所需的共享状态（如 SpriteBatch、材质、shader 绑定等，见 <c>BasicRenderContext</c>、<c>SpriteRenderContext</c>）。
    /// </summary>
    public interface IRenderContext
    {

    }
}
