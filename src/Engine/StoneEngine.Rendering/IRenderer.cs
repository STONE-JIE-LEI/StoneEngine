using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 渲染器契约。负责把 <see cref="IRenderable{T}"/> 对象绘制到 GPU：
    /// <see cref="Render"/> 绘制单个对象（可接收前一阶段的 <see cref="IRenderInfo"/> 做链式后处理），
    /// <see cref="BatchRender"/> 批量绘制一组对象（合批优化）。
    /// </summary>
    public interface IRenderer
    {
        /// <summary>判断能否渲染指定对象（按类型/特性匹配）。</summary>
        /// <param name="renderable">候选可渲染对象。</param>
        /// <returns>能渲染返回 true。</returns>
        bool CanRender(IRenderable<IRenderer> renderable);

        /// <summary>渲染单个可渲染对象。</summary>
        /// <param name="renderable">对象。</param>
        /// <param name="gameTime">当前帧游戏时间。</param>
        /// <param name="input">上一阶段渲染信息（用于链式/后处理；可空）。</param>
        /// <returns>本阶段渲染信息（供下游使用）；无输出时返回 null。</returns>
        IRenderInfo? Render(IRenderable<IRenderer> renderable, GameTime gameTime, IRenderInfo? input = null);

        /// <summary>批量渲染一组可渲染对象（内部合批）。</summary>
        /// <param name="renderables">对象集合。</param>
        /// <param name="gameTime">当前帧游戏时间。</param>
        /// <param name="input">上一阶段渲染信息。</param>
        /// <returns>本阶段渲染信息；无输出时返回 null。</returns>
        IRenderInfo? BatchRender(IEnumerable<IRenderable<IRenderer>> renderables, GameTime gameTime, IRenderInfo? input);
    }

    /// <summary>
    /// 标记实现类为「必需渲染器」：渲染器集合（<see cref="RendererCollection"/>）会为该类型自动实例化并注册。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class RequiredRendererAttribute : Attribute { }
}
