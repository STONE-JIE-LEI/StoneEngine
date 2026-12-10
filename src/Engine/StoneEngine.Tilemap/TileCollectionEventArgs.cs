using System;
using System.Collections.Generic;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// 瓦片集合变更事件的通用参数：元素被插入或移除。
    /// 供 <see cref="TilesetCollection"/> / <see cref="TileLayerCollection"/> 共用，
    /// 避免为每个集合各写一套同构的事件参数类型。
    /// </summary>
    /// <typeparam name="T">集合元素类型（引用类型）。</typeparam>
    public sealed class TileCollectionItemEventArgs<T> : EventArgs where T : class
    {
        /// <summary>元素所在索引（插入后 / 移除前的位置）。</summary>
        public int Index { get; }

        /// <summary>被插入或被移除的元素。</summary>
        public T Item { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="index">元素索引。</param>
        /// <param name="item">元素。</param>
        public TileCollectionItemEventArgs(int index, T item)
        {
            Index = index;
            Item = item ?? throw new ArgumentNullException(nameof(item));
        }
    }

    /// <summary>
    /// 瓦片集合变更事件的通用参数：索引位上的元素被替换。
    /// </summary>
    /// <typeparam name="T">集合元素类型（引用类型）。</typeparam>
    public sealed class TileCollectionItemReplacedEventArgs<T> : EventArgs where T : class
    {
        /// <summary>被替换的索引。</summary>
        public int Index { get; }

        /// <summary>替换前的元素。</summary>
        public T? OldItem { get; }

        /// <summary>替换后的元素。</summary>
        public T NewItem { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="index">索引。</param>
        /// <param name="oldItem">替换前的元素。</param>
        /// <param name="newItem">替换后的元素。</param>
        public TileCollectionItemReplacedEventArgs(int index, T? oldItem, T newItem)
        {
            Index = index;
            OldItem = oldItem;
            NewItem = newItem ?? throw new ArgumentNullException(nameof(newItem));
        }
    }

    /// <summary>
    /// 瓦片集合变更事件的通用参数：元素在集合内移动了位置。
    /// </summary>
    /// <typeparam name="T">集合元素类型（引用类型）。</typeparam>
    public sealed class TileCollectionItemMovedEventArgs<T> : EventArgs where T : class
    {
        /// <summary>原索引。</summary>
        public int FromIndex { get; }

        /// <summary>目标索引。</summary>
        public int ToIndex { get; }

        /// <summary>被移动的元素。</summary>
        public T Item { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="fromIndex">原索引。</param>
        /// <param name="toIndex">目标索引。</param>
        /// <param name="item">被移动的元素。</param>
        public TileCollectionItemMovedEventArgs(int fromIndex, int toIndex, T item)
        {
            FromIndex = fromIndex;
            ToIndex = toIndex;
            Item = item ?? throw new ArgumentNullException(nameof(item));
        }
    }

    /// <summary>
    /// 瓦片集合变更事件的通用参数：集合被清空。
    /// </summary>
    /// <typeparam name="T">集合元素类型（引用类型）。</typeparam>
    public sealed class TileCollectionItemsEventArgs<T> : EventArgs where T : class
    {
        /// <summary>被清空前的元素快照（保持原顺序）。</summary>
        public IReadOnlyList<T> Items { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="items">清空前的元素快照。</param>
        public TileCollectionItemsEventArgs(IReadOnlyList<T> items)
        {
            Items = items ?? throw new ArgumentNullException(nameof(items));
        }
    }
}
