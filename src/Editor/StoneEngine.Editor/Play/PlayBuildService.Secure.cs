using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using StoneEngine.Core;
using StoneEngine.Packaging;
using StoneEngine.Runtime;
using StoneEngine.SceneAssets;
using StoneEngine.Script;
using StoneEngine.Script.Packaging;
using StoneEngine.Script.Sandbox;

namespace StoneEngine.Editor.Play
{
    public static partial class PlayBuildService
    {
        /// <summary>
        /// 执行安全三包构建（所有 PlayBuildService 构建统一入口：F5 / Headless --build / Release）。
        /// <para>
        /// 最终输出目录只有三个文件：
        /// <c>&lt;SafeName&gt;.exe</c>（单文件 Launcher 存根 + 加密引擎载荷 + footer）、
        /// <c>&lt;SafeName&gt;.gpkg</c>（加密游戏资产包）、
        /// <c>&lt;SafeName&gt;.spak</c>（加密脚本包，K_game 与资产包一致）。
        /// 明文只存在于构建期临时 .staging 工作目录（成功/失败都会清理）；不再输出 Content/Scenes/Scripts。
        /// </para>
        /// </summary>
        public static PlayBuildResult Build(PlayBuildRequest request, CancellationToken cancellationToken = default)
        {
            var log = new List<string>();
            var warnings = new List<string>();
            var stopwatch = Stopwatch.StartNew();
            string staging = string.Empty;       // 最终三包 staging
            string plainStaging = string.Empty;  // 构建期明文工作目录（临时）
            string stagingRoot = string.Empty;
            bool moved = false;
            bool keepStaging = false;
            BuildPreflightResult? preflight = null;

            try
            {
                if (request == null) return Fail("构建请求为空。", log);

                // —— 模块配置（显式 EnabledModules）——（保持 task-9 语义）
                if (request.Manifest?.EnabledModules != null)
                {
                    var moduleErrors = EngineModuleCatalog.Validate(request.Manifest.EnabledModules)
                        .Where(e => !e.Contains("依赖未启用的", StringComparison.Ordinal))
                        .Select(e => "模块配置错误：" + e)
                        .ToList();
                    if (moduleErrors.Count > 0) return Fail(moduleErrors, log, warnings);

                    var requestedModules = request.Manifest.EnabledModules.ToList();
                    var effectiveModules = EngineModuleCatalog.ResolveEnabled(requestedModules);
                    request.Manifest.EnabledModules = effectiveModules.ToList();
                    var autoAddedModules = effectiveModules
                        .Where(id => !requestedModules.Contains(id, StringComparer.OrdinalIgnoreCase))
                        .ToList();
                    if (autoAddedModules.Count > 0)
                        log.Add("模块配置已自动补齐依赖：" + FormatModuleNames(autoAddedModules));

                    var excludedForSingleFile = EngineModuleCatalog.AllIds
                        .Where(id => !effectiveModules.Contains(id, StringComparer.OrdinalIgnoreCase))
                        .ToList();
                    if (request.Profile?.SingleFile == true && excludedForSingleFile.Count > 0)
                    {
                        return Fail(
                            "单文件发布无法按模块配置裁剪：单文件会把全部模块代码编入 exe，未启用模块无法被排除" +
                            $"（当前未启用：{FormatModuleNames(excludedForSingleFile)}）。" +
                            "请关闭单文件发布（SelfContained 非单文件会按模块裁剪输出 DLL），或启用全部模块后重试。",
                            log, warnings);
                    }
                }

                var requestErrors = ValidateRequest(request);
                if (requestErrors.Count > 0) return Fail(requestErrors, log, warnings);

                request.Profile.Normalize();
                bool moduleLegacy = request.Manifest?.EnabledModules == null;
                IReadOnlyList<string> enabledModuleIds = moduleLegacy
                    ? EngineModuleCatalog.AllIds
                    : EngineModuleCatalog.ResolveEnabled(request.Manifest!.EnabledModules);
                IReadOnlyList<string> excludedModuleIds = moduleLegacy
                    ? Array.Empty<string>()
                    : EngineModuleCatalog.AllIds
                        .Where(id => !enabledModuleIds.Contains(id, StringComparer.OrdinalIgnoreCase))
                        .ToArray();
                string moduleSignature = EngineModuleCatalog.GetSignature(moduleLegacy ? null : enabledModuleIds);
                var moduleScriptScope = ScriptReferenceScope.FromEnabledModules(moduleLegacy ? null : enabledModuleIds);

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
                stagingRoot = Path.Combine(request.PlayRoot, ".staging");
                Directory.CreateDirectory(stagingRoot);
                string safeName = PlayBuildPaths.SafeProjectName(request.ProjectName);
                string finalDir = ResolveFinalDirectory(request, safeName);

                string runId = Guid.NewGuid().ToString("N");
                staging = Path.Combine(stagingRoot, safeName + "-" + runId);
                Directory.CreateDirectory(staging);
                plainStaging = Path.Combine(stagingRoot, ".work-" + safeName + "-" + runId);
                Directory.CreateDirectory(plainStaging);
                log.Add($"暂存目录（最终三包）：{staging}");
                log.Add($"明文工作目录（临时，构建结束清理）：{plainStaging}");
                cancellationToken.ThrowIfCancellationRequested();

                // 1) 宿主（全量 PlayerHost 或 SelfContained publish）→ 明文工作目录；随后按模块裁剪。
                if (request.Profile.SelfContained)
                {
                    bool cached = PublishSelfContainedPlayer(request, plainStaging, finalDir, null, cancellationToken);
                    log.Add(cached
                        ? "已复用自包含 Player 缓存（宿主未变化）。"
                        : "已发布自包含 Player（win-x64）。");
                    log.Add($"[耗时] 宿主 {stopwatch.ElapsedMilliseconds} ms");
                }
                else
                {
                    var hostStats = CopyDirectoryIncremental(request.PlayerHostDirectory, plainStaging, finalDir,
                        cancellationToken);
                    log.Add($"已复制 PlayerHost（增量：复制 {hostStats.Copied} / 硬链接 {hostStats.Linked}）。");
                }
                if (!moduleLegacy && excludedModuleIds.Count > 0)
                {
                    var trim = ApplyModuleSelectionToStaging(plainStaging, excludedModuleIds, cancellationToken);
                    log.Add($"已按模块配置裁剪宿主：排除 {FormatModuleNames(excludedModuleIds)}；" +
                            $"删除 {trim.RemovedFiles} 个文件" +
                            (trim.DepsRewritten ? "，已重写 StoneEngine.Player.deps.json。" : "。"));
                    if (!string.IsNullOrEmpty(trim.Warning)) warnings.Add(trim.Warning);
                }

                // 2) 游戏资产：Content（排除 Saves）、Scenes、game.ico → 明文工作目录（随后进 .gpkg）
                string stagingContent = Path.Combine(plainStaging, "Content");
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
                // 存档属于用户数据，不进安全包；旧输出存档在替换前迁移到 userData（见 MigrateLegacySaves）。
                string workContentSaves = Path.Combine(stagingContent, "Saves");
                if (Directory.Exists(workContentSaves))
                {
                    Directory.Delete(workContentSaves, recursive: true);
                    log.Add("已从资产包排除 Content/Saves/（存档不进包）。");
                }
                string workRootSaves = Path.Combine(plainStaging, "Saves");
                if (Directory.Exists(workRootSaves))
                {
                    Directory.Delete(workRootSaves, recursive: true);
                    log.Add("已从资产包排除根 Saves/。");
                }
                var sceneStats = CopyDirectoryIncremental(request.ScenesDirectory,
                    Path.Combine(plainStaging, "Scenes"), Path.Combine(finalDir, "Scenes"), cancellationToken);
                log.Add($"已复制 Scenes（增量：复制 {sceneStats.Copied} / 硬链接 {sceneStats.Linked}）。");

                // 应用图标：复制为资产根 game.ico，并写进 game.json/build-info。
                if (!string.IsNullOrWhiteSpace(request.Profile.IconPath))
                {
                    string iconSource = ResolveProjectRelative(request, request.Profile.IconPath);
                    File.Copy(iconSource, Path.Combine(plainStaging, "game.ico"), overwrite: true);
                    request.Manifest.IconFile = "game.ico";
                    log.Add($"已复制应用图标：{Path.GetFileName(iconSource)} → game.ico");
                }

                // 3) 工程着色器（必须在资产加密前完成；.mgfxo 进入资产包）
                warnings.AddRange(PlayShaderCompiler.CompileAll(stagingContent, plainStaging, cancellationToken));
                log.Add("着色器产物处理完成。");

                // 4) 清单：安全模式固定脚本包 + EncryptedPackage；不再写明文 Scripts/。
                request.Manifest.Window ??= new GameWindowSettings();
                request.Manifest.Window.Normalize();
                request.Manifest.ScriptMode = "EncryptedPackage";
                request.Manifest.ScriptPackageFile = SecurePackageConstants.ScriptsPackageFileName;
                request.Manifest.BuiltAtUtc = DateTime.UtcNow;
                string manifestPath = Path.Combine(plainStaging, GameProjectManifest.FileName);
                request.Manifest.Save(manifestPath);
                WriteBuildInfo(plainStaging, request);
                log.Add("已写入 game.json / build-info.json（将进入资产包）。");

                // 5) 资产包缓存决策：命中则复用 .gpkg 及其 K_game；否则生成新随机 K_game。
                string assetFingerprint = ComputeAssetPackageCacheFingerprint(plainStaging, request, moduleSignature);
                string gamePackageCacheRoot = BuildCacheRoot("GamePackages");
                string cachedGamePackage = Path.Combine(gamePackageCacheRoot, assetFingerprint + ".gpkg");
                bool gameCacheHit = false;
                byte[] gameKey = Array.Empty<byte>();
                if (File.Exists(cachedGamePackage))
                {
                    try
                    {
                        var cachedInfo = SecureGamePackage.Open(cachedGamePackage);
                        if (cachedInfo.DataKey.Length == SecurePackagePlatformKey.KeySize
                            && cachedInfo.EntryPaths.Contains(GameProjectManifest.FileName, StringComparer.OrdinalIgnoreCase))
                        {
                            gameKey = cachedInfo.DataKey;
                            gameCacheHit = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        warnings.Add($"游戏资产包缓存无效，将重新生成：{ex.GetType().Name}: {ex.Message}");
                        try { File.Delete(cachedGamePackage); } catch { }
                    }
                }
                if (!gameCacheHit) gameKey = SecurePackageWriter.GenerateGameKey();

                // 6) 脚本包（总是生成；空脚本也生成合法 SPK1；与资产包共用同一 K_game）。
                string workScriptPackage = Path.Combine(plainStaging, SecurePackageConstants.ScriptsPackageFileName);
                bool scriptCacheHit = BuildSecureScriptPackage(request.ScriptsDirectory, moduleSignature,
                    moduleScriptScope, gameKey, workScriptPackage, log, cancellationToken);

                // 7) 明文工作目录整体校验（宿主 + 资产 + scripts.spak；hostDirectory 与游戏数据同处 plainStaging）。
                var validation = GameProjectValidator.Validate(plainStaging, manifestPath);
                warnings.AddRange(validation.Warnings);
                if (!validation.Ok)
                {
                    log.Add(validation.Summary());
                    return Fail(validation.Errors, log, warnings, CreateReport(preflight, stopwatch.Elapsed.TotalMilliseconds));
                }
                log.Add(validation.Summary());
                log.Add($"[耗时] 校验 {stopwatch.ElapsedMilliseconds} ms");

                // 8) 旧明文输出存档迁移（替换 finalDir 前）→ userData Saves；不把 Saves 放进三包。
                MigrateLegacySaves(finalDir, request.ProjectName, log, warnings, cancellationToken);

                // 9) 资产包 .gpkg（缓存命中复制；否则生成并写缓存）。
                string gamePackagePath = Path.Combine(staging, safeName + SecurePackageConstants.GamePackageExtension);
                if (gameCacheHit)
                {
                    File.Copy(cachedGamePackage, gamePackagePath, overwrite: true);
                    var verified = SecureGamePackage.Open(gamePackagePath);
                    gameKey = verified.DataKey;
                    log.Add($"已复用游戏资产包缓存（{Path.GetFileName(cachedGamePackage)}）→ {Path.GetFileName(gamePackagePath)}。");
                }
                else
                {
                    Directory.CreateDirectory(gamePackageCacheRoot);
                    string tempPackage = cachedGamePackage + ".tmp-" + Guid.NewGuid().ToString("N");
                    try
                    {
                        SecurePackageWriter.CreateGamePackage(plainStaging, tempPackage, gameKey,
                            request.ProjectName, request.Profile.Version, IncludeGameAssetEntry, cancellationToken);
                        var verified = SecureGamePackage.Open(tempPackage);
                        if (verified.EntryCount <= 0
                            || !verified.EntryPaths.Contains(GameProjectManifest.FileName, StringComparer.OrdinalIgnoreCase)
                            || !verified.EntryPaths.Contains("Content/assets.json", StringComparer.OrdinalIgnoreCase)
                            || !verified.EntryPaths.Any(p => p.StartsWith("Scenes/", StringComparison.OrdinalIgnoreCase)))
                        {
                            throw new InvalidDataException("游戏资产包缺少必需条目（game.json / Content/assets.json / Scenes/**）。");
                        }
                        if (File.Exists(cachedGamePackage)) File.Delete(cachedGamePackage);
                        File.Move(tempPackage, cachedGamePackage);
                        File.Copy(cachedGamePackage, gamePackagePath, overwrite: true);
                        log.Add($"已生成游戏资产包（{verified.EntryCount} 个条目；K_game 已用 K0 包装在 header）。");
                    }
                    finally
                    {
                        try { if (File.Exists(tempPackage)) File.Delete(tempPackage); } catch { }
                    }
                }

                // 10) 引擎载荷（缓存/生成）+ 追加到单文件 Launcher 存根 → <SafeName>.exe。
                string engineCacheKey = ComputeEnginePayloadCacheKey(plainStaging, moduleSignature);
                string engineCacheRoot = BuildCacheRoot("EnginePayloads");
                string cachedEnginePayload = Path.Combine(engineCacheRoot, engineCacheKey + ".sep2");
                string launcherStub = ResolveLauncherStub(request);
                string exePath = Path.Combine(staging, safeName + SecurePackageConstants.EngineBundleExtension);
                bool engineCacheHit = false;
                EngineBundleInfo? engineInfo = null;
                if (File.Exists(cachedEnginePayload))
                {
                    try
                    {
                        SecureEngineBundle.AppendPayload(launcherStub, cachedEnginePayload, exePath);
                        engineInfo = SecureEngineBundle.ReadInfo(exePath);
                        engineCacheHit = true;
                    }
                    catch (Exception ex)
                    {
                        warnings.Add($"引擎载荷缓存无效，将重新生成：{ex.GetType().Name}: {ex.Message}");
                        try { if (File.Exists(cachedEnginePayload)) File.Delete(cachedEnginePayload); } catch { }
                        try { if (File.Exists(exePath)) File.Delete(exePath); } catch { }
                    }
                }
                if (!engineCacheHit)
                {
                    Directory.CreateDirectory(engineCacheRoot);
                    string tempPayload = cachedEnginePayload + ".tmp-" + Guid.NewGuid().ToString("N");
                    try
                    {
                        SecurePackageWriter.CreateEnginePayload(plainStaging, tempPayload,
                            "StoneEngine", "1.0.0", IncludeEnginePayloadEntry, cancellationToken);
                        if (File.Exists(cachedEnginePayload)) File.Delete(cachedEnginePayload);
                        File.Move(tempPayload, cachedEnginePayload);
                        SecureEngineBundle.AppendPayload(launcherStub, cachedEnginePayload, exePath);
                        engineInfo = SecureEngineBundle.ReadInfo(exePath);
                        if (engineInfo.EntryCount <= 0)
                            throw new InvalidDataException("引擎载荷为空。");
                        log.Add($"已生成引擎包（{engineInfo.EntryCount} 个条目；自解压 exe；K0 加密载荷）。");
                    }
                    finally
                    {
                        try { if (File.Exists(tempPayload)) File.Delete(tempPayload); } catch { }
                    }
                }
                else
                {
                    log.Add($"已复用引擎载荷缓存（{Path.GetFileName(cachedEnginePayload)}）并追加到 Launcher 存根。");
                }
                engineInfo ??= SecureEngineBundle.ReadInfo(exePath);

                // 11) 脚本包 .spak 写入输出 staging，并用 K_game 做最终可读性校验。
                string scriptPackagePath = Path.Combine(staging, safeName + SecurePackageConstants.ScriptPackageExtension);
                File.Copy(workScriptPackage, scriptPackagePath, overwrite: true);
                byte[] scriptPackageBytes = File.ReadAllBytes(scriptPackagePath);
                if (!ScriptPackageReader.TryRead(scriptPackageBytes, gameKey, out _, out string scriptError))
                    throw new InvalidDataException("生成的脚本包校验失败：" + scriptError);
                log.Add(scriptCacheHit
                    ? $"已复用脚本包缓存 → {Path.GetFileName(scriptPackagePath)}（K_game 加密，{scriptPackageBytes.Length} 字节）。"
                    : $"已写入脚本包 {Path.GetFileName(scriptPackagePath)}（K_game 加密，{scriptPackageBytes.Length} 字节）。");

                // 12) 最终输出必须恰好三个文件（无 Content/Scenes/Scripts/game.json/Player.exe 明文）。
                var stagedFiles = Directory.EnumerateFiles(staging, "*", SearchOption.TopDirectoryOnly)
                    .Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                if (stagedFiles.Count != 3)
                    throw new InvalidOperationException("安全三包输出应恰为 3 个文件，实际：" + string.Join(", ", stagedFiles));

                // 13) 原子替换（失败不破坏旧三包/旧输出；明文工作目录由 finally 清理）。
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
                log.Add($"输出完成（三包）：{finalDir}");
                log.Add($"[耗时] 原子替换 {stopwatch.ElapsedMilliseconds} ms");

                // 14) 可选 ZIP：只压缩三个安全包（不产生明文内容）。
                string packagePath = string.Empty;
                if (request.Profile.PackageAsZip)
                {
                    try
                    {
                        packagePath = finalDir + ".zip";
                        if (File.Exists(packagePath)) File.Delete(packagePath);
                        CreateZipPackage(finalDir, packagePath, safeName, cancellationToken);
                        log.Add($"ZIP 打包完成（仅含三包）：{packagePath}");
                    }
                    catch (Exception ex)
                    {
                        packagePath = string.Empty;
                        warnings.Add($"ZIP 打包失败（三包目录仍可用）：{ex.GetType().Name}: {ex.Message}");
                    }
                }

                var (outputFiles, outputBytes) = MeasureOutput(finalDir);
                var report = CreateReport(preflight, stopwatch.Elapsed.TotalMilliseconds, outputFiles, outputBytes);
                log.Add(report.Summary());
                return new PlayBuildResult
                {
                    Success = true,
                    OutputDirectory = finalDir,
                    ExecutablePath = Path.Combine(finalDir, safeName + SecurePackageConstants.EngineBundleExtension),
                    PackagePath = packagePath,
                    DistributionDirectory = finalDir,
                    EnginePackagePath = Path.Combine(finalDir, safeName + SecurePackageConstants.EngineBundleExtension),
                    GamePackagePath = Path.Combine(finalDir, safeName + SecurePackageConstants.GamePackageExtension),
                    ScriptPackagePath = Path.Combine(finalDir, safeName + SecurePackageConstants.ScriptPackageExtension),
                    EnabledModules = request.Manifest.EnabledModules?.ToList(),
                    ExcludedModules = excludedModuleIds.ToList(),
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
                if (!string.IsNullOrEmpty(plainStaging) && Directory.Exists(plainStaging))
                {
                    try { Directory.Delete(plainStaging, recursive: true); } catch { }
                }
                if (!string.IsNullOrEmpty(stagingRoot) && Directory.Exists(stagingRoot))
                {
                    try
                    {
                        if (!Directory.EnumerateFileSystemEntries(stagingRoot).Any())
                            Directory.Delete(stagingRoot);
                    }
                    catch { }
                }
            }
        }

        private static string ResolveLauncherStub(PlayBuildRequest request)
            => Path.Combine(ResolveLauncherHost(request), "StoneEngine.Launcher.exe");

        /// <summary>游戏资产包条目：game.json/build-info/game.ico + Content/**（无 Saves）+ Scenes/**；排除脚本包/引擎/临时文件。</summary>
        private static bool IncludeGameAssetEntry(string rel)
        {
            if (rel.Equals("game.json", StringComparison.OrdinalIgnoreCase)
                || rel.Equals("build-info.json", StringComparison.OrdinalIgnoreCase)
                || rel.Equals("game.ico", StringComparison.OrdinalIgnoreCase))
                return true;
            if (rel.Equals("Content/Saves", StringComparison.OrdinalIgnoreCase)
                || rel.StartsWith("Content/Saves/", StringComparison.OrdinalIgnoreCase))
                return false;
            return rel.StartsWith("Content/", StringComparison.OrdinalIgnoreCase)
                   || rel.StartsWith("Scenes/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>引擎载荷条目：明文工作目录中除游戏数据/脚本包/资产/日志之外的全部文件（含 BuildTools）。</summary>
        private static bool IncludeEnginePayloadEntry(string rel)
            => !IsGameDataRelativePath(rel)
               && !rel.Equals(SecurePackageConstants.ScriptsPackageFileName, StringComparison.OrdinalIgnoreCase);

        /// <summary>资产包缓存键：稳定 manifest + 资产文件元数据（.mgfxo 用内容哈希）+ 模块签名 + 格式/平台 key 版本。</summary>
        private static string ComputeAssetPackageCacheFingerprint(string plainStaging, PlayBuildRequest request,
            string moduleSignature)
        {
            using var sha = SHA256.Create();
            void Add(string text)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
            }

            Add(BuildCacheSchema + "|assetpkg|" + SecurePackageConstants.FormatVersion
                + "|keyv" + SecurePackagePlatformKey.KeyVersion + "|" + moduleSignature);
            var manifest = request.Manifest;
            DateTime builtAt = manifest.BuiltAtUtc;
            manifest.BuiltAtUtc = DateTime.UnixEpoch;
            string stableManifest;
            try { stableManifest = JsonSerializer.Serialize(manifest); }
            finally { manifest.BuiltAtUtc = builtAt; }
            Add("|manifest|" + stableManifest);
            Add("|build|" + request.SourceProjectPath + "|" + request.ConfigurationName
                + "|" + request.Profile.Name + "|" + request.Profile.Version + "|" + request.Profile.ProductName
                + "|" + request.Profile.SelfContained + "|" + request.Profile.SingleFile
                + "|" + request.Profile.PruneUnusedAssets + "|" + request.Profile.ScriptMode
                + "|" + request.Profile.IconPath);

            string root = Path.GetFullPath(plainStaging).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (!IncludeGameAssetEntry(rel)) continue;
                if (rel.Equals(GameProjectManifest.FileName, StringComparison.OrdinalIgnoreCase)
                    || rel.Equals(GameProjectManifest.BuildInfoFileName, StringComparison.OrdinalIgnoreCase))
                    continue; // 稳定 manifest 已入库；build-info 的 builtAtUtc 是易变字段
                var info = new FileInfo(file);
                Add("|" + rel + "|" + info.Length + "|");
                if (rel.EndsWith(".mgfxo", StringComparison.OrdinalIgnoreCase))
                    Add(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))));
                else
                    Add(info.LastWriteTimeUtc.Ticks.ToString());
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
        }

