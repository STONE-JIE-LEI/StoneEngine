using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>
    /// 后处理效果接口：后处理管线中的最小可组合单元。
    /// <para>
    /// 一个"后处理效果"= 一次（或若干次）全屏 Pass，把 <see cref="PostProcessingContext.Source"/>
    /// 变换后写入 <see cref="PostProcessingContext.Destination"/>。
    /// 效果<b>自持全部状态</b>：配置参数、开关（<see cref="Enabled"/>）、
    /// 渲染顺序（<see cref="Order"/>）、自己的着色器与中间 RT（在 <see cref="OnLoad"/> 里创建）。
    /// </para>
    /// <para>
    /// <see cref="PostProcessingRenderer"/> 不认识任何具体效果，只按 <see cref="Order"/> 升序
    /// 依次把上一个效果的输出喂给下一个效果。内置效果（Bloom / Color Grading）与用户自定义效果
    /// 走完全相同的路径，不存在"越级"特判。
    /// </para>
    /// </summary>
    public interface IPostProcessingEffect : IDisposable
    {
        /// <summary>效果名（调试/诊断显示用）。</summary>
        string Name { get; }

        /// <summary>是否启用。禁用时渲染器完全跳过该效果（其开销为零）。</summary>
        bool Enabled { get; set; }

        /// <summary>
        /// 渲染顺序（升序执行，值越小越先跑）。
        /// 例如 Bloom(100) 先叠加泛光，Color Grading(200) 再对结果调色。
        /// 自定义效果可通过设置该值插入链路的任意位置。
        /// </summary>
        int Order { get; set; }

        /// <summary>
        /// 当前是否真的需要执行。基类默认等于 <see cref="Enabled"/>；
        /// 派生类可追加自身条件（例如依赖的输入纹理尚未就绪时返回 false）。
        /// </summary>
        bool CanApply { get; }

        /// <summary>
        /// 首次渲染前由渲染器调用一次（幂等）：用于加载着色器、创建中间 RT 等一次性准备工作。
        /// </summary>
        /// <param name="context">后处理上下文（提供 Game / GraphicsDevice / SpriteBatch）。</param>
        void OnLoad(PostProcessingContext context);

        /// <summary>执行一次效果：读 <see cref="PostProcessingContext.Source"/>，写入 <see cref="PostProcessingContext.Destination"/>。</summary>
        /// <param name="context">后处理上下文。</param>
        void Render(PostProcessingContext context);
    }
}
