using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using StoneEngine.Core;

namespace StoneEngine.Script
{
    /// <summary>
    /// 脚本管理器：脚本模块的宿主 GameComponent 与 <see cref="IScriptSystem"/> 实现。
    /// 职责：① 每帧驱动全局脚本；② F5 手动热重载 + 文件监视防抖自动热重载；
    /// ③ 两阶段重载调度（后台编译 → 主线程应用），编译失败保留旧脚本运行。
    /// 由 <see cref="ScriptManagerInitializer"/> 接入引擎生命周期。
    /// </summary>
    public sealed class ScriptManager : GameComponent, IScriptSystem, IFixedUpdateableSettings, IFixedUpdateDriver
    {
        private readonly EngineGame _engine;
        private readonly ScriptHost _host;
        private readonly ScriptCompiler _compiler = new ScriptCompiler();
        private readonly Stopwatch _reloadWatch = new Stopwatch();

        private FileSystemWatcher? _watcher;
        private DateTime _lastFileChangeUtc;
        private bool _reloadScheduled;
        private bool _compiling;
        private bool _initialized;
        private ScriptReloadResult? _lastResult;
        private (ScriptCompilation Result, double ElapsedMs)? _pending;

        /// <summary>本帧生效的脚本来源模式（<see cref="ScriptSourceMode.Auto"/> 在 Initialize 时解析为具体模式）。</summary>
        private ScriptSourceMode _effectiveMode = ScriptSourceMode.PlainFiles;

        /// <summary>当前生效的脚本来源模式（Auto 已解析）。</summary>
        public ScriptSourceMode EffectiveMode => _effectiveMode;

        /// <summary>是否为加密包模式（源码内存解密、不落盘、不支持热重载）。</summary>
        public bool IsPackageMode => _effectiveMode == ScriptSourceMode.EncryptedPackage;

        /// <summary>宿主游戏实例。</summary>
        public EngineGame Engine => _engine;

        /// <summary>脚本宿主（内部使用；引擎侧一般只经 <see cref="IScriptSystem"/> 交互）。</summary>
        internal ScriptHost Host => _host;

        /// <summary>构造脚本管理器（不自动启动，由 Initializer 调用 <see cref="Initialize"/> + <see cref="Attach"/>）。</summary>
        /// <param name="game">宿主游戏实例。</param>
        public ScriptManager(EngineGame game) : base(game)
        {
            _engine = game;
            _host = new ScriptHost(this);
            ScriptHost.Ambient = _host;
        }

        // ===== IScriptSystem =====

        /// <inheritdoc />
        public bool IsRunning => _initialized;

        /// <summary>脚本更新是否启用（关闭后脚本生命周期/Update 不再驱动，编译与绑定保持可用）。</summary>
        [SceneProperty(Category = "Script", Label = "启用脚本更新", Order = 0)]
        public bool ScriptsEnabled
        {
            get => _host.IsEnabled;
            set => SetScriptsEnabled(value);
        }

        /// <inheritdoc />
        public bool IsCompiling => _compiling;

        /// <inheritdoc />
        public bool LastReloadSucceeded => _lastResult?.Success ?? false;

        /// <inheritdoc />
        public ScriptCompileError[] LastErrors => _lastResult?.Errors ?? Array.Empty<ScriptCompileError>();

        /// <inheritdoc />
        public ScriptViolation[] Violations => ScriptBoundaryGuard.DrainRecent();

        /// <inheritdoc />
        public event Action? ReloadStarted;

        /// <inheritdoc />
        public event Action<ScriptReloadResult>? Reloaded;

        /// <inheritdoc />
        /// <inheritdoc />
        public void ScheduleDelayed(float seconds, Action action)
        {
            if (action == null) return;
            _host.After(seconds, action);
        }

        /// <inheritdoc />
        public void ClearDelayedCallbacks() => _host.ClearDelayedCallbacks();

        /// <inheritdoc />
        public int PendingDelayedCount => _host.PendingDelayedCount;