        /// <summary>引擎载荷缓存键：明文工作目录的引擎文件指纹（含模块签名/格式/K0 版本）。</summary>
        private static string ComputeEnginePayloadCacheKey(string plainStaging, string moduleSignature)
            => ComputeTextHash(BuildCacheSchema + "|enginepkg|" + SecurePackageConstants.FormatVersion
                + "|keyv" + SecurePackagePlatformKey.KeyVersion + "|" + moduleSignature
                + "|" + ComputeDistributionEngineFingerprint(plainStaging));

        /// <summary>
        /// 构建/复用脚本包（.spak）：使用与 .gpkg 相同的 K_game 加密；空脚本也产出合法 SPK1 空包；
        /// 缓存键包含模块签名、脚本内容哈希、scope 与 K_game。
        /// </summary>
        private static bool BuildSecureScriptPackage(string scriptsDirectory, string moduleSignature,
            ScriptReferenceScope scriptScope, byte[] gameKey, string destinationSpak,
            List<string> log, CancellationToken cancellationToken)
        {
            bool hasScripts = false;
            try
            {
                hasScripts = Directory.Exists(scriptsDirectory)
                    && Directory.EnumerateFiles(scriptsDirectory, "*.cs", SearchOption.AllDirectories).Any();
            }
            catch { hasScripts = false; }

            string scriptsHash = hasScripts ? ComputeDirectoryContentHash(scriptsDirectory) : "empty";
            string keyHex = Convert.ToHexString(gameKey).ToLowerInvariant();
            string cacheKey = ComputeTextHash(BuildCacheSchema + "|scriptpkg|" + moduleSignature + "|"
                + scriptScope.Key + "|" + scriptsHash + "|" + keyHex);
            string cacheRoot = BuildCacheRoot("ScriptPackages");
            string cached = Path.Combine(cacheRoot, cacheKey + ".spak");
            if (File.Exists(cached))
            {
                try
                {
                    byte[] cachedBytes = File.ReadAllBytes(cached);
                    if (ScriptPackageReader.TryRead(cachedBytes, gameKey, out _, out _))
                    {
                        File.Copy(cached, destinationSpak, overwrite: true);
                        log.Add("已复用脚本包缓存（.spak，K_game 加密）。");
                        return true;
                    }
                }
                catch { /* 缓存损坏：重建 */ }
                try { File.Delete(cached); } catch { }
            }

            string temp = destinationSpak + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                byte[] package;
                if (!hasScripts)
                {
                    package = ScriptPackageBuilder.Build(Array.Empty<ScriptSourceUnit>(), gameKey);
                }
                else
                {
                    if (!ScriptPackageBuilder.TryBuild(scriptsDirectory, gameKey, scriptScope, out byte[]? built, out var errors))
                    {
                        string detail = string.Join("\n", errors.Take(12)
                            .Select(e => $"{e.File}({e.Line},{e.Column}) {e.ErrorCode} {e.Message}"));
                        throw new InvalidOperationException("脚本加密打包失败：\n" + detail);
                    }
                    package = built is { Length: > 0 }
                        ? built
                        : ScriptPackageBuilder.Build(Array.Empty<ScriptSourceUnit>(), gameKey);
                }
                if (package.Length == 0)
                    package = ScriptPackageBuilder.Build(Array.Empty<ScriptSourceUnit>(), gameKey);
                if (!ScriptPackageReader.TryRead(package, gameKey, out _, out string error))
                    throw new InvalidDataException("脚本包生成后自检失败：" + error);
                File.WriteAllBytes(temp, package);
                Directory.CreateDirectory(cacheRoot);
                if (File.Exists(cached)) File.Delete(cached);
                File.Move(temp, cached);
                File.Copy(cached, destinationSpak, overwrite: true);
                log.Add(hasScripts
                    ? "已生成脚本包（.spak，K_game 加密）。"
                    : "已生成空脚本包（合法 SPK1，EntryCount=0，K_game 加密）。");
                return false;
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        /// <summary>把旧明文 finalDir 的 Content/Saves（或根 Saves）迁移到 userData Saves；不覆盖已有新存档。</summary>
        private static void MigrateLegacySaves(string finalDir, string projectName, List<string> log,
            List<string> warnings, CancellationToken cancellationToken)
        {
            try
            {
                string legacy = Path.Combine(finalDir, "Content", "Saves");
                if (!Directory.Exists(legacy)) legacy = Path.Combine(finalDir, "Saves");
                if (!Directory.Exists(legacy)) return;
                string destination = SecurePackagePaths.GetUserSavesDirectory(projectName);
                Directory.CreateDirectory(destination);
                string root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                int copied = 0;
                foreach (string file in Directory.EnumerateFiles(legacy, "*", SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string rel = Path.GetRelativePath(legacy, file);
                    string target = Path.GetFullPath(Path.Combine(root, rel));
                    if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                    if (File.Exists(target)) continue; // 不覆盖用户已有新存档
                    string? dir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.Copy(file, target);
                    copied++;
                }
                if (copied > 0)
                    log.Add($"已迁移旧输出存档 {copied} 个文件 → {destination}（不覆盖已有新存档）。");
            }
            catch (Exception ex)
            {
                // 存档迁移失败不阻断新三包构建（旧输出此时尚未被替换）。
                warnings.Add($"旧存档迁移失败（旧输出在替换前仍保留；可手动复制到 userData）：{ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
