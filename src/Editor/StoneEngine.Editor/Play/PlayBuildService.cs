using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using StoneEngine.Core;
using StoneEngine.Packaging;
using StoneEngine.Resources;
using StoneEngine.Runtime;
using StoneEngine.SceneAssets;
using StoneEngine.Script;
using StoneEngine.Script.Packaging;
using StoneEngine.Script.Sandbox;

namespace StoneEngine.Editor.Play
{
    /// <summary>
    /// 把当前工程快照构建成可独立运行的输出目录。
    /// <para>
    /// 采用“暂存目录 → 校验 → 原子替换”的顺序：任何一步失败都不会破坏上一次可运行的输出。
    /// 唯一跨重建保留的是输出目录里的 <c>Content/Saves/</c>（玩家存档）。
    /// </para>
    /// </summary>
    public static partial class PlayBuildService
    {
        /// <summary>
        /// 构建缓存格式版本；修改输出组成/缓存键含义时递增，自动让旧缓存失效。
        /// v2（2026-12-17）：按模块配置裁剪宿主 + 模块签名进入缓存键 + deps 清理。
        /// </summary>
        private const string BuildCacheSchema = "3";

        private static List<string> ValidateRequest(PlayBuildRequest request)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(request.PlayRoot)) errors.Add("Play 根目录为空。");
            if (request.Profile.SingleFile && !request.Profile.SelfContained)
                errors.Add("单文件发布需要同时启用自包含发布。");
            // 所有构建都产出安全三包：<SafeName>.exe = 单文件 Launcher 存根 + 加密引擎载荷 + footer。
            // 因此任何 profile（F5 / Headless --build / Release）都需要 LauncherHost/StoneEngine.Launcher.exe。
            {
                string launcher = ResolveLauncherHost(request);
                string launcherStub = Path.Combine(launcher, "StoneEngine.Launcher.exe");
                if (!File.Exists(launcherStub))
                    errors.Add($"缺少 Launcher 存根：{launcherStub}。安全三包构建需要单文件 Launcher（请重新构建编辑器 / LauncherHost）。");
            }
            if (!string.IsNullOrWhiteSpace(request.Profile.IconPath))
            {
                string icon = ResolveProjectRelative(request, request.Profile.IconPath);
                if (!File.Exists(icon))
                    errors.Add($"应用图标不存在：{icon}");
                else if (!string.Equals(Path.GetExtension(icon), ".ico", StringComparison.OrdinalIgnoreCase))
                    errors.Add($"应用图标必须是 .ico：{icon}");
            }
            if (request.Profile.SelfContained)
            {
                if (string.IsNullOrWhiteSpace(request.PlayerProjectPath) ||
                    !File.Exists(request.PlayerProjectPath))
                    errors.Add("自包含发布需要 StoneEngine.Player.csproj；当前编辑器目录下找不到 Player 源码。");
            }
            else if (!Directory.Exists(request.PlayerHostDirectory))
                errors.Add($"PlayerHost 不存在：{request.PlayerHostDirectory}。请重新构建编辑器。");
            else
            {
                foreach (string required in new[]
                         {
                             "StoneEngine.Player.exe",
                             "StoneEngine.Player.dll",
                             "StoneEngine.Player.deps.json",
                             "StoneEngine.Player.runtimeconfig.json",
                         })
                {
                    if (!File.Exists(Path.Combine(request.PlayerHostDirectory, required)))
                        errors.Add($"PlayerHost 缺少 {required}。请重新构建编辑器。");
                }
            }
            // 显式模块配置：PlayerHost 是全量宿主，启动构建前先确认本次启用的模块程序集都在模板里；
            // 自包含路径由 publish 生成全量宿主，稍后由 Output 校验器检查最终产物。legacy(null) 不做此检查。
            if (request.Manifest?.EnabledModules != null && !request.Profile.SelfContained
                && Directory.Exists(request.PlayerHostDirectory))
            {
                foreach (string id in request.Manifest.EnabledModules)
                {
                    var definition = EngineModuleCatalog.Find(id);
                    if (definition == null) continue;
                    // 渲染程序集已由上面的宿主基线检查覆盖，避免重复报错。
                    if (string.Equals(definition.AssemblyName, "StoneEngine.Rendering", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!File.Exists(Path.Combine(request.PlayerHostDirectory, definition.AssemblyName + ".dll")))
                        errors.Add($"PlayerHost 缺少已启用模块的程序集：{definition.AssemblyName}.dll" +
                                   $"（模块「{definition.DisplayName}」/{definition.Id}）。" +
                                   "请重新构建编辑器以获得全量 PlayerHost，或调整工程的模块配置。");
                }
            }
            if (!Directory.Exists(request.ContentDirectory))
                errors.Add($"工程 Content 目录不存在：{request.ContentDirectory}");
            if (!Directory.Exists(request.ScenesDirectory))
                errors.Add($"工程 Scenes 目录不存在：{request.ScenesDirectory}");
            if (request.Manifest == null) errors.Add("GameProjectManifest 为空。");
            else errors.AddRange(request.Manifest.ValidateBasic());
            return errors;
        }