        public void Reload()
        {
            if (!_initialized || _compiling) return;
            _compiling = true;
            ReloadStarted?.Invoke();

            // 首次加载且宿主声明“场景会在 OnInitialize 立即构建” ⇒ 同步编译，
            // 保证 SceneScriptBinder 绑定时脚本程序集已经应用（否则脚本会被静默跳过）。
            bool synchronous = ScriptOptions.Instance.InitialCompileSynchronous && _host.Assembly == null;

            // 加密包模式：内存解密 → CompileFromMemory（不走文件系统）
            if (IsPackageMode)
            {
                if (!TryLoadPackage(out var units, out string pkgError))
                {
                    ScriptDiagnosticsCollector.Error(pkgError);
                    _compiling = false;
                    return;
                }
                ScriptDiagnosticsCollector.Info($"脚本包已解密：{units.Count} 个脚本（内存编译）。");
                _reloadWatch.Restart();
                var snapshot = units;
                if (synchronous)
                {
                    var result = _compiler.CompileFromMemory(snapshot);
                    ApplyCompilation(result, _reloadWatch.Elapsed.TotalMilliseconds);
                    return;
                }
                Task.Run(() =>
                {
                    var result = _compiler.CompileFromMemory(snapshot);
                    _pending = (result, _reloadWatch.Elapsed.TotalMilliseconds);
                });
                return;
            }

            var files = CollectScriptFiles();
            if (files.Count == 0)
            {
                // 铁证诊断：打印目录是否存在 + 全部条目（含非 .cs），便于定位"运行时目录为空"的根因
                string evidence = "(枚举失败)";
                try
                {
                    var dir = ScriptOptions.Instance.ScriptDirectory;
                    bool exists = Directory.Exists(dir);
                    string entries = exists
                        ? string.Join(", ", Directory.GetFileSystemEntries(dir).Select(Path.GetFileName))
                        : "(目录不存在)";
                    evidence = $"目录存在={exists}，条目=[{entries}]";
                }
                catch (Exception ex)
                {
                    evidence = $"枚举异常：{ex.Message}";
                }
                ScriptDiagnosticsCollector.Warn(
                    $"脚本目录 '{ScriptOptions.Instance.ScriptDirectory}' 下没有 .cs 源文件，本次跳过脚本加载；{evidence}");
            }
            else
            {
                ScriptDiagnosticsCollector.Info(
                    $"脚本目录 '{ScriptOptions.Instance.ScriptDirectory}'：{files.Count} 个源文件：\n  " +
                    string.Join("\n  ", files.Select(Path.GetFileName)));
            }
            _reloadWatch.Restart();

            if (synchronous)
            {
                var result = _compiler.Compile(files);
                ApplyCompilation(result, _reloadWatch.Elapsed.TotalMilliseconds);
                return;
            }

            Task.Run(() =>
            {
                var result = _compiler.Compile(files);
                _pending = (result, _reloadWatch.Elapsed.TotalMilliseconds);
            });
        }

        /// <inheritdoc />
        public void SetScriptsEnabled(bool enabled)
        {
            _host.SetEnabled(enabled);
        }

        // ===== IGameService =====

        /// <summary>服务生命周期：全局单例。</summary>
        public GameServiceLifetime Lifetime => GameServiceLifetime.Singleton;

        /// <summary>对外暴露的接口类型。</summary>
        public Type[] InterfaceTypes => new[] { typeof(IScriptSystem) };

        // ===== 初始化（由 Initializer 调用）=====

        /// <summary>
        /// 初始化脚本管理器：确保脚本目录存在，尝试从嵌入资源恢复脚本，触发首次后台编译。
        /// 注意：此方法由 <see cref="ScriptManagerInitializer"/> 显式调用（非 MonoGame 组件生命周期回调）；
        /// 与基类 <see cref="GameComponent.Initialize"/> 同名纯属巧合，用 new 抑制 CS0114。
        /// 此时 <see cref="EngineGame.Instance"/> 尚未赋值，宿主经构造函数已注入。
        /// </summary>
        public new void Initialize()
        {
            if (_initialized) return;
            _initialized = true;

            var options = ScriptOptions.Instance;
            _effectiveMode = ResolveMode(options);

            if (IsPackageMode)
            {
                // 加密包模式：源码自 .spak 内存解密，不创建脚本目录、不做任何磁盘回写
                ScriptDiagnosticsCollector.Info($"脚本来源模式：加密包（.spak），源码不落盘，热重载不可用。");
            }
            else
            {
                if (options.CreateDirectoryIfMissing && !Directory.Exists(options.ScriptDirectory))
                {
                    try { Directory.CreateDirectory(options.ScriptDirectory); } catch { /* 只读环境忽略 */ }
                }
                RestoreEmbeddedScripts(); // 兜底：输出目录脚本缺失/为空时从宿主程序集嵌入资源恢复
            }

            Reload(); // 首次加载（后台编译）
        }

