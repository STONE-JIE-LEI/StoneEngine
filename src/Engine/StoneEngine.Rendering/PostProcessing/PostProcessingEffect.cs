using System;

namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>
    /// 后处理效果基类：用户自定义效果继承本类后，注册进
    /// <see cref="PostProcessingEffectCollection"/> 即可参与后处理链，
    /// 与内置效果（Bloom / Color Grading）享有完全相同的待遇。
    /// <para>
    /// 只需做三件事：
    /// <list type="number">
    /// <item>在构造函数里调用 <c>base(name, order)</c> 指定名称与渲染顺序；</item>
    /// <item>重写 <see cref="OnLoad"/> 加载自己的着色器 / 创建中间 RT（只会在首次渲染前调用一次）；</item>
    /// <item>重写 <see cref="Render"/> 完成一次全屏变换（Source → Destination）。</item>
    /// </list>
    /// 若持有非托管资源（Effect / RenderTarget2D），重写 <see cref="Dispose(bool)"/> 释放。
    /// </para>
    /// <para>
    /// 全屏 Pass 的标准写法（SpriteBatch 提供顶点着色器，自定义 .fx 只写像素着色器）：
    /// <code><![CDATA[
    /// context.GraphicsDevice.SetRenderTarget(context.Destination);
    /// _effect.CurrentTechnique = _effect.Techniques["MyTech"];
    /// context.SpriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
    ///     SamplerState.LinearClamp, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, _effect);
    /// context.SpriteBatch.Draw(context.Source, context.Bounds, Color.White);
    /// context.SpriteBatch.End();
    /// ]]></code>
    /// </para>
    /// </summary>
    public abstract class PostProcessingEffect : IPostProcessingEffect
    {
        private bool _loaded;

        /// <summary>效果名（调试/诊断显示用）。</summary>
        public string Name { get; }

        /// <summary>是否启用。禁用时渲染器完全跳过本效果（开销为零）。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>渲染顺序（升序执行，越小越先跑）。</summary>
        public int Order { get; set; }

        /// <summary>当前是否需要执行。默认等于 <see cref="Enabled"/>；派生类可追加自身条件。</summary>
        public virtual bool CanApply => Enabled;

        /// <summary>
        /// 是否为内置效果。内置效果是
        /// <see cref="PostProcessingEffectCollection"/> 上的静态单例（仿 <see cref="RenderLayer"/>），
        /// 生命周期与进程同长，因此集合 Dispose 时<b>不会</b>释放它们。
        /// 用户自定义效果为 false，由集合负责释放。
        /// </summary>
        internal bool IsBuiltIn { get; set; }

        /// <param name="name">效果名。</param>
        /// <param name="order">渲染顺序（升序）。</param>
        protected PostProcessingEffect(string name, int order)
        {
            Name = name;
            Order = order;
        }

        /// <summary>
        /// 首次渲染前调用一次（幂等，由渲染器驱动）：加载着色器、创建中间 RT 等一次性准备。
        /// 上下文已提供 <see cref="PostProcessingContext.Game"/> 与
        /// <see cref="PostProcessingContext.GraphicsDevice"/>。
        /// </summary>
        /// <param name="context">后处理上下文。</param>
        public void OnLoad(PostProcessingContext context)
        {
            if (_loaded) return;
            _loaded = true;
            OnLoadCore(context);
        }

        /// <summary>派生类在此完成一次性资源准备（由 <see cref="OnLoad"/> 保证只执行一次）。</summary>
        /// <param name="context">后处理上下文。</param>
        protected virtual void OnLoadCore(PostProcessingContext context) { }

        /// <summary>执行一次效果：读 <see cref="PostProcessingContext.Source"/>，写入 <see cref="PostProcessingContext.Destination"/>。</summary>
        /// <param name="context">后处理上下文。</param>
        public abstract void Render(PostProcessingContext context);

        /// <summary>释放本效果持有的资源。</summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>派生类重写以释放 Effect / RenderTarget2D 等资源。</summary>
        /// <param name="disposing">是否释放托管资源。</param>
        protected virtual void Dispose(bool disposing) { }

        /// <summary>诊断显示。</summary>
        /// <returns>效果名。</returns>
        public override string ToString() => Name;
    }
}
