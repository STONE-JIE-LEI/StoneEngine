using System;
using System.Collections.Generic;

namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>
    /// 后处理效果集合：后处理链的"注册表"。
    /// <para>
    /// · <b>内置效果</b>：<see cref="Bloom"/> 与 <see cref="ColorGrading"/>
    ///   作为静态快捷属性自动创建（仿 <see cref="RenderLayer"/> 的静态图层），
    ///   新建集合时自动注册；场景/引擎随时通过 <c>PostProcessingEffectCollection.Bloom.Threshold</c>
    ///   这类快捷方式读写参数，实时生效。
    ///   它们是静态单例、与进程同长，因此集合释放时不回收。
    /// </para>
    /// <para>
    /// · <b>自定义效果</b>：继承 <see cref="PostProcessingEffect"/>（或实现
    ///   <see cref="IPostProcessingEffect"/>）后调用 <see cref="Add"/> 注册即可，
    ///   与内置效果走完全相同的执行路径——由 <see cref="Order"/> 决定插在链路何处，
    ///   没有任何内置优先特判。
    /// </para>
    /// <para>
    /// 集合内部按 <see cref="IPostProcessingEffect.Order"/> 升序排序，
    /// 并在注册表变化（Add/Remove/Clear）时使排序缓存失效，渲染帧惰性重建。
    /// </para>
    /// </summary>
    public sealed class PostProcessingEffectCollection
    {
        // ---------- 变更事件（2026-12-02 P1）----------
        // 后处理链的成员变化会改变画面输出；宿主（渲染器/编辑器面板/存档）需要可观测。

        /// <summary>效果被注册后触发。</summary>
        public event EventHandler<PostProcessingEffectEventArgs>? Added;

        /// <summary>效果被移除后触发。</summary>
        public event EventHandler<PostProcessingEffectEventArgs>? Removed;

        /// <summary>自定义效果被批量清除后触发（携带被移除的快照；内置效果保留）。</summary>
        public event EventHandler<PostProcessingEffectsClearedEventArgs>? Cleared;

        // ---------- 内置效果（静态快捷属性，仿 RenderLayer 静态图层）----------
        private static readonly BloomEffect _bloom = new BloomEffect() { IsBuiltIn = true };
        private static readonly ColorGradingEffect _colorGrading = new ColorGradingEffect() { IsBuiltIn = true };

        /// <summary>内置泛光效果（自动注册进每个新建集合；全局单例，参数实时生效）。</summary>
        public static BloomEffect Bloom => _bloom;

        /// <summary>内置调色效果（自动注册进每个新建集合；全局单例，参数实时生效）。</summary>
        public static ColorGradingEffect ColorGrading => _colorGrading;

        private readonly List<PostProcessingEffect> _effects = new List<PostProcessingEffect>();

        // 排序缓存：注册表变化时失效，渲染帧惰性重建（避免每帧 Sort）
        private PostProcessingEffect[] _orderedCache = Array.Empty<PostProcessingEffect>();
        private bool _dirty = true;

        /// <summary>构造集合并自动注册内置效果（Bloom(100) → Color Grading(200)）。</summary>
        public PostProcessingEffectCollection()
        {
            _effects.Add(_bloom);
            _effects.Add(_colorGrading);
        }

        /// <summary>集合内效果总数（含内置）。</summary>
        public int Count => _effects.Count;

        /// <summary>当前按 <see cref="IPostProcessingEffect.Order"/> 升序排列的效果序列（每帧由渲染器读取）。</summary>
        public IReadOnlyList<PostProcessingEffect> Ordered => GetOrdered();

        /// <summary>注册一个自定义效果。重复注册同一实例会被忽略（幂等）。</summary>
        /// <param name="effect">要注册的效果。</param>
        /// <returns>是否真正加入（false = 已存在）。</returns>
        public bool Add(PostProcessingEffect effect)
        {
            if (effect == null) throw new ArgumentNullException(nameof(effect));
            if (_effects.Contains(effect)) return false;
            _effects.Add(effect);
            Invalidate();
            Added?.Invoke(this, new PostProcessingEffectEventArgs(effect));
            return true;
        }

        /// <summary>移除一个效果。内置效果也可移除（关闭某内置效果等价于 <c>Bloom.Enabled = false</c>）。</summary>
        /// <param name="effect">要移除的效果。</param>
        /// <returns>是否移除成功。</returns>
        public bool Remove(PostProcessingEffect effect)
        {
            if (effect == null) return false;
            bool removed = _effects.Remove(effect);
            if (removed)
            {
                Invalidate();
                Removed?.Invoke(this, new PostProcessingEffectEventArgs(effect));
            }
            return removed;
        }

        /// <summary>
        /// 按类型查找已注册的效果（内置或自定义均可）。
        /// </summary>
        /// <typeparam name="T">效果类型。</typeparam>
        /// <returns>找到的效果；未注册时为 null。</returns>
        public T? Get<T>() where T : PostProcessingEffect
        {
            foreach (var e in _effects)
                if (e is T matched) return matched;
            return null;
        }

        /// <summary>是否已注册指定效果。</summary>
        /// <param name="effect">要检查的效果。</param>
        /// <returns>是否已注册。</returns>
        public bool Contains(PostProcessingEffect effect) => _effects.Contains(effect);

        /// <summary>
        /// 效果自身修改了 <see cref="IPostProcessingEffect.Order"/> 后调用，使排序缓存失效。
        /// （Add/Remove 会自动失效；编辑器拖动排序不改变集合成员，需显式通知。）
        /// </summary>
        public void InvalidateOrder() => Invalidate();

        /// <summary>
        /// 移除全部<b>自定义</b>效果（内置效果保留——它们是静态单例，
        /// 移除后再次新建集合仍会自动注册回来；如需临时关闭请直接设 <c>Enabled=false</c>）。
        /// </summary>
        public void ClearCustom()
        {
            // 先取快照再移除，事件才有内容可带
            var removed = new List<PostProcessingEffect>();
            foreach (var e in _effects)
            {
                if (!e.IsBuiltIn) removed.Add(e);
            }
            if (removed.Count == 0) return;

            _effects.RemoveAll(e => !e.IsBuiltIn);
            Invalidate();
            Cleared?.Invoke(this, new PostProcessingEffectsClearedEventArgs(removed));
        }

        /// <summary>
        /// 释放所有<b>自定义</b>效果（从集合摘除并 Dispose）。
        /// 内置效果为静态单例，不在此释放。
        /// </summary>
        public void DisposeCustom()
        {
            for (int i = _effects.Count - 1; i >= 0; i--)
            {
                if (_effects[i].IsBuiltIn) continue;
                var e = _effects[i];
                _effects.RemoveAt(i);
                e.Dispose();
                Removed?.Invoke(this, new PostProcessingEffectEventArgs(e));
            }
            Invalidate();
        }

        /// <summary>取按 Order 升序的排序缓存（惰性重建）。</summary>
        /// <returns>排序后的效果数组。</returns>
        private IReadOnlyList<PostProcessingEffect> GetOrdered()
        {
            if (_dirty)
            {
                _orderedCache = _effects.ToArray();
                Array.Sort(_orderedCache, static (a, b) => a.Order.CompareTo(b.Order));
                _dirty = false;
            }
            return _orderedCache;
        }

        private void Invalidate() => _dirty = true;
    }
}

namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>后处理效果增删事件参数。</summary>
    public sealed class PostProcessingEffectEventArgs : EventArgs
    {
        /// <summary>相关效果实例。</summary>
        public PostProcessingEffect Effect { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="effect">相关效果。</param>
        public PostProcessingEffectEventArgs(PostProcessingEffect effect) => Effect = effect;
    }

    /// <summary>自定义效果批量清除事件参数（携带被移除的实例快照）。</summary>
    public sealed class PostProcessingEffectsClearedEventArgs : EventArgs
    {
        /// <summary>被移除的自定义效果（快照）。</summary>
        public IReadOnlyList<PostProcessingEffect> Removed { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="removed">被移除的效果快照。</param>
        public PostProcessingEffectsClearedEventArgs(IReadOnlyList<PostProcessingEffect> removed) => Removed = removed;
    }
}
