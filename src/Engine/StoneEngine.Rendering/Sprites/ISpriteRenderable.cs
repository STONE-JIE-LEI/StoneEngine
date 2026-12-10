using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Sprites;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering.Sprites
{
    /// <summary>精灵渲染相关事件的委托。</summary>
    public delegate void SpriteRenderableEventHandler(object sender, SpriteRenderableEventArgs e);

    /// <summary>
    /// 精灵可渲染对象契约：描述一张带变换/色调/源区域/翻转的纹理（Sprite），
    /// 供 <see cref="SpriteRenderer"/> 收集与绘制。实现类（如 <c>Sprite</c> 组件）
    /// 通过 <see cref="SubmitRenderCall"/> 在渲染器批次内提交绘制指令。
    /// </summary>
    public interface ISpriteRenderable : IRenderable<IRenderer>, ITransform2DRenderable
    {
        /// <summary>精灵纹理（只读；用 <see cref="SetTexture"/> 设置）。</summary>
        Texture2D Texture { get; }

        /// <summary>色调叠加（白色 = 原样）。</summary>
        Color Color { get; set; }

        /// <summary>不透明度（0~1，与 <see cref="Color"/> 相乘）。</summary>
        float Opacity { get; set; }

        /// <summary>源区域（null = 整张纹理）。</summary>
        Rectangle? SourceRectangle { get; set; }

        /// <summary>翻转/镜像效果。</summary>
        SpriteEffects SpriteEffects { get; set; }

        /// <summary>渲染配置（材质/采样器/shader 等）。</summary>
        SpriteRenderConfiguration RenderConfiguration { get; set; }

        /// <summary>提交渲染前触发（可用于在最后一刻修改配置）。</summary>
        event SpriteRenderableEventHandler BeforeSubmitRenderCalled;

        /// <summary>提交前的钩子（触发 <see cref="BeforeSubmitRenderCalled"/>）。</summary>
        /// <param name="configuration">当前渲染配置。</param>
        void BeforeSubmitRenderCall(SpriteRenderConfiguration configuration);

        /// <summary>向渲染上下文提交绘制指令（由渲染器在批次内调用）。</summary>
        /// <param name="context">精灵渲染上下文。</param>
        /// <param name="gameTime">当前帧游戏时间。</param>
        void SubmitRenderCall(SpriteRenderContext context, GameTime gameTime);

        /// <summary>设置纹理。</summary>
        /// <param name="texture">新纹理。</param>
        void SetTexture(Texture2D texture);

        /// <summary>设置目标矩形（null = 使用位置/缩放常规变换）。</summary>
        /// <param name="destinationRectangle">目标矩形。</param>
        void SetDestinationRectangle(Rectangle? destinationRectangle);  
    }
}

/// <summary>精灵渲染事件参数，携带提交时的渲染配置。</summary>
public class SpriteRenderableEventArgs : EventArgs 
{
    /// <summary>渲染配置。</summary>
    public SpriteRenderConfiguration Configuration { get; }

    /// <summary>构造事件参数。</summary>
    /// <param name="configuration">渲染配置。</param>
    public SpriteRenderableEventArgs(SpriteRenderConfiguration configuration)
    {
        Configuration = configuration;
    }
}
