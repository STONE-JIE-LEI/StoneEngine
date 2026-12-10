using StoneEngine.Components;
using StoneEngine.Core;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 可渲染组件抽象基类：把 <see cref="IRenderable{T}"/> 契约与 <see cref="Component"/> 生命周期结合。
    /// 子类（Sprite/Text/Light 组件）继承后自动获得图层/排序/深度/可见性属性与变更事件，
    /// 并由 <see cref="IRenderer"/> 按 <see cref="GetMatchRendererType"/> 匹配渲染。
    /// </summary>
    /// <typeparam name="T">匹配的渲染器类型（<see cref="IRenderer"/>）。</typeparam>
    public abstract class RenderableComponent<T> : Component, IRenderable<T>, IRenderableState where T : IRenderer
    {
        private RenderLayer _layer;
        private int _order;
        private float _depth;
        private bool _visible;

        /// <summary>
        /// 构造可渲染组件：订阅自身 <see cref="Component.EnabledChanged"/>，
        /// 使组件被禁用时渲染收集失效、下一帧重收集后不再参与绘制（与节点级 Enabled 行为一致）。
        /// </summary>
        public RenderableComponent()
        {
            EnabledChanged += (s, e) => (MountNode?.OwnerScene?.Game.RenderManager as IMarkableInvalidate)?.Invalidate();
        }

        /// <summary>所属渲染图层。</summary>
        [SceneProperty(Category = "Rendering", Label = "图层")]
        public RenderLayer Layer
        {
            get { return _layer; }
            set
            {
                // ★ 等值早退：属性同步/动画代码常"每帧赋一次"，若不做比较，每次赋值都会让渲染收集
                //   失效 ⇒ 每帧全场重收集（排序 + 分桶），大场景直接掉帧。语义上"变化才通知"也更正确。
                if (ReferenceEquals(_layer, value)) return;
                _layer = value;
                OnRenderLayerChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>层内排序值。</summary>
        [SceneProperty(Category = "Rendering", Label = "排序", Min = 0f, Step = 0.1f)]
        public int Order
        {
            get { return _order; }
            set
            {
                if (_order == value) return;   // 等值早退（同上）
                _order = value;
                OnRenderOrderChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>深度值。</summary>
        [SceneProperty(Category = "Rendering", Label = "深度", Min = 0f, Step = 0.1f)]
        public float Depth
        {
            get { return _depth; }
            set
            {
                if (_depth.Equals(value)) return;   // 等值早退（NaN 也视为不变）
                _depth = value;
                OnRenderDepthChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>是否可见。</summary>
        [SceneProperty(Category = "Rendering", Label = "可见")]
        public bool Visible
        {
            get { return _visible; }
            set
            {
                if (_visible == value) return;   // 等值早退（同上）
                _visible = value;
                OnVisableChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>图层变化时触发。</summary>
        public event EventHandler<EventArgs> RenderLayerChanged;

        /// <summary>排序变化时触发。</summary>
        public event EventHandler<EventArgs> RenderOrderChanged;

        /// <summary>深度变化时触发。</summary>
        public event EventHandler<EventArgs> RenderDepthChanged;

        /// <summary>可见性变化时触发。</summary>
        public event EventHandler<EventArgs> VisableChanged;

        /// <summary>获取匹配渲染器类型（默认 <typeparamref name="T"/>）。</summary>
        /// <returns>渲染器类型。</returns>
        public virtual Type GetMatchRendererType()
        {
            return typeof(T);
        }

        /// <summary>触发 <see cref="RenderLayerChanged"/>。</summary>
        protected internal virtual void OnRenderLayerChanged(object sender, EventArgs e) 
        {
            (MountNode?.OwnerScene?.Game.RenderManager as IMarkableInvalidate)?.Invalidate();
            RenderLayerChanged?.Invoke(sender, e);
        }

        /// <summary>触发 <see cref="RenderOrderChanged"/>。</summary>
        protected internal virtual void OnRenderOrderChanged(object sender, EventArgs e) 
        {
            (MountNode?.OwnerScene?.Game.RenderManager as IMarkableInvalidate)?.Invalidate();
            RenderOrderChanged?.Invoke(sender, e);
        }

        /// <summary>触发 <see cref="RenderDepthChanged"/>。</summary>
        protected internal virtual void OnRenderDepthChanged(object sender, EventArgs e) 
        {
            (MountNode?.OwnerScene?.Game.RenderManager as IMarkableInvalidate)?.Invalidate();
            RenderDepthChanged?.Invoke(sender, e);
        }

        /// <summary>触发 <see cref="VisableChanged"/>，并使渲染收集失效以便下一帧重收集。</summary>
        protected internal virtual void OnVisableChanged(object sender, EventArgs e)
        {
            (MountNode?.OwnerScene?.Game.RenderManager as IMarkableInvalidate)?.Invalidate();
            VisableChanged?.Invoke(sender, e);
        }
    }
}
