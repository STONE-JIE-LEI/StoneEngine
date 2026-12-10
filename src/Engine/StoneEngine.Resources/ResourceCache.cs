using System.Collections.Concurrent;
using System.Collections.Generic;

namespace StoneEngine.Resources
{
    /// <summary>线程安全的资产缓存（名称 → <see cref="ResourceEntry"/>）。</summary>
    internal sealed class ResourceCache
    {
        private readonly ConcurrentDictionary<string, ResourceEntry> _entries = new();

        /// <summary>取或按工厂创建条目（线程安全）。</summary>
        /// <param name="name">资产名。</param>
        /// <param name="factory">创建工厂。</param>
        /// <returns>条目。</returns>
        public ResourceEntry GetOrAdd(string name, System.Func<string, ResourceEntry> factory)
            => _entries.GetOrAdd(name, factory);

        /// <summary>按名称取值。</summary>
        /// <param name="name">资产名。</param>
        /// <param name="entry">输出条目。</param>
        /// <returns>命中返回 true。</returns>
        public bool TryGetValue(string name, out ResourceEntry entry) => _entries.TryGetValue(name, out entry);

        /// <summary>全部键。</summary>
        public IEnumerable<string> Keys => _entries.Keys;

        /// <summary>按名称移除条目。</summary>
        /// <param name="name">资产名。</param>
        /// <param name="entry">被移除条目。</param>
        /// <returns>移除成功返回 true。</returns>
        public bool TryRemove(string name, out ResourceEntry entry) => _entries.TryRemove(name, out entry);
    }
}
