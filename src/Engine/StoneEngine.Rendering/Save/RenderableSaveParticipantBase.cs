using StoneEngine.Core;
using System;

namespace StoneEngine.Rendering.Save
{
    /// <summary>
    /// 可渲染组件公共字段的存档参与者基类：统一处理
    /// <see cref="IRenderableState.Layer"/> / <c>Order</c> / <c>Depth</c> / <c>Visible</c>。
    /// <para>
    /// 子类只需实现 <see cref="SaveTypeKey"/> / <see cref="SaveOrder"/> / <see cref="TargetType"/>
    /// 与 <see cref="WriteSpecific"/> / <see cref="ReadSpecific"/>，专注自身特有视觉字段。
    /// </para>
    /// <para>
    /// 约束走 <see cref="IRenderableState"/> 而非泛型 <c>RenderableComponent&lt;T&gt;</c>——
    /// 后者因泛型不变性无法统一（<c>RenderableComponent&lt;SpriteRenderer&gt;</c> 不是
    /// <c>RenderableComponent&lt;IRenderer&gt;</c>）。<see cref="IRenderableState"/> 由
    /// <c>RenderableComponent&lt;T&gt;</c> 实现，故任意具体渲染组件均可经此接口统一处理。
    /// </para>
    /// <para>
    /// 负载布局（固定前缀，便于统一演进）：
    /// <code>byte LocalVersion | string LayerName | int Order | float Depth | bool Visible | ...子类字段</code>
    /// </para>
    /// <para>
    /// <b>图层按名序列化</b>：<see cref="RenderLayer"/> 是<b>类</b>（非枚举），其静态实例
    /// （Background/Default/Foreground/Lighting/PostProcessing/UI）承载 Name+Order+ProcessMode。
    /// 按 <see cref="RenderLayer.Name"/> 写出、加载时经 <see cref="ResolveLayer"/> 还原为已知静态实例；
    /// 名称未知时回退到 <see cref="RenderLayer.Default"/>（跨版本前向兼容）。
    /// </para>
    /// </summary>
    /// <typeparam name="TComponent">目标可渲染组件类型（须实现 <see cref="IRenderableState"/>）。</typeparam>
    public abstract class RenderableSaveParticipantBase<TComponent> : SaveParticipantBase
        where TComponent : class, IRenderableState
    {
        /// <summary>本参与者负载的局部版本号。</summary>
        protected const byte LocalVersion = 1;

        /// <inheritdoc />
        public override Type TargetType => typeof(TComponent);

        /// <summary>
        /// 序列化顺序，默认 100（几何/渲染层）。
        /// 位于 <c>Transform</c>（0）之后，保证读取时变换已就绪。
        /// </summary>
        public override int SaveOrder => 100;

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var c = (TComponent)target;
            writer.Write(LocalVersion);
            writer.Write(c.Layer?.Name ?? RenderLayer.Default.Name);
            writer.Write(c.Order);
            writer.Write(c.Depth);
            writer.Write(c.Visible);
            WriteSpecific(c, writer, context);
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            var c = (TComponent)target;
            reader.ReadByte();   // LocalVersion（预留：未来按版本分支）
            c.Layer = ResolveLayer(reader.ReadString());
            c.Order = reader.ReadInt32();
            c.Depth = reader.ReadFloat();
            c.Visible = reader.ReadBool();
            ReadSpecific(c, reader, context);
        }

        /// <summary>
        /// 按名称解析 <see cref="RenderLayer"/> 静态实例。未知名回退 <see cref="RenderLayer.Default"/>。
        /// <para>
        /// 说明：自定义图层（<c>new RenderLayer(name, order)</c>）不在静态表内，此处会回退到 Default——
        /// 这属于可接受的降级：图层本身由场景代码在骨架阶段重建，存档只承载"引用哪一层"的语义。
        /// </para>
        /// </summary>
        /// <param name="name">写出的图层名。</param>
        protected static RenderLayer ResolveLayer(string? name)
        {
            if (string.IsNullOrEmpty(name)) return RenderLayer.Default;
            if (name == RenderLayer.Background.Name) return RenderLayer.Background;
            if (name == RenderLayer.Default.Name) return RenderLayer.Default;
            if (name == RenderLayer.Foreground.Name) return RenderLayer.Foreground;
            if (name == RenderLayer.Lighting.Name) return RenderLayer.Lighting;
            if (name == RenderLayer.PostProcessing.Name) return RenderLayer.PostProcessing;
            if (name == RenderLayer.UI.Name) return RenderLayer.UI;
            return RenderLayer.Default;
        }

        /// <summary>写出子类特有字段。</summary>
        /// <param name="component">目标组件。</param>
        /// <param name="writer">写入器。</param>
        /// <param name="context">存档上下文。</param>
        protected abstract void WriteSpecific(TComponent component, ISaveWriter writer, SaveContext context);

        /// <summary>读入子类特有字段。</summary>
        /// <param name="component">目标组件。</param>
        /// <param name="reader">读取器。</param>
        /// <param name="context">存档上下文。</param>
        protected abstract void ReadSpecific(TComponent component, ISaveReader reader, SaveContext context);
    }
}
