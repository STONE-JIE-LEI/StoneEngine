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
using System.Threading;
using System.Threading.Tasks;
using StoneEngine.Core;
using StoneEngine.Packaging;
using StoneEngine.Resources;
using StoneEngine.Runtime;
using StoneEngine.SceneAssets;
using StoneEngine.Script;
using StoneEngine.Script.Packaging;

namespace StoneEngine.Editor.Play
{
    /// <summary>
    /// 把当前工程快照构建成可独立运行的输出目录。
    /// <para>
    /// 采用“暂存目录 → 校验 → 原子替换”的顺序：任何一步失败都不会破坏上一次可运行的输出。
    /// 唯一跨重建保留的是输出目录里的 <c>Content/Saves/</c>（玩家存档）。
    /// </para>
    /// </summary>
    public static class PlayBuildService
    {
        /// <summary>构建缓存格式版本；修改缓冲/打包格式时递增，自动让旧缓存失效。</summary>
        private const string BuildCacheSchema = "1";
        /// <summary>执行构建。</summary>
        public static PlayBuildResult Build(PlayBuildRequest request, CancellationToken cancellationToken = default)
        {
            var log = new List<string>();
            var warnings = new List<string>();
            var stopwatch = Stopwatch.StartNew();
            string staging = string.Empty;
            bool moved = false;
            bool keepStaging = false;
            BuildPreflightResult? preflight = null;
            string? scriptPackageTemp = null;
            string? scriptKeyTemp = null;

            try
            {
                if (request == null) return Fail("构建请求为空。", log);
                var requestErrors = ValidateRequest(request);
                if (requestErrors.Count > 0) return Fail(requestErrors, log, warnings);

                request.Profile.Normalize();
                // ★ 模板装载源：预检与依赖扫描都会"装载场景文档"，必须指向本次构建工程的 Content。
                //   漏这一步 ⇒ 实例被装成 [模板缺失] 占位 ⇒ 预检误报"模板缺失"并阻断 F5（实测）。
                SceneAssetSerializer.TemplateSource = new FileNodeTemplateSource(request.ContentDirectory);
                preflight = BuildPreflight.Run(request);
                warnings.AddRange(preflight.Warnings);
                if (preflight.Errors.Count > 0)
                {
                    log.Add($"预检失败：{preflight.Errors.Count} 个错误。");
                    return Fail(preflight.Errors, log, warnings, CreateReport(preflight, stopwatch.Elapsed.TotalMilliseconds));
                }
                if (request.Profile.SingleFile && preflight.ScriptCount > 0)
                {
                    return Fail("单文件发布暂不支持运行时脚本（单文件内没有可供 Roslyn 引用的 DLL）。" +
                                "请关闭单文件，或移除 Scripts 后再发布。", log, warnings,
                        CreateReport(preflight, stopwatch.Elapsed.TotalMilliseconds));
                }
                log.Add($"预检通过：场景 {preflight.SceneCount}，资产引用 {preflight.References.Count}，" +
                        $"脚本 {preflight.ScriptCount}。");
                log.Add($"[耗时] 预检 {stopwatch.ElapsedMilliseconds} ms");
                if (preflight.UnreferencedAssets.Count > 0)
                    log.Add($"提示：assets.json 有 {preflight.UnreferencedAssets.Count} 个未被场景直接引用的资产" +
                            "（M1a 仍全量复制；裁剪将在后续启用）。");

                Directory.CreateDirectory(request.PlayRoot);
                string stagingRoot = Path.Combine(request.PlayRoot, ".staging");
                Directory.CreateDirectory(stagingRoot);

                string safeName = PlayBuildPaths.SafeProjectName(request.ProjectName);
                string finalDir = ResolveFinalDirectory(request, safeName);
                staging = Path.Combine(stagingRoot, safeName + "-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(staging);
                log.Add($"暂存目录：{staging}");

                cancellationToken.ThrowIfCancellationRequested();

                if (request.Profile.ScriptMode == ScriptPackagingMode.EncryptedPackage)
                {
                    BuildScriptPackage(request.ScriptsDirectory, out scriptPackageTemp, out scriptKeyTemp);
                    log.Add("脚本已加密打包（.spak）。");
                }

                // 1) 宿主
                if (request.Profile.SelfContained)
                {
                    bool cached = PublishSelfContainedPlayer(request, staging, finalDir, scriptKeyTemp, cancellationToken);
                    log.Add(cached
                        ? "已复用自包含 Player 缓存（宿主未变化）。"
                        : "已发布自包含 Player（win-x64）。");
                    log.Add($"[耗时] 宿主 {stopwatch.ElapsedMilliseconds} ms");
                }
                else
                {
                    var hostStats = CopyDirectoryIncremental(request.PlayerHostDirectory, staging, finalDir,
                        cancellationToken);
                    log.Add($"已复制 PlayerHost（增量：复制 {hostStats.Copied} / 硬链接 {hostStats.Linked}）。");
                }

                // 2) 内容
                string stagingContent = Path.Combine(staging, "Content");
                bool canPrune = request.Profile.PruneUnusedAssets && preflight != null && request.Registry != null;
                if (canPrune && preflight != null)
                {
                    var prune = AssetDependencyGraph.Build(
                        preflight.AssetEntries, preflight.References, request.ContentDirectory);
                    if (preflight.ScriptCount > 0)
                        warnings.Add("[Prune] 工程含脚本：脚本里的动态资源名无法静态扫描；" +
                                     "裁剪输出需在 Player 中实测，缺失资源请关闭裁剪或加入引用。");
                    CopyPrunedContent(request.ContentDirectory, stagingContent, prune,
                        Path.Combine(finalDir, "Content"), cancellationToken);
                    warnings.AddRange(prune.Warnings);
                    log.Add($"已按引用裁剪 Content：{prune.Entries.Count} 个资产（含 assets.json）。");
                }
                else
                {
                    if (request.Profile.PruneUnusedAssets && request.Registry == null)
                        warnings.Add("[Prune] 未提供组件注册表，无法安全计算引用闭包；本次跳过裁剪并复制完整 Content。");
                    var contentStats = CopyDirectoryIncremental(request.ContentDirectory, stagingContent,
                        Path.Combine(finalDir, "Content"), cancellationToken);
                    log.Add($"已复制 Content（增量：复制 {contentStats.Copied} / 硬链接 {contentStats.Linked}）。");
                }
                var sceneStats = CopyDirectoryIncremental(request.ScenesDirectory,
                    Path.Combine(staging, "Scenes"), Path.Combine(finalDir, "Scenes"), cancellationToken);
                log.Add($"已复制 Scenes（增量：复制 {sceneStats.Copied} / 硬链接 {sceneStats.Linked}）。");
                string stagingScripts = Path.Combine(staging, "Scripts");
                Directory.CreateDirectory(stagingScripts);
                if (request.Profile.ScriptMode == ScriptPackagingMode.EncryptedPackage)
                {
                    if (string.IsNullOrEmpty(scriptPackageTemp) || !File.Exists(scriptPackageTemp))
                        throw new InvalidOperationException("脚本包生成失败：临时 .spak 不存在。");
                    File.Copy(scriptPackageTemp, Path.Combine(stagingScripts, "scripts.spak"), overwrite: true);
                    log.Add("已写入 Scripts/scripts.spak。");
                }
                else if (Directory.Exists(request.ScriptsDirectory))
                {
                    var scriptStats = CopyDirectoryIncremental(request.ScriptsDirectory, stagingScripts,
                        Path.Combine(finalDir, "Scripts"), cancellationToken);
                    log.Add($"已复制 Content / Scenes / Scripts（明文；脚本增量：复制 {scriptStats.Copied} / 硬链接 {scriptStats.Linked}）。");
                }
                else
                {
                    log.Add("已复制 Content / Scenes（无脚本目录）。");
                }

                // 应用图标：复制成输出根的 game.ico，并写进 game.json/build-info。
                if (!string.IsNullOrWhiteSpace(request.Profile.IconPath))
                {
                    string iconSource = ResolveProjectRelative(request, request.Profile.IconPath);
                    File.Copy(iconSource, Path.Combine(staging, "game.ico"), overwrite: true);
                    request.Manifest.IconFile = "game.ico";
                    log.Add($"已复制应用图标：{Path.GetFileName(iconSource)} → game.ico");
                }

                // 3) 工程着色器
                warnings.AddRange(PlayShaderCompiler.CompileAll(
                    Path.Combine(staging, "Content"), staging, cancellationToken));
                log.Add("着色器产物处理完成。");

                // 4) 清单
                request.Manifest.Window ??= new GameWindowSettings();
                request.Manifest.Window.Normalize();
                request.Manifest.ScriptMode = request.Profile.ScriptMode == ScriptPackagingMode.EncryptedPackage
                    ? "EncryptedPackage" : "PlainFiles";
                request.Manifest.ScriptPackageFile = request.Profile.ScriptMode == ScriptPackagingMode.EncryptedPackage
                    ? "Scripts/scripts.spak" : string.Empty;
                request.Manifest.BuiltAtUtc = DateTime.UtcNow;
                string manifestPath = Path.Combine(staging, GameProjectManifest.FileName);
                request.Manifest.Save(manifestPath);
                WriteBuildInfo(staging, request);
                log.Add("已写入 game.json / build-info.json。");
                log.Add($"[耗时] 内容/清单 {stopwatch.ElapsedMilliseconds} ms");

                // 5) 校验
                var validation = GameProjectValidator.Validate(staging, manifestPath);
                warnings.AddRange(validation.Warnings);
                if (!validation.Ok)
                {
                    log.Add(validation.Summary());
                    return Fail(validation.Errors, log, warnings);
                }
                log.Add(validation.Summary());
                log.Add($"[耗时] 校验 {stopwatch.ElapsedMilliseconds} ms");

                // 6) 保留玩家存档（存档统一在 Content/Saves；旧输出回退根 Saves）
                string finalSaves = Path.Combine(finalDir, "Content", "Saves");
                if (!Directory.Exists(finalSaves)) finalSaves = Path.Combine(finalDir, "Saves");
                if (Directory.Exists(finalSaves))
                {
                    CopyDirectory(finalSaves, Path.Combine(staging, "Content", "Saves"), cancellationToken);
                    log.Add("已保留输出目录 Content/Saves/。");
                }

                // 7) 原子替换
                cancellationToken.ThrowIfCancellationRequested();
                if (Directory.Exists(finalDir))
                {
                    try { Directory.Delete(finalDir, recursive: true); }
                    catch (Exception ex)
                    {
                        keepStaging = true;
                        return Fail($"输出目录被占用，无法替换：{finalDir}（{ex.Message}）。" +
                                    $"新构建保留在：{staging}", log, warnings,
                            CreateReport(preflight, stopwatch.Elapsed.TotalMilliseconds));
                    }
                }
                Directory.Move(staging, finalDir);
                moved = true;
                log.Add($"输出完成：{finalDir}");
                log.Add($"[耗时] 原子替换 {stopwatch.ElapsedMilliseconds} ms");

                string packagePath = string.Empty;
                if (request.Profile.PackageAsZip)
                {
                    try
                    {
                        packagePath = finalDir + ".zip";
                        if (File.Exists(packagePath)) File.Delete(packagePath);
                        CreateZipPackage(finalDir, packagePath, safeName, cancellationToken);
                        log.Add($"ZIP 打包完成：{packagePath}");
                    }
                    catch (Exception ex)
                    {
                        packagePath = string.Empty;
                        warnings.Add($"ZIP 打包失败（输出目录仍可用）：{ex.GetType().Name}: {ex.Message}");
                    }
                }

                string distributionDir = string.Empty;
                string enginePackagePath = string.Empty;
                string gamePackagePath = string.Empty;
                if (request.Profile.Distribution == DistributionMode.EngineGamePackages)
                {
                    log.Add($"[耗时] 开始分发包 {stopwatch.ElapsedMilliseconds} ms");
                    var packages = CreateDistributionPackages(request, finalDir, safeName,
                        request.Profile.Version, cancellationToken);
                    distributionDir = packages.Directory;
                    enginePackagePath = packages.EnginePackage;
                    gamePackagePath = packages.GamePackage;
                    log.Add($"引擎包：{enginePackagePath}");
                    log.Add($"游戏包：{gamePackagePath}");
                    log.Add($"分发包：{distributionDir}");
                    log.Add($"[耗时] 分发包 {stopwatch.ElapsedMilliseconds} ms（含在总耗时内）");
                }

                var (outputFiles, outputBytes) = MeasureOutput(finalDir);
                var report = CreateReport(preflight, stopwatch.Elapsed.TotalMilliseconds,
                    outputFiles, outputBytes);
                log.Add(report.Summary());
                return new PlayBuildResult
                {
                    Success = true,
                    OutputDirectory = finalDir,
                    ExecutablePath = Path.Combine(finalDir, "StoneEngine.Player.exe"),
                    PackagePath = packagePath,
                    DistributionDirectory = distributionDir,
                    EnginePackagePath = enginePackagePath,
                    GamePackagePath = gamePackagePath,
                    Warnings = warnings,
                    Log = log,
                    Report = report,
                };
            }
            catch (OperationCanceledException)
            {
                log.Add("构建已取消。");
                return new PlayBuildResult
                {
                    Success = false,
                    Errors = new List<string> { "构建已取消。" },
                    Warnings = warnings,
                    Log = log,
                };
            }
            catch (Exception ex)
            {
                log.Add($"构建异常：{ex}");
                return Fail($"构建异常：{ex.GetType().Name}: {ex.Message}", log, warnings);
            }
            finally
            {
                if (!moved && !keepStaging && !string.IsNullOrEmpty(staging) && Directory.Exists(staging))
                {
                    try { Directory.Delete(staging, recursive: true); } catch { }
                }
                foreach (string? temp in new[] { scriptPackageTemp, scriptKeyTemp })
                {
                    if (string.IsNullOrEmpty(temp)) continue;
                    try { File.Delete(temp); } catch { }
                }
            }
        }

        private static List<string> ValidateRequest(PlayBuildRequest request)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(request.PlayRoot)) errors.Add("Play 根目录为空。");
            if (request.Profile.ScriptMode == ScriptPackagingMode.EncryptedPackage && !request.Profile.SelfContained)
                errors.Add("脚本加密包需要同时启用自包含发布（需要把密钥编入 Player）。");
            if (request.Profile.SingleFile && !request.Profile.SelfContained)
                errors.Add("单文件发布需要同时启用自包含发布。");
            if (request.Profile.Distribution == DistributionMode.EngineGamePackages)
            {
                string launcher = ResolveLauncherHost(request);
                if (!File.Exists(Path.Combine(launcher, "StoneEngine.Launcher.exe")))
                    errors.Add($"引擎包分发缺少 LauncherHost/StoneEngine.Launcher.exe：{launcher}");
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

        /// <summary>目录元数据哈希（文件名 + 长度 + 修改时间），用于宿主缓存；避免读 200MB 文件。</summary>
        private static string ComputeDirectoryMetadataHash(string directory)
        {
            using var sha = SHA256.Create();
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                var info = new FileInfo(file);
                string token = $"{Path.GetRelativePath(directory, file).Replace('\\', '/')}|{info.Length}|{info.LastWriteTimeUtc.Ticks}\n";
                byte[] bytes = Encoding.UTF8.GetBytes(token);
                sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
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

        private static void WriteBuildInfo(string staging, PlayBuildRequest request)
        {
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
            };
            File.WriteAllText(Path.Combine(staging, GameProjectManifest.BuildInfoFileName),
                JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true }));
        }

