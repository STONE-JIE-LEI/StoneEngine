using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Modules;

namespace StoneEngine.Resources
{
    /// <summary>
    /// 统一资源管理器实现。提供类型化缓存、引用计数释放、异步预载批次与可选清单注册。
    /// 作为引擎子系统实现 <see cref="IGameService"/> + <see cref="IInitializable"/>，通过
    /// <see cref="ResourceManagerInitializer"/> 接入生命周期。
    /// </summary>
    public sealed class ResourceManager : IResourceManager, IInitializable
    {
        private readonly ResourceCache _cache = new();
        private readonly Dictionary<Type, IAssetLoaderBox> _loadersByType = new();
        private readonly Dictionary<string, Registration> _nameRegistry = new();
        private readonly ConcurrentQueue<PreloadItem> _pending = new();
        private bool _initialized;

        /// <summary>
        /// 是否允许**绝对路径**注册（仅编辑器本地资产目录使用：它可能指向工程临时目录）。
        /// <para>★ 运行时（Player/清单装载）必须保持 false：清单来自数据文件，绝对路径/上跳一律拒绝。</para>
        /// </summary>
        public bool AllowAbsoluteUris { get; set; }

        /// <summary>
        /// 由 <see cref="ResourceManagerInitializer"/> 在 <see cref="Initialize"/> 前注入。
        /// 注意：静态 <see cref="EngineGame.Instance"/> 直到 <c>BeginRun()</c> 才赋值，
        /// 而本管理器在 <c>InitializeComponents()</c>（Initialize 阶段）就被构造，故不能依赖它。
        /// </summary>
        private EngineGame _game;

        // ===== IGameService =====

        /// <summary>服务生命周期：全局单例。</summary>
        public GameServiceLifetime Lifetime => GameServiceLifetime.Singleton;

        /// <summary>对外暴露的接口类型。</summary>
        public Type[] InterfaceTypes => new[] { typeof(IResourceManager) };

        // ===== IInitializable =====

        /// <summary>初始化：注册内置加载器（Texture2D/Effect/byte[]/string/Atlas）并尝试加载默认清单 Content/assets.json。</summary>
        public void Initialize()
        {
            if (_initialized) return;
            _initialized = true;
            RegisterLoader<Texture2D>(new Texture2DLoader());
            // FxEffectLoader：.fx uri 自动优先构建期 .mgfxo 产物、DEBUG 下支持即时编译；
            // 其余 uri（.mgfxo / res: 嵌入）委托 EffectLoader，保持原行为
            RegisterLoader<Effect>(new FxEffectLoader());
            RegisterLoader<byte[]>(new ByteArrayLoader());
            RegisterLoader<string>(new StringLoader());
            RegisterLoader<Atlas>(new AtlasLoader());
            // 可选模块（如 Video）向资源管理器登记各自加载器/清单别名；必须在默认清单应用之前。
            try { EngineModuleRegistry.OnResourceManagerInitializing(this); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ResourceManager] 可选模块加载器登记失败：{ex.Message}");
            }
            TryLoadDefaultManifest();
        }

        /// <summary>由 Initializer 在 <see cref="Initialize"/> 前注入运行期游戏实例。</summary>
        /// <param name="game">游戏宿主。</param>
        internal void SetGame(EngineGame game) => _game = game;

        /// <summary>由 Initializer 在游戏启动时调用：注册主线程预载泵。</summary>
        /// <param name="game">游戏宿主。</param>
        public void Attach(EngineGame game)
        {
            _game = game;
            // 构造期 _game 尚未注入 → 清单加载被跳过；Attach 时补加载（字体/音频等按名解析依赖它）。
            TryLoadDefaultManifest();
            game.Components.Add(new ResourcePreloadPump(game, this));
        }

        private bool _manifestLoaded;

        private void TryLoadDefaultManifest()
        {
            // _game 必须在 Initialize 前由 Initializer.SetGame 注入；未注入则跳过（清单为可选项）。
            if (_manifestLoaded || _game == null) return;
            _manifestLoaded = true;
            try
            {
                var full = Path.Combine(_game.RunningDirectory, "Content", "assets.json");
                if (!File.Exists(full)) return;
                var manifest = JsonSerializer.Deserialize<AssetManifest>(File.ReadAllText(full));
                if (manifest != null) ManifestParser.Apply(manifest, this);
            }
            catch
            {
                // 清单为可选项，失败不影响启动
            }
        }

