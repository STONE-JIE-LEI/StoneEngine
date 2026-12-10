using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StoneEngine.Core
{
    /// <summary>集合新增元素时的事件参数。</summary>
    /// <typeparam name="T">元素类型。</typeparam>
    public sealed class EngineCollectionChangedEventArgs<T> : EventArgs
    {
        /// <summary>元素在集合中的下标。</summary>
        public int Index { get; }

        /// <summary>相关元素。</summary>
        public T Item { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="index">下标。</param>
        /// <param name="item">元素。</param>
        public EngineCollectionChangedEventArgs(int index, T item)
        {
            Index = index;
            Item = item;
        }
    }

    /// <summary>集合替换元素时的事件参数。</summary>
    /// <typeparam name="T">元素类型。</typeparam>
    public sealed class EngineCollectionReplacedEventArgs<T> : EventArgs
    {
        /// <summary>被替换元素的下标。</summary>
        public int Index { get; }

        /// <summary>旧元素（可能为 null）。</summary>
        public T? OldItem { get; }

        /// <summary>新元素。</summary>
        public T NewItem { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="index">下标。</param>
        /// <param name="oldItem">旧元素。</param>
        /// <param name="newItem">新元素。</param>
        public EngineCollectionReplacedEventArgs(int index, T? oldItem, T newItem)
        {
            Index = index;
            OldItem = oldItem;
            NewItem = newItem;
        }
    }

    /// <summary>集合清空时的事件参数（携带清空前的快照）。</summary>
    /// <typeparam name="T">元素类型。</typeparam>
    public sealed class EngineCollectionClearedEventArgs<T> : EventArgs
    {
        /// <summary>清空前的元素快照。</summary>
        public IReadOnlyList<T> Removed { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="removed">清空前的元素快照。</param>
        public EngineCollectionClearedEventArgs(IReadOnlyList<T> removed) => Removed = removed;
    }

    /// <summary>
    /// <b>引擎数据集合基类</b>：把「集合规范」的三条需求做成默认实现。
    /// <para>
    /// 规范（见 <c>docs/COLLECTION-ACCESS.md</c>）：引擎自实现的集合只要满足
    /// <b>任一条</b>（变更可订阅 / 需要控制操作流程 / 需对外安全封装），就应当使用专用集合类型，
    /// 而不是裸 <c>List&lt;T&gt;</c>。继承本基类即自动满足第 1 条（<c>Added / Removed / Replaced / Cleared</c> 事件）。
    /// </para>
    /// <para>
    /// <b>第 2 条（控制流程）</b>由子类覆写 <see cref="ValidateInsert"/> / <see cref="ValidateRemove"/>
    /// 或直接覆写四个 <c>*Item*</c> 钩子实现（例如去重、级联同步、拒绝非法元素）。
    /// </para>
    /// <para>
    /// <b>第 3 条（对外安全封装）</b>不在本类职责内：由宿主把集合属性设为 <c>internal</c>，
    /// 对外只暴露只读快照或静态/实例语义方法。
    /// </para>
    /// <para>
    /// ★ 现有集合（<c>NodeCollection</c> / <c>ComponentCollection</c> / <c>TileLayerCollection</c> …）
    /// 已有自己的事件类型与订阅方，<b>不强制迁移</b>；新建集合优先继承本类。
    /// </para>
    /// </summary>
    /// <typeparam name="T">元素类型。</typeparam>
    public abstract class EngineCollection<T> : Collection<T>
    {
        /// <summary>元素被加入后触发（下标对应当前集合位置）。</summary>
        public event EventHandler<EngineCollectionChangedEventArgs<T>>? Added;

        /// <summary>元素被移除后触发。</summary>
        public event EventHandler<EngineCollectionChangedEventArgs<T>>? Removed;

        /// <summary>元素被替换后触发。</summary>
        public event EventHandler<EngineCollectionReplacedEventArgs<T>>? Replaced;

        /// <summary>集合被清空后触发（携带清空前的快照）。</summary>
        public event EventHandler<EngineCollectionClearedEventArgs<T>>? Cleared;

        /// <summary>插入前校验。默认放行；校验失败应抛异常（集合不会被修改）。</summary>
        /// <param name="item">待插入元素。</param>
        protected virtual void ValidateInsert(T item) { }

        /// <summary>移除前校验。默认放行；校验失败应抛异常或由子类决定静默忽略。</summary>
        /// <param name="index">下标。</param>
        /// <param name="item">待移除元素。</param>
        protected virtual void ValidateRemove(int index, T item) { }

        /// <summary>替换前校验。默认放行。</summary>
        /// <param name="index">下标。</param>
        /// <param name="oldItem">旧元素。</param>
        /// <param name="newItem">新元素。</param>
        protected virtual void ValidateReplace(int index, T? oldItem, T newItem) { }

        /// <inheritdoc />
        protected override void InsertItem(int index, T item)
        {
            ValidateInsert(item);
            base.InsertItem(index, item);
            Added?.Invoke(this, new EngineCollectionChangedEventArgs<T>(index, item));
        }

        /// <inheritdoc />
        protected override void RemoveItem(int index)
        {
            if (index < 0 || index >= Count) return;
            T item = Items[index];
            ValidateRemove(index, item);
            base.RemoveItem(index);
            Removed?.Invoke(this, new EngineCollectionChangedEventArgs<T>(index, item));
        }

        /// <inheritdoc />
        protected override void SetItem(int index, T item)
        {
            T? old = (index >= 0 && index < Count) ? Items[index] : default;
            ValidateReplace(index, old, item);
            base.SetItem(index, item);
            Replaced?.Invoke(this, new EngineCollectionReplacedEventArgs<T>(index, old, item));
        }

        /// <inheritdoc />
        protected override void ClearItems()
        {
            if (Count == 0) return;
            var snapshot = new List<T>(Items);
            base.ClearItems();
            Cleared?.Invoke(this, new EngineCollectionClearedEventArgs<T>(snapshot));
        }
    }
}