        private static void BuildScriptPackage(string scriptsDirectory,
            out string packagePath, out string keySourcePath)
        {
            if (!Directory.Exists(scriptsDirectory))
                throw new InvalidOperationException($"脚本目录不存在：{scriptsDirectory}");

            // 脚本内容不变时复用上一次的 .spak + 密钥源码：避免每次 F5 重新 Roslyn 编译/加密，
            // 也让后面的自包含发布缓存有稳定 key 可命中。
            string cacheRoot = BuildCacheRoot("ScriptPackages");
            string cacheKey = BuildCacheSchema + "-" + ComputeDirectoryContentHash(scriptsDirectory);
            string cachedPackage = Path.Combine(cacheRoot, cacheKey + ".spak");
            string cachedKey = Path.Combine(cacheRoot, cacheKey + ".key.g.cs");
            string suffix = Guid.NewGuid().ToString("N");
            packagePath = Path.Combine(Path.GetTempPath(), $"stone-scripts-{suffix}.spak");
            keySourcePath = Path.Combine(Path.GetTempPath(), $"stone-script-key-{suffix}.g.cs");
            if (File.Exists(cachedPackage) && File.Exists(cachedKey))
            {
                File.Copy(cachedPackage, packagePath, true);
                File.Copy(cachedKey, keySourcePath, true);
                return;
            }

            byte[] key = ScriptPackageCrypto.GenKey();
            if (!ScriptPackageBuilder.TryBuild(scriptsDirectory, key, out byte[]? package, out var errors))
            {
                string detail = string.Join("\n", errors
                    .Take(12)
                    .Select(e => $"{e.File}({e.Line},{e.Column}) {e.ErrorCode} {e.Message}"));
                throw new InvalidOperationException("脚本加密打包失败：\n" + detail);
            }

            package ??= Array.Empty<byte>();
            File.WriteAllBytes(packagePath, package);
            File.WriteAllText(keySourcePath, GenerateScriptKeySource(key), new UTF8Encoding(false));
            try
            {
                Directory.CreateDirectory(cacheRoot);
                File.Copy(packagePath, cachedPackage, true);
                File.Copy(keySourcePath, cachedKey, true);
            }
            catch { /* 缓存失败不影响本次构建 */ }
        }

