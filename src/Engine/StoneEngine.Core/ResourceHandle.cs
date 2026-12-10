using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 资产句柄：包裹一次 <see cref="IResourceManager.Load{T}"/> 的结果。
    /// 实现 <see cref="IDisposable"/>，Dispose 时向管理器归还一次引用（等价 Release）。
    /// 推荐用 <c>using var h = rm.LoadHandle&lt;T&gt;("name");</c> 管理生命周期。
    /// </summary>
    public sealed class ResourceHandle<T> : IDisposable
    {
        private readonly IResourceManager _manager;
        private readonly string _name;
        private bool _disposed;

        public T Asset { get; }

        public ResourceHandle(T asset, string name, IResourceManager manager)
        {
            Asset = asset;
            _name = name ?? throw new ArgumentNullException(nameof(name));
            _manager = manager ?? throw new ArgumentNullException(nameof(manager));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _manager.Release(_name);
        }
    }
}