        // ===== 加载器 / 注册 =====

        /// <summary>注册某类型的默认加载器（供该类型后续 Register 复用）。</summary>
        /// <typeparam name="T">资产类型。</typeparam>
        /// <param name="loader">加载器。</param>
        public void RegisterLoader<T>(IAssetLoader<T> loader)
        {
            if (loader == null) throw new ArgumentNullException(nameof(loader));
            _loadersByType[typeof(T)] = new AssetLoaderAdapter<T>(loader);
        }

        /// <summary>注册具名资产；未提供 loader 时复用 <typeparamref name="T"/> 的默认加载器。</summary>
        /// <typeparam name="T">资产类型。</typeparam>
        /// <param name="name">资产名（注册键）。</param>
        /// <param name="uri">资源标识符。</param>
        /// <param name="loader">可选自定义加载器。</param>
        public void Register<T>(string name, string uri, IAssetLoader<T>? loader = null)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("name 不能为空", nameof(name));
            EnsureSafeUri(uri, name);
            IAssetLoaderBox box = loader != null ? new AssetLoaderAdapter<T>(loader) : null;
            if (box != null) _loadersByType[typeof(T)] = box;
            _nameRegistry[name] = new Registration
            {
                Uri = uri,
                AssetType = typeof(T),
                Loader = box ?? ResolveLoader(typeof(T))
            };
        }

        /// <summary>按运行时类型注册具名资产（用于 JSON 清单等无法在编译期确定泛型的场景）。</summary>
        /// <param name="name">资产名。</param>
        /// <param name="uri">资源标识符。</param>
        /// <param name="assetType">资产类型（需已有对应加载器）。</param>
        public void Register(string name, string uri, Type assetType)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("name 不能为空", nameof(name));
            EnsureSafeUri(uri, name);
            if (assetType == null) throw new ArgumentNullException(nameof(assetType));
            _nameRegistry[name] = new Registration
            {
                Uri = uri,
                AssetType = assetType,
                Loader = ResolveLoader(assetType)
            };
        }

        /// <summary>
        /// 资源 URI 白名单：只允许相对 Content 的路径，禁止绝对路径 / `..` 上跳。
        /// <para>★ 清单是数据文件（可能被替换/手改）：运行时必须兜底，否则 `../../` 能读到工程外文件。</para>
        /// </summary>
        private void EnsureSafeUri(string uri, string name)
        {
            if (string.IsNullOrEmpty(uri))
                throw new ArgumentException($"资源《{name}》的 uri 不能为空", nameof(uri));
            bool rooted = Path.IsPathRooted(uri) || uri.Contains(':', StringComparison.Ordinal);
            if ((rooted && !AllowAbsoluteUris) || uri.Contains("..", StringComparison.Ordinal))
                throw new ArgumentException(
                    $"资源《{name}》的 uri 非法（不允许绝对路径/上跳/盘符）：{uri}", nameof(uri));
        }

        private IAssetLoaderBox ResolveLoader(Type type)
        {
            if (_loadersByType.TryGetValue(type, out var box)) return box;
            throw new InvalidOperationException(
                $"未注册类型 {type.FullName} 的加载器。请先调用 RegisterLoader<{type.Name}>(...) 或在 Register 时显式提供 loader。");
        }

        private Registration ResolveRegistration(string name)
        {
            if (_nameRegistry.TryGetValue(name, out var reg)) return reg;
            throw new KeyNotFoundException($"资产 '{name}' 未注册。请先调用 Register。");
        }

        // ===== 同步加载 =====

        /// <summary>同步加载（带缓存）：缓存未命中时执行 LoadBytes + Construct，并增加引用计数。</summary>
        /// <typeparam name="T">资产类型。</typeparam>
        /// <param name="name">资产名。</param>
        /// <returns>资产实例。</returns>
        public T Load<T>(string name)
        {
            var reg = ResolveRegistration(name);
            if (reg.AssetType != typeof(T))
                throw new InvalidOperationException(
                    $"资产 '{name}' 注册类型为 {reg.AssetType.Name}，与请求的 {typeof(T).Name} 不符。");

            var entry = _cache.GetOrAdd(name, _ => new ResourceEntry
            {
                Uri = reg.Uri,
                AssetType = reg.AssetType,
                Loader = reg.Loader
            });

            // 已被释放但仍驻留缓存（尚未 UnloadUnreferenced）：重建一份
            if (entry.IsDisposed)
            {
                _cache.TryRemove(name, out _);
                entry = _cache.GetOrAdd(name, _ => new ResourceEntry
                {
                    Uri = reg.Uri,
                    AssetType = reg.AssetType,
                    Loader = reg.Loader
                });
            }

            EnsureConstructed(entry, reg);
            Interlocked.Increment(ref entry.RefCount);
            entry.LastUsedUtc = DateTime.UtcNow;
            return (T)entry.Asset;
        }

        /// <summary>
        /// 同步加载并返回可释放的资源句柄（引用计数托管）。
        /// 句柄 <see cref="ResourceHandle{T}.Dispose"/> 时自动调用 <see cref="Release"/>，
        /// 归零后资产才会真正释放，适合需要精确控制生命周期的场景。
        /// </summary>
        /// <typeparam name="T">资产类型。</typeparam>
        /// <param name="name">资产名。</param>
        /// <returns>持有资产的句柄；不再使用时必须 Dispose。</returns>
        public ResourceHandle<T> LoadHandle<T>(string name)
        {
            var asset = Load<T>(name);
            return new ResourceHandle<T>(asset, name, this);
        }

        private void EnsureConstructed(ResourceEntry entry, Registration reg)
        {
            if (entry.Asset != null || entry.IsDisposed) return;
            lock (entry)
            {
                if (entry.Asset != null || entry.IsDisposed) return;
                var ctx = BuildContext(reg.Uri);
                try
                {
                    byte[] raw = entry.HasPendingRaw ? entry.PendingRaw : reg.Loader.LoadBytes(ctx);
                    entry.PendingRaw = null;
                    entry.HasPendingRaw = false;
                    entry.Asset = reg.Loader.Construct(raw, ctx);
                    // Construct 返回 null（如 .fx 编译失败的安全退回）→ 保持未缓存状态，
                    // Load<T> 返回 null，调用方可按"资源异常"优雅降级，不抛异常。
                }
                catch (Exception ex)
                {
                    // 资源加载失败（.fx 编译错误 / 字节损坏 / 类型构造异常）：安全退回并警告，不使 Load<T> 抛异常。
                    entry.PendingRaw = null;
                    entry.HasPendingRaw = false;
                    System.Diagnostics.Debug.WriteLine(
                        $"[ResourceManager] 资源 '{reg.Uri}' 加载失败（按资源异常回退为 null）：{ex.GetType().Name} {ex.Message}");
                }
            }
        }

        // ===== 释放 =====

        /// <summary>
        /// 释放一次引用（引用计数 -1）。归零时标记已释放并调用加载器的 Release 回收底层资源；
        /// 条目仍驻留缓存，待 <see cref="UnloadUnreferenced"/> 移除或下次 <see cref="Load{T}"/> 时重建。
        /// 对未加载/已释放资产调用是安全的（幂等）。
        /// </summary>
        /// <param name="name">资产名。</param>
        public void Release(string name)
        {
            if (!_cache.TryGetValue(name, out var entry)) return;
            int newCount = Interlocked.Decrement(ref entry.RefCount);
            if (newCount < 0)
            {
                // 过度释放保护：回退并忽略
                Interlocked.Increment(ref entry.RefCount);
                return;
            }
            if (newCount == 0 && !entry.IsDisposed)
            {
                entry.IsDisposed = true;
                try { entry.Loader.Release(entry.Asset); } catch { }
            }
        }

        /// <summary>
        /// <b>失效单个资产</b>（热重载用）：丢掉其缓存条目 ⇒ 下次 <see cref="Load{T}"/> 重新读盘。
        /// <para>
        /// 与 <see cref="Release"/> 的区别：<b>不看引用计数</b>，直接丢弃（适用于"磁盘文件已变更"场景）。
        /// 注意：已被别处持有的实例<b>不会</b>被追溯更新——调用方需自行重装
        /// （如 <c>EditorApp.ReloadAnimationAsset</c> 会同时重装场景内的 Animator）。
        /// </para>
        /// </summary>
        /// <param name="name">资产名。</param>
        /// <returns>是否确有缓存条目被移除。</returns>
        public bool Invalidate(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (!_cache.TryRemove(name, out var entry)) return false;
            if (!entry.IsDisposed)
            {
                entry.IsDisposed = true;
                try { entry.Loader.Release(entry.Asset); } catch { }
            }
            return true;
        }

        /// <summary>
        /// 清理无引用的已释放资产（引用计数 ≤ 0 且已标记释放）并将其从缓存移除。
        /// 场景切换后调用即可回收全部闲置资产，无需 <see cref="Clear"/>。
        /// </summary>
        public void UnloadUnreferenced()
        {
            foreach (var key in _cache.Keys.ToList())
            {
                if (_cache.TryGetValue(key, out var e) && e.RefCount <= 0 && e.IsDisposed)
                    _cache.TryRemove(key, out _);
            }
        }

        /// <summary>
        /// 强制释放并清空全部缓存资产。
        /// ⚠️ 若仍有引用方持有 <see cref="ResourceHandle{T}"/>，释放后会造成悬空资源；
        /// 常规场景切换请改用 <see cref="UnloadUnreferenced"/>。
        /// </summary>
        public void Clear()
        {
            System.Diagnostics.Debug.WriteLine(
                "[ResourceManager] Clear() 强制释放全部资产；若仍有引用方持有，可能导致悬空资源。");
            foreach (var key in _cache.Keys.ToList())
            {
                if (_cache.TryGetValue(key, out var e))
                {
                    if (!e.IsDisposed)
                    {
                        e.IsDisposed = true;
                        try { e.Loader.Release(e.Asset); } catch { }
                    }
                    _cache.TryRemove(key, out _);
                }
            }
        }

        // ===== 主线程构造泵 =====
        internal void PumpConstruct()
        {
            while (_pending.TryDequeue(out var item))
            {
                try
                {
                    if (item.HasRaw)
                    {
                        var entry = _cache.GetOrAdd(item.Name, _ => new ResourceEntry
                        {
                            Uri = item.Uri,
                            AssetType = item.AssetType,
                            Loader = item.Loader
                        });
                        lock (entry)
                        {
                            if (entry.Asset == null && !entry.IsDisposed)
                            {
                                var ctx = BuildContext(item.Uri);
                                entry.Asset = item.Loader.Construct(item.Raw, ctx);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[ResourceManager] 预载构造失败 '{item.Name}': {ex.Message}");
                }
                finally
                {
                    item.Batch?.ReportOne();
                }
            }
        }

        // ===== 异步预载 =====

        /// <summary>
        /// 异步预载一批资产：后台线程执行 <see cref="IAssetLoader{T}.LoadBytes"/>（IO），
        /// 完成后的原始字节进入队列，由主线程预载泵 <see cref="ResourcePreloadPump"/> 每帧
        /// 调用 <see cref="IAssetLoader{T}.Construct"/> 建 GPU 对象，避免跨线程操作图形设备。
        /// </summary>
        /// <param name="names">资产名集合；未知名称会被跳过（不抛异常）。</param>
        /// <param name="progress">可选进度报告（0~1），可为 null。</param>
        /// <returns>全部项完成（含失败跳过）时完成的任务。</returns>
        public Task PreloadBatch(IEnumerable<string> names, IProgress<float> progress = null)
        {
            var list = names?.ToList() ?? new List<string>();
            if (list.Count == 0) return Task.CompletedTask;

            var batch = new PreloadBatch { Total = list.Count, Progress = progress };
            foreach (var name in list)
            {
                Registration reg;
                try { reg = ResolveRegistration(name); }
                catch (Exception)
                {
                    batch.ReportOne();
                    continue;
                }

                var item = new PreloadItem
                {
                    Name = name,
                    Uri = reg.Uri,
                    Loader = reg.Loader,
                    AssetType = reg.AssetType,
                    Batch = batch
                };

                Task.Run(() =>
                {
                    try
                    {
                        var ctx = BuildContext(reg.Uri);
                        item.Raw = reg.Loader.LoadBytes(ctx);
                        item.HasRaw = true;
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[ResourceManager] 预载 IO 失败 '{name}': {ex.Message}");
                    }
                    finally
                    {
                        _pending.Enqueue(item);
                    }
                });
            }
            return batch.Tcs.Task;
        }

        private ResourceContext BuildContext(string uri)
        {
            var baseDir = Path.Combine(_game?.RunningDirectory ?? AppContext.BaseDirectory, "Content");
            var gd = EngineGame.Graphics?.GraphicsDevice;
            return new ResourceContext
            {
                Uri = uri,
                BaseDirectory = baseDir,
                ResAssembly = Assembly.GetExecutingAssembly(),
                GraphicsDevice = gd
            };
        }

        private sealed class Registration
        {
            public string Uri;
            public Type AssetType;
            public IAssetLoaderBox Loader;
        }
    }
}