        private static string GenerateScriptKeySource(byte[] key)
        {
            var (scrambled, mask) = ScriptPackageCrypto.Obfuscate(key);
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated by StoneEngine.Editor PlayBuildService />");
            sb.AppendLine("namespace StoneEngine.Script.Packaging");
            sb.AppendLine("{");
            sb.AppendLine("    internal static class ScriptPackageKey");
            sb.AppendLine("    {");
            sb.AppendLine("        private static readonly byte[] Scrambled = new byte[] {");
            sb.AppendLine("            " + string.Join(", ", scrambled.Select(b => "0x" + b.ToString("X2"))) + " };");
            sb.AppendLine("        private static readonly byte[] Mask = new byte[] {");
            sb.AppendLine("            " + string.Join(", ", mask.Select(b => "0x" + b.ToString("X2"))) + " };");
            sb.AppendLine("        internal static byte[] Key =>");
            sb.AppendLine("            StoneEngine.Script.Packaging.ScriptPackageCrypto.RestoreKey(Scrambled, Mask);");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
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

        private static (string Directory, string EnginePackage, string GamePackage) CreateDistributionPackages(
            PlayBuildRequest request, string finalDir, string safeName, string version,
            CancellationToken cancellationToken)
        {
            string dir = finalDir + "-packages";
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);

            // Launcher 是最小启动壳（框架依赖）；引擎/游戏包分离后用户只需要这三个文件。
            CopyDirectory(ResolveLauncherHost(request), dir, cancellationToken);

            string enginePackage = Path.Combine(dir, "engine.sepkg");
            string? engineTemp = null;
            try
            {
                // 引擎包通常 200MB+，内容只随宿主变化；按宿主指纹缓存，F5 只做一次 ZIP。
                string engineFingerprint = request.Profile.SelfContained
                    ? ComputeDistributionEngineFingerprint(finalDir)
                    : ComputeHostFingerprint(request.PlayerHostDirectory);
                string engineCacheKey = ComputeTextHash(
                    BuildCacheSchema + "|" + engineFingerprint + "|" + version +
                    "|" + request.Profile.SingleFile);
                string engineCacheRoot = BuildCacheRoot("EnginePackages");
                string engineCacheFile = Path.Combine(engineCacheRoot, engineCacheKey + ".sepkg");
                if (!File.Exists(engineCacheFile))
                {
                    string engineSource = request.PlayerHostDirectory;
                    if (request.Profile.SelfContained)
                    {
                        // 自包含发布把 Player 放在 staging/finalDir，不能再用模板 PlayerHost。
                        engineTemp = Path.Combine(Path.GetTempPath(),
                            "stone-engine-package-" + Guid.NewGuid().ToString("N"));
                        CopyEngineFilesOnly(finalDir, engineTemp, cancellationToken);
                        engineSource = engineTemp;
                    }
                    string tempPackage = engineCacheFile + ".tmp-" + Guid.NewGuid().ToString("N");
                    try
                    {
                        PackageArchive.Create(engineSource, tempPackage, PackageKind.Engine,
                            "StoneEngine", "1.0.0", "StoneEngine.Player.exe", cancellationToken);
                        Directory.CreateDirectory(engineCacheRoot);
                        if (File.Exists(engineCacheFile)) File.Delete(engineCacheFile);
                        File.Move(tempPackage, engineCacheFile);
                    }
                    catch
                    {
                        try { if (File.Exists(tempPackage)) File.Delete(tempPackage); } catch { }
                        throw;
                    }
                }
                File.Copy(engineCacheFile, enginePackage, true);
            }
            finally
            {
                if (engineTemp != null)
                {
                    try { Directory.Delete(engineTemp, true); } catch { }
                }
            }

            string gameStage = Path.Combine(Path.GetTempPath(),
                "stone-game-package-" + Guid.NewGuid().ToString("N"));
            string gamePackage = Path.Combine(dir, safeName + ".segpkg");
            try
            {
                Directory.CreateDirectory(gameStage);
                foreach (string file in new[] { "game.json", "build-info.json", "game.ico" })
                {
                    string source = Path.Combine(finalDir, file);
                    if (File.Exists(source)) File.Copy(source, Path.Combine(gameStage, file), true);
                }
                foreach (string sub in new[] { "Content", "Scenes", "Scripts" })
                {
                    string source = Path.Combine(finalDir, sub);
                    if (Directory.Exists(source))
                        CopyDirectory(source, Path.Combine(gameStage, sub), cancellationToken);
                }
                // 存档属于玩家数据，不进入分发包。
                string packagedSaves = Path.Combine(gameStage, "Content", "Saves");
                if (Directory.Exists(packagedSaves)) Directory.Delete(packagedSaves, true);

                PackageArchive.Create(gameStage, gamePackage, PackageKind.Game, safeName, version,
                    "game.json", cancellationToken);
            }
            finally
            {
                try { Directory.Delete(gameStage, true); } catch { }
            }

            return (dir, enginePackage, gamePackage);
        }

        private static void CopyEngineFilesOnly(string sourceDir, string destinationDir,
            CancellationToken cancellationToken)
        {            Directory.CreateDirectory(destinationDir);
            string root = Path.GetFullPath(sourceDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (string file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (IsGameDataRelativePath(rel)) continue;
                string target = Path.Combine(destinationDir, rel.Replace('/', Path.DirectorySeparatorChar));
                string? dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.Copy(file, target, true);
            }
        }

        private static bool IsGameDataRelativePath(string rel)
            => rel.Equals("game.json", StringComparison.OrdinalIgnoreCase)
               || rel.Equals("build-info.json", StringComparison.OrdinalIgnoreCase)
               || rel.Equals("game.ico", StringComparison.OrdinalIgnoreCase)
               || rel.Equals("player.log", StringComparison.OrdinalIgnoreCase)
               || rel.Equals("validation.log", StringComparison.OrdinalIgnoreCase)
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
