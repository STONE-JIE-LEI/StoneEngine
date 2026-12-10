using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;
using System;

namespace StoneEngine.GUI
{
    /// <summary>
    /// UI 文本渲染对象：继承 <see cref="TextRenderable"/> 的全部渲染逻辑，
    /// 额外实现 <see cref="ITextRenderable"/> 接口（IRenderable 占位 + ITransform2D 简化），
    /// 供 UI 文本控件内部组合使用。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 设计动机：UI 文本控件（Label、Button 等）继承自 <see cref="Control"/>，
    /// 无法同时继承 <see cref="TextRenderable"/>（C# 单继承）。
    /// 因此控件内部持有本类实例（<c>internal</c> 修饰，不暴露给外部），
    /// 通过属性委托设置文本内容/样式，通过 <see cref="TextRenderer.Render(ITextRenderable, GameTime, IRenderInfo)"/> 渲染。
    /// </para>
    /// <para>
    /// 世界变换策略：UI 无父节点变换，<see cref="TextRenderable.SyncWorldTransform"/> 将 World = Local。
    /// <see cref="BeforeSubmitRenderCall"/> 自动调用 SyncWorldTransform，
    /// 控件只需设置 <see cref="TextRenderable.Position"/> 即可。
    /// </para>
    /// <para>
    /// 富文本扩展：未来 RichTextBox 可在控件内部实现
    /// <c>class RichTextRenderable : UITextRenderable</c>，
    /// override <see cref="TextRenderable.SubmitRenderCall"/> 实现富文本绘制逻辑。
    /// </para>
    /// </remarks>
    internal class UITextRenderable : TextRenderable, ITextRenderable
    {
        // ==================== IRenderable<IRenderer> 占位实现 ====================
        // UI 文本控件不参与 RenderManager 的收集/排序流程，
        // 这些成员仅为满足接口契约，由控件自己在 Draw 中直接调用 TextRenderer.Render。

        private RenderLayer _layer = RenderLayer.UI;
        private int _order = 0;
        private float _depth = 0f;
        private bool _visible = true;

        public RenderLayer Layer
        {
            get => _layer;
            set
            {
                _layer = value;
                OnRenderLayerChanged(this, EventArgs.Empty);
            }
        }

        public int Order
        {
            get => _order;
            set
            {
                _order = value;
                OnRenderOrderChanged(this, EventArgs.Empty);
            }
        }

        public new float Depth
        {
            get => _depth;
            set
            {
                _depth = value;
                OnRenderDepthChanged(this, EventArgs.Empty);
            }
        }

        public bool Visible
        {
            get => _visible;
            set
            {
                _visible = value;
                OnVisableChanged(this, EventArgs.Empty);
            }
        }

        public Type GetMatchRendererType() => typeof(TextRenderer);

        public event EventHandler<EventArgs> RenderLayerChanged;
        public event EventHandler<EventArgs> RenderOrderChanged;
        public event EventHandler<EventArgs> RenderDepthChanged;
        public event EventHandler<EventArgs> VisableChanged;

        protected virtual void OnRenderLayerChanged(object sender, EventArgs e)
            => RenderLayerChanged?.Invoke(sender, e);

        protected virtual void OnRenderOrderChanged(object sender, EventArgs e)
            => RenderOrderChanged?.Invoke(sender, e);

        protected virtual void OnRenderDepthChanged(object sender, EventArgs e)
            => RenderDepthChanged?.Invoke(sender, e);

        protected virtual void OnVisableChanged(object sender, EventArgs e)
            => VisableChanged?.Invoke(sender, e);

        // ==================== ITransform2DRenderable ====================
        // Position/Scale/Rotation 已由 TextRenderable 提供（get; set;）。
        // WorldPosition/WorldRotation/WorldScale 已由 TextRenderable 提供（get; set;）。
        // ITransform2DRenderable 要求 World* 为只读 get，TextRenderable 的 get; set; 满足契约。

        // ==================== 渲染回调 ====================

        /// <summary>
        /// 重写：先同步世界变换（World = Local），再触发事件。
        /// </summary>
        public override void BeforeSubmitRenderCall(TextRenderConfiguration configuration)
        {
            SyncWorldTransform();
            base.BeforeSubmitRenderCall(configuration);
        }
    }
}
