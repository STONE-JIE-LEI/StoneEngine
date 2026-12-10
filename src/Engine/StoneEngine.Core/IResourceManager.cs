using System.Collections.Generic;
using System.Threading.Tasks;

namespace StoneEngine.Core
{
    /// <summary>
    /// 统一资源管理器契约。提供类型化缓存、引用计数释放、异步预载批次与可选清单注册。
    /// 作为引擎子系统实现 <see cref="IGameService"/>，通过 GameServiceLocator / Initializer 接入。
    /// </summary>
    public interface IResourceManager : IGameService
    {
        /// <summary>注册某类型的默认加载器（可被该类型的 Register 调用复用）。</summary>
        void RegisterLoader<T>(IAssetLoader<T> loader);

        /// <summary>
        /// 注册一个具名资产。若未提供 loader，则复用 <typeparamref name="T"/> 的默认加载器。
        /// </summary>
        void Register<T>(string name, string uri, IAssetLoader<T>? loader = null);

        /// <summary>
        /// 以运行时类型注册具名资产（用于 JSON 清单等无法在编译期确定泛型参数的场景）。
        /// 会从已注册的默认加载器中查找匹配 <paramref name="assetType"/> 的加载器。
        /// </summary>
        void Register(string name, string uri, System.Type assetType);

        /// <summary>同步加载（带缓存）。缓存未命中时在主线程执行 LoadBytes + Construct，并增加引用计数。</summary>
        T Load<T>(string name);

        /// <summary>与 <see cref="Load{T}"/> 相同，但返回一个 <see cref="ResourceHandle{T}"/>；Dispose 时自动 Release。</summary>
        ResourceHandle<T> LoadHandle<T>(string name);

        /// <summary>
        /// <b>失效单个资产的缓存</b>（热重载用）：下次 <c>Load&lt;T&gt;</c> 重新读盘。
        /// 不看引用计数、直接丢弃；已持有的实例不会被追溯更新（调用方需自行重装）。
        /// </summary>
        /// <param name="name">资产名。</param>
        /// <returns>是否确有缓存条目被移除。</returns>
        bool Invalidate(string name);

        /// <summary>释放一次引用；引用计数归零后才真正释放底层资源。</summary>
        void Release(string name);

        /// <summary>
        /// 异步预载批次：后台线程执行各资产的 LoadBytes（IO），主线程（每帧）执行 Construct。
        /// 返回在所有资产构造完成后完成的 Task；progress 报告 0..1 进度。
        /// </summary>
        Task PreloadBatch(IEnumerable<string> names, IProgress<float> progress = null);

        /// <summary>释放所有引用计数已归零的资产（场景切换时调用，避免误杀仍被引用的资源）。</summary>
        void UnloadUnreferenced();

        /// <summary>强制释放全部资产（危险：可能释放仍被引用的资源，仅用于进程退出或显式重载）。</summary>
        void Clear();
    }
}
