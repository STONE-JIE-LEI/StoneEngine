namespace StoneEngine.Rendering
{
    /// <summary>
    /// 可渲染组件的<b>公共状态</b>契约（非泛型）：暴露图层 / 排序 / 深度 / 可见性。
    /// <para>
    /// 存在意义：<see cref="RenderableComponent{T}"/> 是泛型的且 T 不协变
    /// （<c>RenderableComponent&lt;SpriteRenderer&gt;</c> 无法转换为 <c>RenderableComponent&lt;IRenderer&gt;</c>），
    /// 导致存档参与者无法用统一泛型基类处理这些公共字段。
    /// 本接口提供一个<b>与泛型参数无关</b>的视图，供存档参与者等横切逻辑使用。
    /// </para>
    /// </summary>
    public interface IRenderableState
    {
        /// <summary>所属渲染图层。</summary>
        RenderLayer Layer { get; set; }

        /// <summary>层内排序值。</summary>
        int Order { get; set; }

        /// <summary>深度值。</summary>
        float Depth { get; set; }

        /// <summary>是否可见。</summary>
        bool Visible { get; set; }
    }
}
