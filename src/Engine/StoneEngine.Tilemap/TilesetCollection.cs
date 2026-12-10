using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// 运行期瓦片集集合。
    /// <para>
    /// 在 <see cref="Collection{T}"/> 之上补齐三类能力，为"单 / 多瓦片数据集"统一管理留出入口：
    /// <list type="bullet">
    /// <item>变更通知：重写插入/移除/替换/清空，抛出 <c>ItemAdded</c> / <c>ItemRemoved</c> /
    ///       <c>ItemReplaced</c> / <c>Cleared</c>。</item>
    /// <item>查询：<see cref="FindByGid(int, bool)"/>（GID → 所属瓦片集）/ <see cref="FindByName"/> /
    ///       <see cref="IndexOfName"/> / <see cref="ContainsGid"/>。</item>
    /// <item>排序与生命周期：<see cref="SortByFirstGid"/> / <see cref="Sort()"/> /
    ///       <see cref="AddRange"/> / <see cref="DisposeAll"/>。</item>
    /// </list>
    /// </para>
    /// <para>集合内瓦片集按 <c>FirstGid</c> 升序维护（由 <see cref="SortByFirstGid"/> 保证），
    /// 这是 <see cref="FindByGid(int, bool)"/> 能正确定位的前提。</para>
    /// </summary>
    public class TilesetCollection : Collection<Tileset>
    {
        /// <summary>瓦片集被插入后触发。</summary>
        public event EventHandler<TileCollectionItemEventArgs<Tileset>>? ItemAdded;

        /// <summary>瓦片集被移除后触发。</summary>
        public event EventHandler<TileCollectionItemEventArgs<Tileset>>? ItemRemoved;

        /// <summary>索引位上的瓦片集被替换后触发。</summary>
        public event EventHandler<TileCollectionItemReplacedEventArgs<Tileset>>? ItemReplaced;

        /// <summary>集合被清空后触发（携带清空前的快照）。</summary>
        public event EventHandler<TileCollectionItemsEventArgs<Tileset>>? Cleared;

        /// <summary>插入瓦片集（重写以抛出变更通知）。</summary>
        /// <param name="index">插入索引。</param>
        /// <param name="item">瓦片集。</param>
        protected override void InsertItem(int index, Tileset item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            base.InsertItem(index, item);
            ItemAdded?.Invoke(this, new TileCollectionItemEventArgs<Tileset>(index, item));
        }

        /// <summary>替换索引位上的瓦片集（重写以抛出变更通知）。</summary>
        /// <param name="index">索引。</param>
        /// <param name="item">新瓦片集。</param>
        protected override void SetItem(int index, Tileset item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            var old = (index >= 0 && index < Count) ? Items[index] : null;
            base.SetItem(index, item);
            ItemReplaced?.Invoke(this, new TileCollectionItemReplacedEventArgs<Tileset>(index, old, item));
        }

        /// <summary>移除索引位上的瓦片集（重写以抛出变更通知）。</summary>
        /// <param name="index">索引。</param>
        protected override void RemoveItem(int index)
        {
            if (index < 0 || index >= Count) return;
            var old = Items[index];
            base.RemoveItem(index);
            if (old != null)
                ItemRemoved?.Invoke(this, new TileCollectionItemEventArgs<Tileset>(index, old));
        }

        /// <summary>清空集合（重写以抛出变更通知）。</summary>
        protected override void ClearItems()
        {
            if (Count == 0) return;
            var snapshot = new List<Tileset>(Items);
            base.ClearItems();
            Cleared?.Invoke(this, new TileCollectionItemsEventArgs<Tileset>(snapshot));
        }

        // ============ 查询 ============

        /// <summary>
        /// 按 GID 查找所属瓦片集（要求集合按 <c>FirstGid</c> 升序）。
        /// 严格命中（<see cref="Tileset.ContainsGid"/>）时立即返回；
        /// 若 GID 超出所有瓦片集范围，默认回退到"起始 GID 不大于它的最后一个瓦片集"，
        /// 与渲染端的容错行为保持一致（传 <c>allowFallback: false</c> 可关闭回退）。
        /// </summary>
        /// <param name="gid">全局瓦片 ID。</param>
        /// <param name="allowFallback">是否允许越界回退。</param>
        /// <returns>所属瓦片集；找不到返回 null。</returns>
        public Tileset? FindByGid(int gid, bool allowFallback = true)
        {
            if (gid <= 0) return null;
            Tileset? found = null;
            for (int i = 0; i < Count; i++)
            {
                var ts = Items[i];
                if (ts == null) continue;
                if (ts.FirstGid <= gid)
                {
                    if (ts.ContainsGid(gid)) return ts;
                    found = ts;
                }
            }
            return allowFallback ? found : null;
        }

        /// <summary>集合中任一瓦片集是否覆盖指定 GID。</summary>
        /// <param name="gid">全局瓦片 ID。</param>
        /// <returns>覆盖返回 true。</returns>
        public bool ContainsGid(int gid)
        {
            if (gid <= 0) return false;
            for (int i = 0; i < Count; i++)
            {
                var ts = Items[i];
                if (ts != null && ts.ContainsGid(gid)) return true;
            }
            return false;
        }

        /// <summary>按瓦片集名查找（区分大小写，返回首个匹配）。</summary>
        /// <param name="name">瓦片集名。</param>
        /// <returns>匹配的瓦片集；无匹配返回 null。</returns>
        public Tileset? FindByName(string name)
        {
            if (name == null) return null;
            for (int i = 0; i < Count; i++)
            {
                var ts = Items[i];
                if (ts != null && string.Equals(ts.Data.Name, name, StringComparison.Ordinal))
                    return ts;
            }
            return null;
        }

        /// <summary>按瓦片集名查找索引。</summary>
        /// <param name="name">瓦片集名。</param>
        /// <returns>索引；无匹配返回 -1。</returns>
        public int IndexOfName(string name)
        {
            if (name == null) return -1;
            for (int i = 0; i < Count; i++)
            {
                var ts = Items[i];
                if (ts != null && string.Equals(ts.Data.Name, name, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        // ============ 排序 / 批量 / 生命周期 ============

        /// <summary>按 <c>FirstGid</c> 升序排序（GID 查找的前提）。</summary>
        public void SortByFirstGid() => Sort(static (a, b) => a.FirstGid.CompareTo(b.FirstGid));

        /// <summary>默认排序（依赖元素的 <see cref="IComparable{T}"/> 实现）。</summary>
        public void Sort()
        {
            if (Items is List<Tileset> list)
                list.Sort();
            else
                throw new NotSupportedException("The underlying collection does not support in-place sorting.");
        }

        /// <summary>按比较器原地排序。</summary>
        /// <param name="comparer">比较器。</param>
        public void Sort(IComparer<Tileset> comparer)
        {
            if (comparer == null) throw new ArgumentNullException(nameof(comparer));
            if (Items is List<Tileset> list)
                list.Sort(comparer);
            else
                throw new NotSupportedException("The underlying collection does not support in-place sorting.");
        }

        /// <summary>按比较委托原地排序。</summary>
        /// <param name="comparison">比较委托。</param>
        public void Sort(Comparison<Tileset> comparison)
        {
            if (comparison == null) throw new ArgumentNullException(nameof(comparison));
            if (Items is List<Tileset> list)
                list.Sort(comparison);
            else
                throw new NotSupportedException("The underlying collection does not support in-place sorting.");
        }

        /// <summary>批量追加瓦片集。</summary>
        /// <param name="tilesets">瓦片集序列。</param>
        public void AddRange(IEnumerable<Tileset> tilesets)
        {
            if (tilesets == null) return;
            foreach (var ts in tilesets)
            {
                if (ts != null) Add(ts);
            }
        }

        /// <summary>
        /// 释放集合内所有瓦片集持有的纹理（图集纹理与 Per-Tile 纹理）并清空集合。
        /// 场景卸载 / 重新载入地图时调用，避免显存泄漏。
        /// </summary>
        public void DisposeAll()
        {
            for (int i = 0; i < Count; i++)
            {
                var ts = Items[i];
                if (ts == null) continue;
                try { ts.Dispose(); }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[TilesetCollection] 瓦片集释放失败 '{ts.Data.Name}'：{ex.Message}");
                }
            }
            Clear();
        }
    }
}
