using System;
using System.Collections.Generic;

namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>
    /// <b>PostProcessingRenderer 的集合访问分类</b>（partial）：后处理链的读取与增删。
    /// <para>
    /// 2026-12-02（P1）起 <c>Effects</c> 为 <c>internal</c>：后处理链顺序即画面加工顺序，
    /// 直接暴露集合会让外部绕过排序缓存失效（<c>_dirty</c>），导致新效果在当帧不生效或顺序错乱。
    /// </para>
    /// <para>
    /// 本类的增删方法内部调用 <see cref="PostProcessingEffectCollection.Add"/> /
    /// <see cref="PostProcessingEffectCollection.Remove"/> —— 它们负责去重、排序缓存失效与
    /// <c>Added/Removed</c> 事件，因此外部走这里与引擎内部效果一致。
    /// </para>
    /// </summary>
    public partial class PostProcessingRenderer
    {
        /// <summary>当前后处理链（<b>快照</b>，已按 <c>Order</c> 升序）。</summary>
        public IReadOnlyList<PostProcessingEffect> GetEffects() => Effects.Ordered;

        /// <summary>按类型取已注册的效果（内置或自定义）；未注册返回 null。</summary>
        public T? GetEffect<T>() where T : PostProcessingEffect => Effects.Get<T>();

        /// <summary>注册一个自定义效果。重复注册同一实例返回 false（幂等）。</summary>
        /// <param name="effect">要注册的效果。</param>
        public bool AddEffect(PostProcessingEffect effect) => Effects.Add(effect);

        /// <summary>移除一个效果（内置效果也可移除）。返回是否真的移除。</summary>
        /// <param name="effect">要移除的效果。</param>
        public bool RemoveEffect(PostProcessingEffect effect) => Effects.Remove(effect);

        /// <summary>移除全部<b>自定义</b>效果（内置 Bloom / ColorGrading 保留）。</summary>
        public void ClearCustomEffects() => Effects.ClearCustom();
    }
}