        private static string ResolveFinalDirectory(PlayBuildRequest request, string safeName)
        {
            string candidate = Path.Combine(request.PlayRoot, safeName);
            // 同名工程但不同源工程时加短哈希，避免互相覆盖。
            try
            {
                string manifest = Path.Combine(candidate, GameProjectManifest.FileName);
                if (Directory.Exists(candidate) && File.Exists(manifest))
                {
                    var existing = GameProjectManifest.Load(manifest);
                    if (!string.IsNullOrWhiteSpace(existing.SourceProject) &&
                        !string.IsNullOrWhiteSpace(request.SourceProjectPath) &&
                        !string.Equals(existing.SourceProject, request.SourceProjectPath, StringComparison.OrdinalIgnoreCase))
                    {
                        candidate = Path.Combine(request.PlayRoot, safeName + "-" + ShortHash(request.SourceProjectPath));
                    }
                }
            }
            catch { /* 旧清单损坏：直接覆盖 */ }
            return candidate;
        }

        private static string ShortHash(string text)
        {
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
            return Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
        }

        /// <summary>构建缓存根（LocalAppData；不可写时退回 TEMP）。</summary>
        private static string BuildCacheRoot(string kind)
        {
            string root;
            try
            {
                root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "StoneEngine", "BuildCache", kind);
            }
            catch
            {
                root = Path.Combine(Path.GetTempPath(), "StoneEngine", "BuildCache", kind);
            }
            Directory.CreateDirectory(root);
            return root;
        }

        /// <summary>目录内容哈希（文件名 + 字节），用于脚本包缓存。</summary>
        private static string ComputeDirectoryContentHash(string directory)
        {
            using var sha = SHA256.Create();
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                string rel = Path.GetRelativePath(directory, file).Replace('\\', '/');
                byte[] name = Encoding.UTF8.GetBytes(rel);
                sha.TransformBlock(name, 0, name.Length, null, 0);
                using var fs = File.OpenRead(file);
                byte[] buffer = new byte[64 * 1024];
                int read;
                while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
                    sha.TransformBlock(buffer, 0, read, null, 0);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
        }

        /// <summary>宿主指纹：全部文件“相对路径+长度”，再对引擎 DLL/Player.exe 做内容哈希。</summary>
        private static string ComputeHostFingerprint(string directory)
        {
            using var sha = SHA256.Create();
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                var info = new FileInfo(file);
                string rel = Path.GetRelativePath(directory, file).Replace('\\', '/');
                byte[] token = Encoding.UTF8.GetBytes($"{rel}|{info.Length}\n");
                sha.TransformBlock(token, 0, token.Length, null, 0);
                if (rel.StartsWith("StoneEngine.", StringComparison.OrdinalIgnoreCase)
                    && (rel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                        || rel.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                {
                    using var fs = File.OpenRead(file);
                    byte[] buffer = new byte[64 * 1024];
                    int read;
                    while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
                        sha.TransformBlock(buffer, 0, read, null, 0);
                }
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
        }

        private static string ComputeFileContentHash(string path)
        {
            using var sha = SHA256.Create();
            using var fs = File.OpenRead(path);
            return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
        }

        private static string ComputeTextHash(string text)
        {
            using var sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        }

        /// <summary>
        /// 模块独占的第三方运行时程序集（仅当该模块被排除时从输出根删除；MonoGame 共享的 SharpDX 等不在此列）。
        /// 模块自身程序集由其 <see cref="EngineModuleCatalog"/> 定义的 AssemblyName 移除。
        /// </summary>
        private static readonly IReadOnlyDictionary<string, string[]> ModuleExclusiveRuntimeAssemblies =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                [EngineModuleIds.Audio] = new[] { "NVorbis" },
                // Video：托管绑定 + FFmpeg 8.1 LGPL 原生库；原生库位于 runtimes/win-x64/native（RID 发布时平铺到根）。
                [EngineModuleIds.Video] = new[]
                {
                    "FFmpeg.AutoGen",
                    "Joshooaj.FFmpeg.LGPL.win-x64",
                    "avcodec-62", "avdevice-62", "avfilter-11", "avformat-62",
                    "avutil-60", "swresample-6", "swscale-9",
                },
                [EngineModuleIds.Physics] = new[] { "Aether.Physics2D" },
            };

        /// <summary>把模块 ID 列表格式化成日志/错误文本：显示名(ID)。</summary>
        private static string FormatModuleNames(IEnumerable<string> moduleIds)
            => string.Join("、", moduleIds.Select(id =>
            {
                var definition = EngineModuleCatalog.Find(id);
                return definition == null ? id : $"{definition.DisplayName}({id})";
            }));

        /// <summary>
        /// 在 staging 内应用显式模块配置：删除未启用模块的 DLL/PDB/XML（及模块独占第三方程序集），
        /// 并重写 <c>StoneEngine.Player.deps.json</c>。只改 staging，绝不碰 PlayerHost / 发布缓存 / 旧输出。
        /// </summary>
        private static (int RemovedFiles, bool DepsRewritten, string? Warning) ApplyModuleSelectionToStaging(
            string staging, IReadOnlyList<string> excludedModuleIds, CancellationToken cancellationToken)
        {
            var excludedAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in excludedModuleIds)
            {
                var definition = EngineModuleCatalog.Find(id);
                if (definition != null) excludedAssemblies.Add(definition.AssemblyName);
                if (ModuleExclusiveRuntimeAssemblies.TryGetValue(id, out string[]? exclusive))
                    foreach (string name in exclusive) excludedAssemblies.Add(name);
            }

            int removed = 0;
            foreach (string assemblyName in excludedAssemblies)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (string extension in new[] { ".dll", ".pdb", ".xml" })
                {
                    string path = Path.Combine(staging, assemblyName + extension);
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                        removed++;
                    }
                }

                // 原生运行时资产位于 runtimes/<rid>/native/：框架依赖输出不会平铺到根，需要单独清理。
                string runtimeRoot = Path.Combine(staging, "runtimes");
                if (Directory.Exists(runtimeRoot))
                {
                    string[] nativeMatches;
                    try { nativeMatches = Directory.GetFiles(runtimeRoot, assemblyName + ".*", SearchOption.AllDirectories); }
                    catch { nativeMatches = Array.Empty<string>(); }
                    foreach (string path in nativeMatches)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string ext = Path.GetExtension(path);
                        if (!ext.Equals(".dll", StringComparison.OrdinalIgnoreCase)
                            && !ext.Equals(".pdb", StringComparison.OrdinalIgnoreCase)
                            && !ext.Equals(".xml", StringComparison.OrdinalIgnoreCase))
                            continue;
                        try
                        {
                            File.Delete(path);
                            removed++;
                        }
                        catch
                        {
                            // 清理失败由后续依赖/校验兜底；不破坏原子输出。
                        }
                    }
                }
            }

            bool depsRewritten = false;
            string? warning = null;
            string depsPath = Path.Combine(staging, "StoneEngine.Player.deps.json");
            if (File.Exists(depsPath))
            {
                try
                {
                    depsRewritten = RewriteDepsJsonWithoutExcludedModules(depsPath, excludedAssemblies);
                }
                catch (Exception ex)
                {
                    warning = $"[模块裁剪] 清理 {Path.GetFileName(depsPath)} 失败（输出仍会保留旧依赖条目）：{ex.Message}";
                }
            }
            return (removed, depsRewritten, warning);
        }

        private static bool IsExcludedLibraryKey(string? libraryKey, HashSet<string> excludedAssemblies)
        {
            if (string.IsNullOrWhiteSpace(libraryKey)) return false;
            int slash = libraryKey.IndexOf('/');
            string name = (slash >= 0 ? libraryKey[..slash] : libraryKey).Trim();
            return excludedAssemblies.Contains(name);
        }

        private static bool RemoveExcludedDependencies(JsonObject libraryEntry,
            HashSet<string> excludedAssemblies)
        {
            if (libraryEntry["dependencies"] is not JsonObject dependencies) return false;
            bool changed = false;
            foreach (var dependency in dependencies.ToList())
            {
                if (!IsExcludedLibraryKey(dependency.Key, excludedAssemblies)) continue;
                dependencies.Remove(dependency.Key);
                changed = true;
            }
            return changed;
        }

        /// <summary>
        /// 从 deps.json 的 targets/libraries 以及各库 dependencies 中移除被排除程序集。
        /// 写入采用“临时文件 → 删除 staging 旧文件 → Move”：staging 旧文件可能是指向旧输出的硬链接。
        /// </summary>
        private static bool RewriteDepsJsonWithoutExcludedModules(string depsPath,
            HashSet<string> excludedAssemblies)
        {
            JsonNode? parsed = JsonNode.Parse(File.ReadAllText(depsPath));
            if (parsed is not JsonObject root) return false;
            bool changed = false;
            if (root["targets"] is JsonObject targets)
            {
                foreach (var target in targets)
                {
                    if (target.Value is not JsonObject libraries) continue;
                    foreach (var library in libraries.ToList())
                    {
                        if (IsExcludedLibraryKey(library.Key, excludedAssemblies))
                        {
                            libraries.Remove(library.Key);
                            changed = true;
                            continue;
                        }
                        if (library.Value is JsonObject entry &&
                            RemoveExcludedDependencies(entry, excludedAssemblies))
                        {
                            changed = true;
                        }
                    }
                }
            }
            if (root["libraries"] is JsonObject libraryList)
            {
                foreach (var library in libraryList.ToList())
                {
                    if (!IsExcludedLibraryKey(library.Key, excludedAssemblies)) continue;
                    libraryList.Remove(library.Key);
                    changed = true;
                }
            }
            if (!changed) return false;

            string json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            string temp = depsPath + ".module-tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, json, new UTF8Encoding(false));
                File.Delete(depsPath);
                File.Move(temp, depsPath);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
            return true;
        }

        private static void WriteBuildInfo(string staging, PlayBuildRequest request)
        {
            // 模块清单：legacy(null) 时实际随宿主输出的是全部模块；显式时写有效闭包与排除集。
            bool legacyModules = request.Manifest.EnabledModules == null;
            IReadOnlyList<string> includedModules = legacyModules
                ? EngineModuleCatalog.AllIds
                : request.Manifest.EnabledModules!;
            IReadOnlyList<string> excludedModules = legacyModules
                ? Array.Empty<string>()
                : EngineModuleCatalog.AllIds
                    .Where(id => !includedModules.Contains(id, StringComparer.OrdinalIgnoreCase))
                    .ToArray();
            var info = new
            {
                projectName = request.ProjectName,
                configuration = request.ConfigurationName,
                buildProfile = request.Profile?.Name ?? "Default",
                version = request.Profile?.Version ?? "1.0.0",
                productName = string.IsNullOrWhiteSpace(request.Profile?.ProductName)
                    ? request.ProjectName : request.Profile!.ProductName,
                selfContained = request.Profile?.SelfContained ?? false,
                singleFile = request.Profile?.SingleFile ?? false,
                scriptMode = request.Profile?.ScriptMode.ToString() ?? "PlainFiles",
                iconFile = request.Manifest.IconFile,
                sourceProject = request.SourceProjectPath,
                entryScene = request.Manifest.EntryScene,
                builtAtUtc = request.Manifest.BuiltAtUtc,
                player = "StoneEngine.Player",
                packagingMode = "secure-three",
                packageFormatVersion = SecurePackageConstants.FormatVersion,
                enabledModules = includedModules,
                excludedModules,
                moduleCatalogVersion = EngineModuleCatalog.CatalogVersion,
            };
            File.WriteAllText(Path.Combine(staging, GameProjectManifest.BuildInfoFileName),
                JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true }));
        }

        private static bool PublishSelfContainedPlayer(
            PlayBuildRequest request, string staging, string finalDir, string? scriptKeySourcePath,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 自包含 publish 是 F5 最慢的一步（dotnet publish + 200MB 运行时）。
            // 宿主文件/配置/密钥都没变时直接复用上次发布结果，避免每次 F5 重新 publish。
            string keySourceHash = string.IsNullOrEmpty(scriptKeySourcePath) || !File.Exists(scriptKeySourcePath)
                ? string.Empty
                : ComputeFileContentHash(scriptKeySourcePath);
            string cacheKey = ComputeTextHash(
                BuildCacheSchema +
                "|" + ComputeHostFingerprint(request.PlayerHostDirectory) +
                "|" + keySourceHash +
                "|" + request.ConfigurationName +
                "|" + request.Profile.SingleFile +
                "|" + request.PlayerProjectPath);
            string cacheRoot = BuildCacheRoot("PlayerPublish");
            string cacheDir = Path.Combine(cacheRoot, cacheKey);
            string cacheReady = Path.Combine(cacheDir, ".ready");
            bool cacheHit = File.Exists(cacheReady) && File.Exists(Path.Combine(cacheDir, "StoneEngine.Player.exe"));

            if (!cacheHit)
            {
                string temp = cacheDir + ".tmp-" + Guid.NewGuid().ToString("N");
                try
                {
                    if (Directory.Exists(temp)) Directory.Delete(temp, true);
                    Directory.CreateDirectory(temp);
                    RunSelfContainedPublish(request, temp, scriptKeySourcePath, cancellationToken);
                    File.WriteAllText(Path.Combine(temp, ".ready"), cacheKey, new UTF8Encoding(false));
                    Directory.CreateDirectory(cacheRoot);
                    if (Directory.Exists(cacheDir)) Directory.Delete(cacheDir, true);
                    Directory.Move(temp, cacheDir);
                }
                catch
                {
                    try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
                    throw;
                }
            }

            // 从缓存硬链接到 staging（上一份输出存在时可复用硬链接）。
            CopyDirectoryIncremental(cacheDir, staging, finalDir, cancellationToken);
            string stagingReady = Path.Combine(staging, ".ready");
            if (File.Exists(stagingReady)) File.Delete(stagingReady);

            // 自包含 publish 不会带 PlayerHost 里的构建工具；着色器 .fx→.mgfxo 仍需要 mgfxc。
            string buildTools = Path.Combine(request.PlayerHostDirectory, "StoneEngineBuildTools");
            if (Directory.Exists(buildTools))
                CopyDirectory(buildTools, Path.Combine(staging, "StoneEngineBuildTools"), cancellationToken);
            return cacheHit;
        }

        private static void RunSelfContainedPublish(PlayBuildRequest request, string outputDirectory,
            string? scriptKeySourcePath, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var psi = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(request.PlayerProjectPath) ?? AppContext.BaseDirectory,
            };
            foreach (string arg in new[]
                     {
                         "publish", request.PlayerProjectPath,
                         "-c", request.ConfigurationName,
                         "-r", "win-x64",
                         "--self-contained", "true",
                         request.Profile.SingleFile ? "-p:PublishSingleFile=true" : "-p:PublishSingleFile=false",
                         request.Profile.SingleFile ? "-p:IncludeNativeLibrariesForSelfExtract=true" : "-p:IncludeNativeLibrariesForSelfExtract=false",
                         "-p:DebugType=None",
                         "-p:GenerateDocumentationFile=false",
                         "-o", outputDirectory,
                         "-nodeReuse:false",
                         "--nologo",
                     })
                psi.ArgumentList.Add(arg);
            if (!string.IsNullOrEmpty(scriptKeySourcePath))
                psi.ArgumentList.Add("-p:STONE_SCRIPT_PACKAGE_KEY=" + scriptKeySourcePath);

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException("无法启动 dotnet publish。");
            // 子进程降优先级：自包含 publish 很重（MSBuild/Roslyn/复制运行时），不能和编辑器抢 CPU 让 UI 卡顿。
            try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { /* 平台/权限不支持时忽略 */ }
            // ★ 同时异步读取 stdout/stderr：旧实现顺序 ReadToEnd(stdout) 再读 stderr，若 stderr 先写满管道
            //   （4KB 缓冲区）dotnet 会阻塞在写 stderr、stdout 永不关闭 ⇒ 死锁（构建永久卡住、编辑器看似被堵死）。
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using var cancelReg = cancellationToken.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            });
            bool exited = false;
            try { exited = process.WaitForExit(600_000); }
            catch { /* 取消时 Kill 可能触发异常：交给下面统一判断 */ }
            if (!exited)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                throw new InvalidOperationException("dotnet publish 超时（10 分钟）。");
            }
            // 进程已退出 ⇒ 两个流必然收尾；GetResult 不会阻塞（读取任务可能先完成或同步收尾）。
            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();
            cancellationToken.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                string detail = string.Join("\n", new[] { stdout, stderr }
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .SelectMany(s => s.Split('\n'))
                    .TakeLast(12));
                throw new InvalidOperationException(
                    $"dotnet publish 失败（exit={process.ExitCode}）：{detail}");
            }
            if (!File.Exists(Path.Combine(outputDirectory, "StoneEngine.Player.exe")))
                throw new InvalidOperationException("dotnet publish 完成但输出目录缺少 StoneEngine.Player.exe。");
        }

        private static bool IsGameDataRelativePath(string rel)
            => rel.Equals("game.json", StringComparison.OrdinalIgnoreCase)
               || rel.Equals("build-info.json", StringComparison.OrdinalIgnoreCase)
               || rel.Equals("game.ico", StringComparison.OrdinalIgnoreCase)
               || rel.Equals("player.log", StringComparison.OrdinalIgnoreCase)
               || rel.Equals("validation.log", StringComparison.OrdinalIgnoreCase)
               || rel.Equals(SecurePackageConstants.ScriptsPackageFileName, StringComparison.OrdinalIgnoreCase)
               || rel.StartsWith("Content/", StringComparison.OrdinalIgnoreCase)
               || rel.StartsWith("Scenes/", StringComparison.OrdinalIgnoreCase)
               || rel.StartsWith("Scripts/", StringComparison.OrdinalIgnoreCase)
               || rel.StartsWith("Saves/", StringComparison.OrdinalIgnoreCase);

        /// <summary>最终输出中“引擎文件”的指纹（排除游戏数据）；用于引擎包缓存。</summary>
        private static string ComputeDistributionEngineFingerprint(string finalDir)
        {
            using var sha = SHA256.Create();
            string root = Path.GetFullPath(finalDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (string file in Directory.EnumerateFiles(finalDir, "*", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (IsGameDataRelativePath(rel)) continue;
                var info = new FileInfo(file);
                byte[] token = Encoding.UTF8.GetBytes($"{rel}|{info.Length}\n");
                sha.TransformBlock(token, 0, token.Length, null, 0);
                if (rel.StartsWith("StoneEngine.", StringComparison.OrdinalIgnoreCase)
                    && (rel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                        || rel.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                {
                    using var fs = File.OpenRead(file);
                    byte[] buffer = new byte[64 * 1024];
                    int read;
                    while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
                        sha.TransformBlock(buffer, 0, read, null, 0);
                }
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
        }

        private static string ResolveLauncherHost(PlayBuildRequest request)
        {
            if (!string.IsNullOrWhiteSpace(request.LauncherHostDirectory))
                return Path.GetFullPath(request.LauncherHostDirectory);
            return Path.Combine(AppContext.BaseDirectory, "LauncherHost");
        }

        private static void CopyPrunedContent(
            string sourceContent,
            string destinationContent,
            AssetPrunePlan plan,
            string previousContentRoot,
            CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(destinationContent);
            string sourceRoot = Path.GetFullPath(sourceContent)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (string relative in plan.RelativePaths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.Equals(relative, "assets.json", StringComparison.OrdinalIgnoreCase)) continue;
                string source = Path.GetFullPath(Path.Combine(sourceRoot,
                    relative.Replace('/', Path.DirectorySeparatorChar)));
                if (!source.StartsWith(sourceRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    plan.Warnings.Add($"[Prune] 资产路径越出 Content：{relative}");
                    continue;
                }
                if (!File.Exists(source))
                {
                    plan.Warnings.Add($"[Prune] 资产文件缺失：{relative}");
                    continue;
                }

                string target = Path.Combine(destinationContent,
                    relative.Replace('/', Path.DirectorySeparatorChar));
                string? targetDir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);
                CopyFileIncremental(source, target, previousContentRoot,
                    relative.Replace('/', Path.DirectorySeparatorChar), cancellationToken);
            }

            // 裁剪后必须重写 assets.json：否则运行时仍会尝试注册被裁掉的文件。
            var manifest = new AssetManifest
            {
                basePath = string.Empty,
                assets = plan.Entries.ToList(),
            };
            File.WriteAllText(Path.Combine(destinationContent, "assets.json"),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        }

        private static (int Copied, int Linked) CopyDirectoryIncremental(
            string source, string destination, string previousRoot, CancellationToken cancellationToken)
        {
            if (!Directory.Exists(source))
                throw new DirectoryNotFoundException($"源目录不存在：{source}");
            Directory.CreateDirectory(destination);
            int copied = 0, linked = 0;
            foreach (string dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, dir)));
            }
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string rel = Path.GetRelativePath(source, file);
                string target = Path.Combine(destination, rel);
                string? targetDir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);
                if (CopyFileIncremental(file, target, previousRoot, rel, cancellationToken))
                    linked++;
                else
                    copied++;
            }
            return (copied, linked);
        }

        /// <summary>
        /// 复制单个文件；若上一次输出中存在大小+mtime 相同的文件，优先用硬链接复用（不重复写盘）。
        /// 返回 true 表示用了硬链接。
        /// </summary>
        private static bool CopyFileIncremental(string source, string target, string previousRoot,
            string relativePath, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(target)) return false;
            try
            {
                string previous = Path.Combine(previousRoot, relativePath);
                if (File.Exists(previous) && SameFileStamp(source, previous)
                                      && CreateHardLink(target, previous, IntPtr.Zero))
                    return true;
            }
            catch { /* 跨卷/权限/不支持硬链接：回退普通复制 */ }
            File.Copy(source, target, overwrite: true);
            return false;
        }

        private static bool SameFileStamp(string a, string b)
        {
            try
            {
                var fa = new FileInfo(a);
                var fb = new FileInfo(b);
                return fa.Exists && fb.Exists && fa.Length == fb.Length
                       && fa.LastWriteTimeUtc.Ticks == fb.LastWriteTimeUtc.Ticks;
            }
            catch { return false; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateHardLink(string lpFileName, string lpExistingFileName,
            IntPtr lpSecurityAttributes);

        private static void CreateZipPackage(string directory, string zipPath, string rootName,
            CancellationToken cancellationToken)
        {
            using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            string root = Path.GetFullPath(directory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.StartsWith("Saves/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith("Content/Saves/", StringComparison.OrdinalIgnoreCase)) continue;
                archive.CreateEntryFromFile(file, $"{rootName}/{rel}", CompressionLevel.Optimal);
            }
        }

        private static string ResolveProjectRelative(PlayBuildRequest request, string path)
        {
            if (Path.IsPathRooted(path)) return Path.GetFullPath(path);
            string root = !string.IsNullOrWhiteSpace(request.SourceProjectPath)
                ? Path.GetDirectoryName(Path.GetFullPath(request.SourceProjectPath))!
                : request.ContentDirectory;
            return Path.GetFullPath(Path.Combine(root, path));
        }

        private static void CopyDirectory(string source, string destination, CancellationToken cancellationToken)
        {
            if (!Directory.Exists(source))
                throw new DirectoryNotFoundException($"源目录不存在：{source}");
            Directory.CreateDirectory(destination);
            foreach (string dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string rel = Path.GetRelativePath(source, dir);
                Directory.CreateDirectory(Path.Combine(destination, rel));
            }
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string rel = Path.GetRelativePath(source, file);
                string target = Path.Combine(destination, rel);
                string? targetDir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);
                File.Copy(file, target, overwrite: true);
            }
        }

        private static PlayBuildResult Fail(string error, List<string> log, List<string>? warnings = null,
            BuildReport? report = null)
            => Fail(new[] { error }, log, warnings, report);

        private static PlayBuildResult Fail(IEnumerable<string> errors, List<string> log, List<string>? warnings = null,
            BuildReport? report = null)
            => new()
            {
                Success = false,
                Errors = new List<string>(errors),
                Warnings = warnings ?? new List<string>(),
                Log = log,
                Report = report,
            };

        private static BuildReport CreateReport(BuildPreflightResult? preflight, double elapsedMs,
            int outputFiles = 0, long outputBytes = 0)
            => new()
            {
                Errors = preflight?.Errors ?? new List<string>(),
                Warnings = preflight?.Warnings ?? new List<string>(),
                SceneCount = preflight?.SceneCount ?? 0,
                AssetCount = preflight?.AssetCount ?? 0,
                AssetReferenceCount = preflight?.References.Count ?? 0,
                UnreferencedAssetCount = preflight?.UnreferencedAssets.Count ?? 0,
                ScriptCount = preflight?.ScriptCount ?? 0,
                OutputFileCount = outputFiles,
                OutputBytes = outputBytes,
                ElapsedMs = elapsedMs,
            };

        private static (int Files, long Bytes) MeasureOutput(string directory)
        {
            try
            {
                int files = 0;
                long bytes = 0;
                foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                {
                    files++;
                    try { bytes += new FileInfo(file).Length; } catch { }
                }
                return (files, bytes);
            }
            catch
            {
                return (0, 0);
            }
        }
    }
}