        /// <summary>
        /// 解析生效的脚本来源模式：<see cref="ScriptSourceMode.Auto"/> 时，
        /// 存在脚本包（显式路径文件或入口程序集 .spak 嵌入资源）→ 包模式，否则明文目录模式。
        /// </summary>
        private static ScriptSourceMode ResolveMode(ScriptOptions options)
        {
            if (options.Mode != ScriptSourceMode.Auto) return options.Mode;

            // 仅探测、不解密：命中即视为包模式（真正的解密错误在 Reload 中报 SE910x）
            return StoneEngine.Script.Packaging.ScriptPackageLocator.HasPackage()
                ? ScriptSourceMode.EncryptedPackage
                : ScriptSourceMode.PlainFiles;
        }

        /// <summary>
        /// 加载加密脚本包（<c>.spak</c>）：定位包字节 → 取密钥 → 内存解密。
        /// <para>全程在内存中完成，<b>绝不把脚本源码写回磁盘</b>（这是包模式的核心保证）。</para>
        /// </summary>
        /// <param name="units">解密得到的脚本源（失败时为空列表）。</param>
        /// <param name="error">失败原因（SE9101/SE9102/SE9103，成功时为空）。</param>
        /// <returns>成功返回 true。</returns>
        private bool TryLoadPackage(out List<ScriptSourceUnit> units, out string error)
        {
            units = new List<ScriptSourceUnit>();

            if (!Packaging.ScriptPackageLocator.TryGetPackage(out byte[]? bytes, out string source, out error))
                return false;

            if (!Packaging.ScriptPackageKeyLocator.TryGetKey(out byte[]? key, out error))
                return false;

            if (!Packaging.ScriptPackageReader.TryRead(bytes!, key!, out units, out error))
            {
                error = string.IsNullOrEmpty(error)
                    ? $"SE9103 脚本包解密失败（来源：{source}）。"
                    : error;
                return false;
            }

            error = string.Empty;
            return true;
        }

        /// <summary>
        /// 脚本目录兜底恢复：若输出目录没有 .cs 脚本，则从宿主入口程序集（如 GameDemo.dll）的
        /// 嵌入式资源（构建时打包的脚本快照）恢复，保证任何环境下脚本都能加载。
        /// <para>仅在明文目录模式调用；包模式下源码不落盘，不会走到这里。</para>
        /// </summary>
        private void RestoreEmbeddedScripts()
        {
            var dir = ScriptOptions.Instance.ScriptDirectory;
            try
            {
                if (Directory.Exists(dir) &&
                    Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories).Any())
                {
                    return; // 目录已有脚本，无需恢复
                }
            }
            catch (Exception) { /* 枚举失败走恢复 */ }

            var entry = Assembly.GetEntryAssembly();
            if (entry == null) return;
            const string marker = ".Scripts.";
            var restored = new List<string>();
            try
            {
                foreach (var resourceName in entry.GetManifestResourceNames())
                {
                    int idx = resourceName.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                    if (idx < 0) continue;
                    string relative = resourceName.Substring(idx + marker.Length);
                    using var stream = entry.GetManifestResourceStream(resourceName);
                    if (stream == null) continue;
                    Directory.CreateDirectory(dir);
                    string target = Path.Combine(dir, relative);
                    string? targetDir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);
                    using (var fs = File.Create(target))
                    {
                        stream.CopyTo(fs);
                    }
                    restored.Add(relative);
                }
            }
            catch (Exception ex)
            {
                ScriptDiagnosticsCollector.Warn($"从嵌入资源恢复脚本失败：{ex.Message}");
                return;
            }

