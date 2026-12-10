using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// 运行期瓦片图层集合。
    /// <para>
    /// 在 <see cref="Collection{T}"/> 之上补齐三类能力，使 <see cref="TileMap"/> 不再需要手工维护并行状态：
    /// <list type="bullet">
    /// <item>变更通知：重写插入/移除/替换/清空，抛出 <c>ItemAdded</c> / <c>ItemRemoved</c> /
    ///       <c>ItemReplaced</c> / <c>Cleared</c>；<see cref="Move"/> 单独抛 <c>ItemMoved</c>
    ///       （直接操作底层列表，不会退化成"移除 + 插入"两条通知）。</item>
    /// <item>查询：<see cref="FindByName"/> / <see cref="GetByMask(TileLayerMask)"/> /
    ///       <see cref="FindFirstByMask(TileLayerMask)"/> / <see cref="IndexOfName"/>。</item>
    /// <item>重排与批量：<see cref="Move"/> / <see cref="Sort(Comparison{TileLayer})"/> / <see cref="AddRange"/>。</item>
    /// </list>
    /// </para>
    /// <para>集合中元素顺序即渲染顺序（后者覆盖前者）。</para>
    /// </summary>
    public class TileLayerCollection : Collection<TileLayer>
    {
        /// <summary>图层被插入后触发。</summary>
        public event EventHandler<TileCollectionItemEventArgs<TileLayer>>? ItemAdded;

        /// <summary>图层被移除后触发。</summary>
        public event EventHandler<TileCollectionItemEventArgs<TileLayer>>? ItemRemoved;

        /// <summary>索引位上的图层被替换后触发。</summary>
        public event EventHandler<TileCollectionItemReplacedEventArgs<TileLayer>>? ItemReplaced;

        /// <summary>图层在集合内移动位置后触发。</summary>
        public event EventHandler<TileCollectionItemMovedEventArgs<TileLayer>>? ItemMoved;

        /// <summary>集合被清空后触发（携带清空前的快照）。</summary>
        public event EventHandler<TileCollectionItemsEventArgs<TileLayer>>? Cleared;

        /// <summary>插入图层（重写以抛出变更通知）。</summary>
        /// <param name="index">插入索引。</param>
        /// <param name="item">图层。</param>
        protected override void InsertItem(int index, TileLayer item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            base.InsertItem(index, item);
            ItemAdded?.Invoke(this, new TileCollectionItemEventArgs<TileLayer>(index, item));
        }

        /// <summary>替换索引位上的图层（重写以抛出变更通知）。</summary>
        /// <param name="index">索引。</param>
        /// <param name="item">新图层。</param>
        protected override void SetItem(int index, TileLayer item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            var old = (index >= 0 && index < Count) ? Items[index] : null;
            base.SetItem(index, item);
            ItemReplaced?.Invoke(this, new TileCollectionItemReplacedEventArgs<TileLayer>(index, old, item));
        }

        /// <summary>移除索引位上的图层（重写以抛出变更通知）。</summary>
        /// <param name="index">索引。</param>
        protected override void RemoveItem(int index)
        {
            if (index < 0 || index >= Count) return;
            var old = Items[index];
            base.RemoveItem(index);
            if (old != null)
                ItemRemoved?.Invoke(this, new TileCollectionItemEventArgs<TileLayer>(index, old));
        }

        /// <summary>清空集合（重写以抛出变更通知）。</summary>
        protected override void ClearItems()
        {
            if (Count == 0) return;
            var snapshot = new List<TileLayer>(Items);
            base.ClearItems();
            Cleared?.Invoke(this, new TileCollectionItemsEventArgs<TileLayer>(snapshot));
        }

        // ============ 查询 ============

        /// <summary>按图层名查找（区分大小写，返回首个匹配）。</summary>
        /// <param name="name">图层名。</param>
        /// <returns>匹配的图层；无匹配返回 null。</returns>
        public TileLayer? FindByName(string name)
        {
            if (name == null) return null;
            for (int i = 0; i < Count; i++)
            {
                var layer = Items[i];
                if (layer != null && string.Equals(layer.Data.Name, name, StringComparison.Ordinal))
                    return layer;
            }
            return null;
        }

        /// <summary>按图层名查找索引。</summary>
        /// <param name="name">图层名。</param>
        /// <returns>图层索引；无匹配返回 -1。</returns>
        public int IndexOfName(string name)
        {
            if (name == null) return -1;
            for (int i = 0; i < Count; i++)
            {
                var layer = Items[i];
                if (layer != null && string.Equals(layer.Data.Name, name, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        /// <summary>获取所有包含指定掩码中任一位的图层（按运行期 <see cref="TileLayer.Mask"/> 判定）。</summary>
        /// <param name="mask">掩码（多位的与判断：命中任一位即入选）。</param>
        /// <returns>匹配图层列表（保持集合顺序）。</returns>
        public List<TileLayer> GetByMask(TileLayerMask mask)
        {
            var result = new List<TileLayer>();
            if (mask == TileLayerMask.None) return result;
            for (int i = 0; i < Count; i++)
            {
                var layer = Items[i];
                if (layer != null && (layer.Mask & mask) != 0)
                    result.Add(layer);
            }
            return result;
        }

        /// <summary>获取首个包含指定掩码任一位的图层（按运行期 <see cref="TileLayer.Mask"/> 判定）。</summary>
        /// <param name="mask">掩码。</param>
        /// <returns>首个匹配图层；无匹配返回 null。</returns>
        public TileLayer? FindFirstByMask(TileLayerMask mask)
        {
            if (mask == TileLayerMask.None) return null;
            for (int i = 0; i < Count; i++)
            {
                var layer = Items[i];
                if (layer != null && (layer.Mask & mask) != 0)
                    return layer;
            }
            return null;
        }

        // ============ 重排 / 批量 ============

        /// <summary>
        /// 把图层从 <c>fromIndex</c> 移动到 <c>toIndex</c>（原位之后的元素依次前移/后移）。
        /// 直接操作底层列表，只抛出一次 <see cref="ItemMoved"/>，不会拆成"移除 + 插入"两条通知。
        /// </summary>
        /// <param name="fromIndex">原索引。</param>
        /// <param name="toIndex">目标索引（移动后该图层所处位置）。</param>
        /// <returns>是否成功移动（索引越界或位置未变返回 false）。</returns>
        public bool Move(int fromIndex, int toIndex)
        {
            int count = Count;
            if ((uint)fromIndex >= (uint)count) return false;
            if ((uint)toIndex >= (uint)count) return false;
            if (fromIndex == toIndex) return false;

            var item = Items[fromIndex];
            Items.RemoveAt(fromIndex);
            Items.Insert(toIndex, item);
            if (item != null)
                ItemMoved?.Invoke(this, new TileCollectionItemMovedEventArgs<TileLayer>(fromIndex, toIndex, item));
            return true;
        }

        /// <summary>按比较委托原地排序（不抛变更通知，视为集合内部重排）。</summary>
        /// <param name="comparison">比较委托。</param>
        public void Sort(Comparison<TileLayer> comparison)
        {
            if (comparison == null) throw new ArgumentNullException(nameof(comparison));
            if (Items is List<TileLayer> list)
                list.Sort(comparison);
            else
                throw new NotSupportedException("The underlying collection does not support in-place sorting.");
        }

        /// <summary>按比较器原地排序（不抛变更通知）。</summary>
        /// <param name="comparer">比较器。</param>
        public void Sort(IComparer<TileLayer> comparer)
        {
            if (comparer == null) throw new ArgumentNullException(nameof(comparer));
            if (Items is List<TileLayer> list)
                list.Sort(comparer);
            else
                throw new NotSupportedException("The underlying collection does not support in-place sorting.");
        }

        /// <summary>批量追加图层。</summary>
        /// <param name="layers">图层序列。</param>
        public void AddRange(IEnumerable<TileLayer> layers)
        {
            if (layers == null) return;
            foreach (var layer in layers)
            {
                if (layer != null) Add(layer);
            }
        }
    }
}