            if (restored.Count > 0)
            {
                ScriptDiagnosticsCollector.Info(
                    $"脚本目录为空，已从嵌入资源恢复 {restored.Count} 个脚本：{string.Join(", ", restored)}");
            }
        }

        /// <summary>
        /// 把管理器挂入引擎组件并启动文件监视（由 Initializer 在游戏启动时调用）。
        /// </summary>
        /// <param name="game">宿主游戏实例。</param>
        public void Attach(EngineGame game)
        {
            game.Components.Add(this);
            // 包模式下脚本源码不存在于磁盘（也不应存在），文件监视无意义——不启动
            if (ScriptOptions.Instance.AutoReload && !IsPackageMode)
            {
                StartFileWatcher();
            }
            _engine.SceneStackChanged += OnEngineSceneChanged;
        }

        // ===== 主循环驱动 =====

        /// <summary>每帧：F5 检测 → 防抖重载调度 → 主线程应用编译结果 → 驱动全局脚本。</summary>
        public override void Update(GameTime gameTime)
        {
            if (!_initialized) return;

            // F5 手动热重载（包模式不支持：源码来自加密包，需重新构建发布）
            if (ScriptOptions.Instance.HotkeyReload && StoneEngine.Input.GetKeyDown(KeyCode.F5))
            {
                if (IsPackageMode)
                {
                    ScriptDiagnosticsCollector.Warn(
                        "加密包模式下不支持热重载：脚本源码来自 .spak（内存解密），请改脚本后重新构建 Release。");
                }
                else
                {
                    ScriptDiagnosticsCollector.Info("收到 F5，手动触发热重载。");
                    Reload();
                }
            }

            // 防抖自动重载
            if (_reloadScheduled &&
                (DateTime.UtcNow - _lastFileChangeUtc).TotalMilliseconds >= ScriptOptions.Instance.ReloadDebounceMs)
            {
                _reloadScheduled = false;
                Reload();
            }

            // 主线程应用后台编译结果
            if (_pending != null)
            {
                var (result, elapsed) = _pending.Value;
                _pending = null;
                ApplyCompilation(result, elapsed);
            }

            _host.Update(gameTime);
            base.Update(gameTime);
        }

        /// <summary>固定步长：驱动全局脚本的 OnFixedUpdate。</summary>
        [EngineBottom(EngineBottomCategory.UpdateLoop,
            "脚本管理器固定步长驱动点，只能由引擎 FixedTick 链调用。")]
        void IFixedUpdateDriver.FixedUpdate(GameTime gameTime)
        {
            // 运行期守卫：脚本管理器本身也在驱动链上，不豁免
            ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.Script.ScriptManager.FixedUpdate",
                EngineBottomCategory.UpdateLoop,
                "脚本管理器固定步长驱动点，只能由引擎 FixedTick 链调用。");
            _host.FixedUpdate((float)gameTime.ElapsedGameTime.TotalSeconds);
        }

        // ===== 内部 =====

        private void ApplyCompilation(ScriptCompilation compilation, double compileElapsedMs)
        {
            ScriptReloadResult result;
            if (!compilation.Success)
            {
                // 编译失败：保留旧脚本运行，仅上报错误
                result = new ScriptReloadResult
                {
                    Success = false,
                    Errors = compilation.Errors.ToArray(),
                    ElapsedMs = compileElapsedMs
                };
                ScriptDiagnosticsCollector.Error($"脚本编译失败，保留旧脚本继续运行：\n{ScriptDiagnosticsCollector.FormatErrors(compilation.Errors)}\n" +
                    "提示：脚本与普通 C# 代码等价（受信代码），但只能引用当前工程已接入模块的命名空间（基础游戏对象与 " +
                    "Rendering / Script / Resources 必要模块；其余模块在工程模块配置/向导中启用）。" +
                    "若报 CS0234/CS0246（找不到命名空间/类型），先确认对应模块已启用并重新加载脚本；" +
                    "若报 CS0012，通常是模块公开 API 依赖的程序集未随构建部署（例如启用 Physics 需要 Aether.Physics2D）。" +
                    "IO / 进程 / 网络 / 反射 / 线程 / unsafe 语法均开放，" +
                    "运行期仅拦截非白名单程序集解析与原生库加载。" +
                    "[EngineBottom] 标注的底层入口只做观测上报、不阻断，请优先使用公开 API（组件 / 渲染管线 / 静态集合 API）。" +
                    "也可在模块配置保存后重开工程/重新进入预览，使生成的 .Scripts.csproj 与运行时引用集同步更新。");
            }
            else
            {
                try
                {
                    result = _host.ApplyReload(compilation);
                    if (result.Success)
                    {
                        ScriptDiagnosticsCollector.Info(
                            $"重载成功：{result.ScriptCount} 个全局脚本 / {result.BehaviourTypeCount} 个行为类型，" +
                            $"编译 {compileElapsedMs:F0}ms / 应用 {result.ElapsedMs:F0}ms。");
                    }
                    else
                    {
                        ScriptDiagnosticsCollector.Error(
                            $"重载失败：\n{ScriptDiagnosticsCollector.FormatErrors(result.Errors)}");
                    }
                }
                catch (Exception ex)
                {
                    result = new ScriptReloadResult
                    {
                        Success = false,
                        Errors = new[]
                        {
                            new ScriptCompileError { ErrorCode = "SE9003", Message = $"应用重载异常：{ex.Message}" }
                        },
                        ElapsedMs = compileElapsedMs
                    };
                    ScriptDiagnosticsCollector.Error($"应用重载异常：{ex.Message}");
                }
            }
            _lastResult = result;
            _compiling = false;
            Reloaded?.Invoke(result);
        }

        private void StartFileWatcher()
        {
            var dir = ScriptOptions.Instance.ScriptDirectory;
            if (!Directory.Exists(dir)) return;
            try
            {
                _watcher = new FileSystemWatcher(dir, "*.cs")
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName |
                                   NotifyFilters.DirectoryName | NotifyFilters.Size
                };
                _watcher.Changed += OnScriptFileChanged;
                _watcher.Created += OnScriptFileChanged;
                _watcher.Deleted += OnScriptFileChanged;
                _watcher.Renamed += OnScriptFileRenamed;
                _watcher.EnableRaisingEvents = true;
                ScriptDiagnosticsCollector.Info($"文件监视已启动：{dir}");
            }
            catch (Exception ex)
            {
                ScriptDiagnosticsCollector.Warn($"文件监视启动失败：{ex.Message}");
            }
        }

        private void OnScriptFileChanged(object sender, FileSystemEventArgs e)
        {
            if (IsIgnoredFile(e.FullPath)) return;
            _lastFileChangeUtc = DateTime.UtcNow;
            _reloadScheduled = true;
        }

        private void OnScriptFileRenamed(object sender, RenamedEventArgs e)
        {
            if (IsIgnoredFile(e.FullPath)) return;
            _lastFileChangeUtc = DateTime.UtcNow;
            _reloadScheduled = true;
        }

        private void OnEngineSceneChanged(object? sender, EventArgs e)
        {
            _host.NotifySceneChanged();
        }

        private static List<string> CollectScriptFiles()
        {
            var dir = ScriptOptions.Instance.ScriptDirectory;
            if (!Directory.Exists(dir)) return new List<string>();
            return Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                .Where(f => !IsIgnoredFile(f))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// 判定脚本文件是否应被忽略（临时文件 / 脚本目录内部嵌套的构建产物）。
        /// ⚠ 注意：脚本目录本身通常位于输出目录（如 bin\Debug\...\Scripts），
        /// 因此**不能**用「路径包含 \bin\ / \obj\」判断——那会把所有合法脚本误杀。
        /// 正确做法：只检查脚本目录**内部**是否存在 obj/bin/.vs 子目录段。
        /// </summary>
        private static bool IsIgnoredFile(string path)
        {
            var name = Path.GetFileName(path);
            if (name.StartsWith("~$", StringComparison.Ordinal)) return true;   // Office 临时锁文件
            if (name.StartsWith("_", StringComparison.Ordinal)) return true;     // IDE 临时文件
            if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return true;
            if (name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) return true;

            // 仅过滤脚本目录内部嵌套的构建产物子目录（脚本根目录自身在 bin/ 下是正常情况，不过滤）
            var root = ScriptOptions.Instance.ScriptDirectory.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                var relative = path.Substring(root.Length);
                foreach (var segment in relative.Split(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                {
                    if (segment.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
                        segment.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                        segment.Equals(".vs", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>释放：关闭文件监视、场景事件订阅与脚本宿主。</summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _watcher?.Dispose();
                _watcher = null;
                _engine.SceneStackChanged -= OnEngineSceneChanged;
                if (ReferenceEquals(ScriptHost.Ambient, _host)) ScriptHost.Ambient = null;
                try { _host.Shutdown(); } catch { /* 进程退出，忽略 */ }
            }
            base.Dispose(disposing);
        }
    }
}
