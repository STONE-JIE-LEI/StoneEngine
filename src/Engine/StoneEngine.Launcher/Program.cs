using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using StoneEngine.Packaging;

namespace StoneEngine.Launcher
{
    /// <summary>
    /// 安全三包启动器（task-19）：
    /// <list type="bullet">
    /// <item><b>自解压引擎包模式</b>（推荐/目标）：`<Game>.exe` = 单文件 Launcher 存根 + 追加的 SEP2 引擎载荷 + SEFX footer。
    ///   缺省自动找同目录同 base 的 `<base>.gpkg` / `<base>.spak`；解引擎到引擎缓存、解资产到资产缓存、复制脚本包、
    ///   再由引擎缓存里的 Player 消费已解资产缓存并读取运行时脚本密钥。</item>
    /// <item><b>显式/旧模式</b>：`--engine <engine.sepkg> --game <game.segpk>` 仍走旧的明文 ZIP 校验/解压路径（只读兼容）。</item>
    /// </list>
    /// 日志写到 `<cache>/launcher.log` 并镜像 stdout；不记录脚本包密钥。
    /// </summary>
    internal static class Program
    {
        private const string LogFileName = "launcher.log";
        private const string RuntimeScriptKeyEnvironmentVariable = "STONE_SCRIPT_PACKAGE_KEY_RUNTIME";
        private const string DefaultScriptFileName = "scripts.spak";
        private static string _logPath = string.Empty;

        private sealed class LauncherOptions
        {
            public string? EnginePackage;
            public string? GamePackage;
            public string? ScriptPackage;
            public string? CacheRoot;
            public string? UserDataRoot;
            public string? LogDir;
            public string? SaveRoot;
            public bool NoWait;
            public bool Help;
            public readonly List<string> Passthrough = new();
        }

        private static int Main(string[] args)
        {
            try
            {
                return Run(args);
            }
            catch (Exception ex)
            {
                Log($"FATAL {ex.GetType().Name}: {ex.Message}\n{ex}");
                try { Console.Error.WriteLine($"Launcher 失败：{ex.GetType().Name}: {ex.Message}"); } catch { }
                return 3;
            }
        }

        private static int Run(string[] args)
        {
            LauncherOptions opts = ParseArgs(args, out string? parseError);
            if (parseError != null)
            {
                Console.Error.WriteLine("参数错误：" + parseError);
                PrintUsage();
                return 2;
            }
            if (opts.Help)
            {
                PrintUsage();
                return 0;
            }

            string cacheRoot = Path.GetFullPath(opts.CacheRoot ?? SecurePackagePaths.DefaultCacheRoot);
            string userDataRoot = Path.GetFullPath(opts.UserDataRoot ?? SecurePackagePaths.DefaultUserDataRoot);
            Directory.CreateDirectory(cacheRoot);
            _logPath = Path.Combine(cacheRoot, LogFileName);

            string selfExe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            string exeDir = string.IsNullOrEmpty(selfExe) ? AppContext.BaseDirectory : Path.GetDirectoryName(selfExe) ?? AppContext.BaseDirectory;
            string selfBase = string.IsNullOrEmpty(selfExe) ? "Game" : Path.GetFileNameWithoutExtension(selfExe);
            bool validateOnly = opts.Passthrough.Any(a => string.Equals(a, "--validate", StringComparison.OrdinalIgnoreCase));

            Log("Launcher 启动：self=" + selfExe);
            Log("Launcher 缓存：packages=" + cacheRoot + " userData=" + userDataRoot);

            // ---------- 1) 引擎：自解压 footer（新）或显式旧 ZIP 包 ----------
            bool legacyEngine = !string.IsNullOrWhiteSpace(opts.EnginePackage);
            string engineDir;
            string engineMode;
            if (legacyEngine)
            {
                string engineZip = Path.GetFullPath(opts.EnginePackage!);
                PackageManifest engineManifest = PackageArchive.Verify(engineZip, PackageKind.Engine);
                Log($"引擎包（旧 ZIP）：{engineManifest.Name} v{engineManifest.Version}，入口 {engineManifest.Entry}，文件 {engineManifest.FileCount}");
                engineDir = EnsureLegacyExtracted(engineZip, engineManifest, "engine", cacheRoot);
                engineMode = "legacy-zip";
            }
            else
            {
                // 先读 footer：不是自解压包（无 SEFX footer）时给出明确错误，不尝试猜。
                if (string.IsNullOrEmpty(selfExe) || !SecureEngineBundle.TryReadFooter(selfExe, out _))
                {
                    Console.Error.WriteLine("当前可执行文件不是自解压引擎包（未找到 SEFX footer），且未指定 --engine。");
                    Console.Error.WriteLine("请使用构建产出的 <Game>.exe 启动，或显式传 --engine <engine.sepkg> --game <game.segpkg>（旧模式）。");
                    return 2;
                }
                EngineBundleInfo engineInfo = SecureEngineBundle.ReadInfo(selfExe);
                Log($"自解压引擎包：{engineInfo.Name} v{engineInfo.Version}，payload={engineInfo.PayloadHash}，条目 {engineInfo.EntryCount}");
                engineDir = EnsureEngineFromSelf(selfExe, engineInfo, cacheRoot);
                engineMode = "self-extracting";
            }

            // ---------- 2) 游戏包发现/分类 ----------
            string? gamePath = ResolveGamePath(opts, exeDir, selfBase);
            if (gamePath == null)
            {
                Console.Error.WriteLine("找不到游戏包。请传 --game <game.gpkg>（或与引擎同目录的 <base>.gpkg）。");
                return 2;
            }
            if (!File.Exists(gamePath))
            {
                Console.Error.WriteLine("游戏包不存在：" + gamePath);
                return 3;
            }
            bool secureGame = IsSecureGamePackage(gamePath);
            Log($"游戏包：{gamePath}（{(secureGame ? "SEP2 加密资产包" : "旧 ZIP 游戏包")}）");

            string manifestPath;
            string logDir;
            string saveRoot;
            string? runtimeScriptKeyBase64 = null;
            string engineModeLabel = engineMode;

            if (secureGame)
            {
                if (legacyEngine)
                {
                    // 旧引擎 ZIP + 新资产包：旧 Player 不认识加密资产包，明确拒绝（避免误以为已解密）。
                    Console.Error.WriteLine("不支持 --engine 旧引擎包 搭配 .gpkg 加密资产包；请使用新的 <Game>.exe 自解压引擎包。");
                    return 2;
                }

                string? scriptPath = ResolveScriptPath(opts, exeDir, selfBase, gamePath);
                if (scriptPath == null)
                {
                    Console.Error.WriteLine("找不到脚本包（.spak）。请传 --script <scripts.spak>，或确保同目录存在 <base>.spak。");
                    return 3;
                }
                if (!File.Exists(scriptPath))
                {
                    Console.Error.WriteLine("脚本包不存在：" + scriptPath);
                    return 3;
                }
                ValidateSpakMagic(scriptPath);

                SecureGamePackageInfo info = SecureGamePackage.Open(gamePath);
                Log($"资产包：{info.Name} v{info.Version}，packageHash={info.PackageHash}，条目 {info.EntryCount}，脚本包={scriptPath}");
                string assetDir = EnsureGameAssets(gamePath, info, scriptPath, cacheRoot, out manifestPath);
                Log("资产缓存：" + assetDir);

                string safeName = SecurePackagePaths.SanitizeName(info.Name);
                string gameUserRoot = Path.Combine(userDataRoot, safeName);
                logDir = !string.IsNullOrWhiteSpace(opts.LogDir) ? Path.GetFullPath(opts.LogDir!) : Path.Combine(gameUserRoot, "Logs");
                saveRoot = !string.IsNullOrWhiteSpace(opts.SaveRoot) ? Path.GetFullPath(opts.SaveRoot!) : Path.Combine(gameUserRoot, "Saves");

                if (!validateOnly)
                {
                    MigrateLegacySaves(cacheRoot, safeName, saveRoot);
                }
                runtimeScriptKeyBase64 = Convert.ToBase64String(info.DataKey);
            }
            else
            {
                // 旧 ZIP 游戏包：沿用旧行为（稳定 games/<name> 目录、保留 Content/Saves）。
                PackageManifest gameManifest = PackageArchive.Verify(gamePath, PackageKind.Game);
                Log($"游戏包（旧 ZIP）：{gameManifest.Name} v{gameManifest.Version}，入口 {gameManifest.Entry}，文件 {gameManifest.FileCount}");
                string gameDir = EnsureLegacyExtracted(gamePath, gameManifest, "games", cacheRoot);
                manifestPath = Path.Combine(gameDir, gameManifest.Entry);
                if (!File.Exists(manifestPath))
                {
                    Console.Error.WriteLine("游戏包入口不存在：" + manifestPath);
                    return 3;
                }
                // 旧模式缺省日志仍写游戏缓存（保持旧行为）；显式给了 --log-dir/--save-root 才透传。
                logDir = !string.IsNullOrWhiteSpace(opts.LogDir) ? Path.GetFullPath(opts.LogDir!) : gameDir;
                saveRoot = !string.IsNullOrWhiteSpace(opts.SaveRoot) ? Path.GetFullPath(opts.SaveRoot!) : string.Empty;
                if (!string.IsNullOrWhiteSpace(opts.ScriptPackage))
                    Log("[警告] 旧 ZIP 游戏包模式忽略 --script（脚本包由旧引擎包/嵌入 key 约定决定）。");
            }

            // ---------- 3) 启动引擎缓存里的 Player ----------
            string playerExe = Path.Combine(engineDir, "StoneEngine.Player.exe");
            if (!File.Exists(playerExe))
            {
                Console.Error.WriteLine("引擎缓存缺少 StoneEngine.Player.exe：" + playerExe);
                return 3;
            }

            var playerArgs = new List<string> { "--manifest", manifestPath };
            bool forwardLogDir = !string.IsNullOrWhiteSpace(opts.LogDir) || secureGame;
            bool forwardSaveRoot = !string.IsNullOrWhiteSpace(opts.SaveRoot) || secureGame;
            if (forwardLogDir) { playerArgs.Add("--log-dir"); playerArgs.Add(logDir); }
            if (forwardSaveRoot) { playerArgs.Add("--save-root"); playerArgs.Add(saveRoot); }
            playerArgs.AddRange(opts.Passthrough);

            var psi = new ProcessStartInfo(playerExe)
            {
                WorkingDirectory = engineDir,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (string arg in playerArgs) psi.ArgumentList.Add(arg);
            if (runtimeScriptKeyBase64 != null)
                psi.Environment[RuntimeScriptKeyEnvironmentVariable] = runtimeScriptKeyBase64;

            Log($"启动模式：{engineModeLabel}；引擎缓存={engineDir}");
            Log($"Player：{playerExe}；manifest={manifestPath}；logDir={logDir}" +
                (saveRoot.Length > 0 ? $"；saveRoot={saveRoot}" : string.Empty) +
                $"；脚本密钥={(runtimeScriptKeyBase64 != null ? "env 已注入" : "未注入（legacy）")}");
            Log("Player 参数：" + string.Join(" ", playerArgs.Select(QuoteForLog)));

            Process? process;
            try
            {
                process = Process.Start(psi);
            }
            catch (Exception ex)
            {
                Log($"启动 Player 失败：{ex.GetType().Name}: {ex.Message}");
                Console.Error.WriteLine("启动 Player 失败：" + ex.Message);
                return 3;
            }
            if (process == null)
            {
                Log("启动 Player 失败：Process.Start 返回 null。");
                return 3;
            }
            using (process)
            {
                if (opts.NoWait)
                {
                    Log($"Player 已启动（PID={process.Id}），Launcher 退出（--no-wait）。");
                    return 0;
                }
                process.WaitForExit();
                Log($"Player 退出码：{process.ExitCode}");
                return process.ExitCode;
            }
        }

        // ==================== 参数解析 ====================

        private static LauncherOptions ParseArgs(string[] args, out string? error)
        {
            error = null;
            var opts = new LauncherOptions();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i] ?? string.Empty;
                if (arg == "--")
                {
                    for (int j = i + 1; j < args.Length; j++) opts.Passthrough.Add(args[j]);
                    break;
                }
                switch (arg.ToLowerInvariant())
                {
                    case "--help":
                    case "-h":
                    case "/?":
                        opts.Help = true;
                        continue;
                    case "--no-wait":
                        opts.NoWait = true;
                        continue;
                    case "--wait":
                        opts.NoWait = false;
                        continue;
                    case "--engine":
                    case "-e":
                        if (!TryTake(args, ref i, arg, out string? engine, ref error)) return opts;
                        opts.EnginePackage = engine;
                        continue;
                    case "--game":
                    case "-g":
                        if (!TryTake(args, ref i, arg, out string? game, ref error)) return opts;
                        opts.GamePackage = game;
                        continue;
                    case "--script":
                    case "--spak":
                        if (!TryTake(args, ref i, arg, out string? script, ref error)) return opts;
                        opts.ScriptPackage = script;
                        continue;
                    case "--cache":
                        if (!TryTake(args, ref i, arg, out string? cache, ref error)) return opts;
                        opts.CacheRoot = cache;
                        continue;
                    case "--user-data":
                    case "--userdata":
                        if (!TryTake(args, ref i, arg, out string? userData, ref error)) return opts;
                        opts.UserDataRoot = userData;
                        continue;
                    case "--log-dir":
                        if (!TryTake(args, ref i, arg, out string? logDir, ref error)) return opts;
                        opts.LogDir = logDir;
                        continue;
                    case "--save-root":
                        if (!TryTake(args, ref i, arg, out string? saveRoot, ref error)) return opts;
                        opts.SaveRoot = saveRoot;
                        continue;
                    case "--manifest":
                        error = "--manifest 由 Launcher 管理；请用 --game <game.gpkg> 指定游戏包（旧明文构建请直接运行 Player --manifest）。";
                        return opts;
                }

                if (arg.StartsWith("--engine=", StringComparison.OrdinalIgnoreCase)) { opts.EnginePackage = arg["--engine=".Length..]; continue; }
                if (arg.StartsWith("--game=", StringComparison.OrdinalIgnoreCase)) { opts.GamePackage = arg["--game=".Length..]; continue; }
                if (arg.StartsWith("--script=", StringComparison.OrdinalIgnoreCase)) { opts.ScriptPackage = arg["--script=".Length..]; continue; }
                if (arg.StartsWith("--cache=", StringComparison.OrdinalIgnoreCase)) { opts.CacheRoot = arg["--cache=".Length..]; continue; }
                if (arg.StartsWith("--user-data=", StringComparison.OrdinalIgnoreCase)) { opts.UserDataRoot = arg["--user-data=".Length..]; continue; }
                if (arg.StartsWith("--log-dir=", StringComparison.OrdinalIgnoreCase)) { opts.LogDir = arg["--log-dir=".Length..]; continue; }
                if (arg.StartsWith("--save-root=", StringComparison.OrdinalIgnoreCase)) { opts.SaveRoot = arg["--save-root=".Length..]; continue; }
                if (arg.StartsWith("--manifest=", StringComparison.OrdinalIgnoreCase))
                {
                    error = "--manifest 由 Launcher 管理；请用 --game <game.gpkg> 指定游戏包（旧明文构建请直接运行 Player --manifest）。";
                    return opts;
                }

                // 只对"相对路径"参数做归一化：Launcher 的 CWD 与 Player 的 CWD（引擎缓存）不同。
                if (string.Equals(arg, "--shot", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    opts.Passthrough.Add("--shot");
                    opts.Passthrough.Add(Path.GetFullPath(args[++i]));
                    continue;
                }
                if (arg.StartsWith("--shot=", StringComparison.OrdinalIgnoreCase))
                {
                    opts.Passthrough.Add("--shot=" + Path.GetFullPath(arg["--shot=".Length..]));
                    continue;
                }
                if (string.Equals(arg, "--input-script", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    opts.Passthrough.Add("--input-script");
                    opts.Passthrough.Add(Path.GetFullPath(args[++i]));
                    continue;
                }
                if (arg.StartsWith("--input-script=", StringComparison.OrdinalIgnoreCase))
                {
                    opts.Passthrough.Add("--input-script=" + Path.GetFullPath(arg["--input-script=".Length..]));
                    continue;
                }

                // 其它所有参数（--validate/--smoke=/--shot-frame=/--probe/--gui-resize-test/--no-ui/--input-probe/未知参数）
                // 原样透传给 Player。
                opts.Passthrough.Add(arg);
            }
            return opts;
        }

        private static bool TryTake(string[] args, ref int i, string option, out string? value, ref string? error)
        {
            value = null;
            if (i + 1 >= args.Length)
            {
                error = $"{option} 缺少参数值。";
                return false;
            }
            value = args[++i];
            return true;
        }

        // ==================== 发现 ====================

        private static string? ResolveGamePath(LauncherOptions opts, string exeDir, string selfBase)
        {
            if (!string.IsNullOrWhiteSpace(opts.GamePackage)) return Path.GetFullPath(opts.GamePackage!);
            string preferred = Path.Combine(exeDir, selfBase + ".gpkg");
            if (File.Exists(preferred)) return preferred;
            return FindUnique(exeDir, "*.gpkg") ?? FindUnique(exeDir, "*.segpkg");
        }

        private static string? ResolveScriptPath(LauncherOptions opts, string exeDir, string selfBase, string gamePath)
        {
            if (!string.IsNullOrWhiteSpace(opts.ScriptPackage)) return Path.GetFullPath(opts.ScriptPackage!);
            string gameBase = Path.GetFileNameWithoutExtension(gamePath);
            foreach (string candidateBase in new[] { selfBase, gameBase })
            {
                if (string.IsNullOrWhiteSpace(candidateBase)) continue;
                string candidate = Path.Combine(exeDir, candidateBase + ".spak");
                if (File.Exists(candidate)) return candidate;
            }
            string gameDir = Path.GetDirectoryName(gamePath) ?? exeDir;
            string sibling = Path.Combine(gameDir, gameBase + ".spak");
            if (File.Exists(sibling)) return sibling;
            return FindUnique(exeDir, "*.spak") ?? FindUnique(gameDir, "*.spak");
        }

        private static string? FindUnique(string directory, string pattern)
        {
            try
            {
                if (!Directory.Exists(directory)) return null;
                string[] files = Directory.GetFiles(directory, pattern, SearchOption.TopDirectoryOnly);
                return files.Length == 1 ? files[0] : null;
            }
            catch { return null; }
        }

        private static bool IsSecureGamePackage(string path)
        {
            string ext = Path.GetExtension(path);
            if (ext.Equals(".gpkg", StringComparison.OrdinalIgnoreCase)) return true;
            if (ext.Equals(".segpkg", StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                using var fs = File.OpenRead(path);
                Span<byte> magic = stackalloc byte[4];
                return fs.Read(magic) == 4 && magic[0] == (byte)'S' && magic[1] == (byte)'E' && magic[2] == (byte)'P' && magic[3] == (byte)'2';
            }
            catch { return false; }
        }

        private static void ValidateSpakMagic(string scriptPath)
        {
            try
            {
                using var fs = File.OpenRead(scriptPath);
                Span<byte> magic = stackalloc byte[4];
                if (fs.Read(magic) != 4 || magic[0] != (byte)'S' || magic[1] != (byte)'P' || magic[2] != (byte)'K' || magic[3] != (byte)'1')
                    throw new InvalidDataException("不是有效的脚本包（.spak 魔数应为 SPK1）：" + scriptPath);
            }
            catch (InvalidDataException) { throw; }
            catch (Exception ex)
            {
                throw new InvalidDataException("读取脚本包失败：" + scriptPath + "（" + ex.Message + "）", ex);
            }
        }

        // ==================== 新格式：引擎 / 游戏资产 ====================

        private static string EnsureEngineFromSelf(string selfExe, EngineBundleInfo info, string cacheRoot)
        {
            string hash16 = ShortHash(info.PayloadHash, 16);
            string dir = GetEngineCacheDirectory(cacheRoot, info.Name, info.Version, hash16);
            string ready = Path.Combine(dir, ".ready");
            bool hit = false;
            try
            {
                hit = File.Exists(ready)
                      && string.Equals(File.ReadAllText(ready).Trim(), info.PayloadHash, StringComparison.OrdinalIgnoreCase)
                      && File.Exists(Path.Combine(dir, "StoneEngine.Player.exe"));
            }
            catch { /* 重新解包 */ }
            if (hit)
            {
                Log($"[缓存命中] 引擎：{dir}");
                return dir;
            }

            string temp = dir + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
            try
            {
                if (Directory.Exists(temp)) Directory.Delete(temp, true);
                Directory.CreateDirectory(temp);
                Log("正在解密/解包引擎载荷 → " + temp);
                SecureEngineBundle.ExtractTo(selfExe, temp);
                if (!File.Exists(Path.Combine(temp, "StoneEngine.Player.exe")))
                    throw new InvalidDataException("引擎载荷缺少 StoneEngine.Player.exe。");
                File.WriteAllText(Path.Combine(temp, ".ready"), info.PayloadHash, new UTF8Encoding(false));
                Directory.CreateDirectory(Path.GetDirectoryName(dir)!);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.Move(temp, dir);
                Log("已解包引擎 → " + dir);
                return dir;
            }
            catch
            {
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
                throw;
            }
        }

        private static string EnsureGameAssets(string gpkgPath, SecureGamePackageInfo info, string scriptPath,
            string cacheRoot, out string manifestPath)
        {
            string scriptHash = ComputeFileSha256(scriptPath);
            string safeName = SecurePackagePaths.SanitizeName(info.Name);
            string gameRoot = Path.Combine(cacheRoot, "games", safeName);
            string assetHash16 = ShortHash(string.IsNullOrWhiteSpace(info.AssetHash) ? info.PackageHash : info.AssetHash, 16);
            string assetDir = Path.Combine(gameRoot, "assets-" + assetHash16);
            string ready = Path.Combine(assetDir, ".ready");
            string expectedReady = "SEP2|" + info.PackageHash + "|" + scriptHash;

            bool hit = false;
            try
            {
                hit = File.Exists(ready)
                      && string.Equals(File.ReadAllText(ready).Trim(), expectedReady, StringComparison.Ordinal)
                      && File.Exists(Path.Combine(assetDir, "game.json"));
            }
            catch { /* 重新解包 */ }

            if (!hit)
            {
                string temp = assetDir + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
                try
                {
                    if (Directory.Exists(temp)) Directory.Delete(temp, true);
                    Directory.CreateDirectory(temp);
                    Log("正在解密/解包游戏资产 → " + temp);
                    SecureGamePackage.ExtractTo(gpkgPath, temp);
                    string tempManifest = Path.Combine(temp, "game.json");
                    if (!File.Exists(tempManifest))
                        throw new InvalidDataException("资产包缺少 game.json。");
                    string scriptRel = ReadScriptPackageFile(tempManifest);
                    string dest = ResolveUnderRoot(temp, scriptRel);
                    string? destDir = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
                    File.Copy(scriptPath, dest, overwrite: true);
                    EnsureManifestScriptFields(tempManifest, scriptRel);
                    File.WriteAllText(Path.Combine(temp, ".ready"), expectedReady, new UTF8Encoding(false));

                    Directory.CreateDirectory(gameRoot);
                    if (Directory.Exists(assetDir))
                    {
                        try { Directory.Delete(assetDir, true); }
                        catch (Exception ex)
                        {
                            throw new IOException("无法替换资产缓存目录（可能正被运行中的 Player 占用）：" + assetDir + "（" + ex.Message + "）", ex);
                        }
                    }
                    Directory.Move(temp, assetDir);
                    Log("已解包游戏资产 → " + assetDir);
                }
                catch
                {
                    try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
                    throw;
                }
            }
            else
            {
                Log("[缓存命中] 游戏资产：" + assetDir);
            }

            manifestPath = Path.Combine(assetDir, "game.json");
            if (!File.Exists(manifestPath))
                throw new InvalidDataException("资产缓存缺少 game.json：" + manifestPath);

            // 缓存命中/新解包都执行：确保脚本包落在 manifest 指定的位置、manifest 字段正确
            // （使用最新 .spak；若 manifest 未经构建写字段，也在此补齐为加密包 + scripts.spak）。
            string scriptRelFinal = ReadScriptPackageFile(manifestPath);
            string scriptDest = ResolveUnderRoot(assetDir, scriptRelFinal);
            string? scriptDestDir = Path.GetDirectoryName(scriptDest);
            if (!string.IsNullOrEmpty(scriptDestDir)) Directory.CreateDirectory(scriptDestDir);
            if (!PathsEqual(scriptDest, scriptPath)) File.Copy(scriptPath, scriptDest, overwrite: true);
            EnsureManifestScriptFields(manifestPath, scriptRelFinal);
            return assetDir;
        }

        private static string ReadScriptPackageFile(string manifestPath)
        {
            string rel = DefaultScriptFileName;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(manifestPath),
                    new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                    {
                        if (string.Equals(prop.Name, "ScriptPackageFile", StringComparison.OrdinalIgnoreCase))
                        {
                            if (prop.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(prop.Value.GetString()))
                                rel = prop.Value.GetString()!.Trim();
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                throw new InvalidDataException("解析资产缓存 game.json 失败：" + ex.Message, ex);
            }
            // 安全校验：必须是资产缓存内的相对路径（拒绝绝对路径/盘符/上跳）。
            if (Path.IsPathRooted(rel) || rel.Contains(':') || rel.Contains("..", StringComparison.Ordinal))
                throw new InvalidDataException("game.json 的 ScriptPackageFile 非法（必须为资产根内相对路径）：" + rel);
            rel = rel.Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrWhiteSpace(rel)) rel = DefaultScriptFileName;
            return rel;
        }

        private static void EnsureManifestScriptFields(string manifestPath, string scriptRel)
        {
            try
            {
                JsonNode? node = JsonNode.Parse(File.ReadAllText(manifestPath),
                    documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                if (node is not JsonObject obj) return;

                string? currentMode = FindStringProperty(obj, "ScriptMode");
                string? currentFile = FindStringProperty(obj, "ScriptPackageFile");
                if (string.Equals(currentMode, "EncryptedPackage", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(currentFile, scriptRel, StringComparison.Ordinal))
                {
                    return; // 构建包内已写好：不重写，保持原格式/字段。
                }

                SetStringProperty(obj, "ScriptMode", "EncryptedPackage");
                SetStringProperty(obj, "ScriptPackageFile", scriptRel);
                string json = obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(manifestPath, json, new UTF8Encoding(false));
                Log("已更新资产缓存 game.json：ScriptMode=EncryptedPackage，ScriptPackageFile=" + scriptRel);
            }
            catch (Exception ex)
            {
                throw new InvalidDataException("更新资产缓存 game.json 的脚本字段失败：" + ex.Message, ex);
            }
        }

        private static string? FindStringProperty(JsonObject obj, string name)
        {
            foreach (KeyValuePair<string, JsonNode?> kv in obj)
            {
                if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
                    return kv.Value is JsonValue v && v.TryGetValue(out string? s) ? s : null;
            }
            return null;
        }

        private static void SetStringProperty(JsonObject obj, string name, string value)
        {
            string? existing = null;
            foreach (string key in obj.Select(kv => kv.Key).ToArray())
            {
                if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase)) { existing = key; break; }
            }
            obj[existing ?? name] = value;
        }

        // ==================== 旧 ZIP 兼容路径 ====================

        private static string EnsureLegacyExtracted(string packagePath, PackageManifest manifest,
            string category, string cacheRoot)
        {
            string hash = PackageArchive.ComputeHash(packagePath);
            bool stableGameDir = string.Equals(category, "games", StringComparison.OrdinalIgnoreCase);
            // 旧行为：游戏数据目录按名字固定（更新包时保留 Saves/）；引擎按包哈希/版本隔离。
            string dir = stableGameDir
                ? Path.Combine(cacheRoot, category, SecurePackagePaths.SanitizeName(manifest.Name))
                : Path.Combine(cacheRoot, category,
                    $"{SecurePackagePaths.SanitizeName(manifest.Name)}-{SecurePackagePaths.SanitizeName(manifest.Version)}-{hash[..16]}");
            string ready = Path.Combine(dir, ".ready");
            if (File.Exists(ready))
            {
                try
                {
                    if (string.Equals(File.ReadAllText(ready).Trim(), hash, StringComparison.Ordinal))
                    {
                        Log($"[缓存命中] {category}（旧 ZIP）：{dir}");
                        return dir;
                    }
                }
                catch { /* 重新解压 */ }
            }

            string temp = dir + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
            try
            {
                if (Directory.Exists(temp)) Directory.Delete(temp, true);
                Directory.CreateDirectory(temp);
                PackageArchive.Extract(packagePath, temp, manifest);

                if (stableGameDir)
                {
                    // 旧行为：游戏包里的 Content/Saves（旧包回退根 Saves）在更新时保留。
                    string oldSaves = Path.Combine(dir, "Content", "Saves");
                    if (!Directory.Exists(oldSaves)) oldSaves = Path.Combine(dir, "Saves");
                    if (Directory.Exists(oldSaves))
                    {
                        string newSaves = Path.Combine(temp, "Content", "Saves");
                        if (Directory.Exists(newSaves)) Directory.Delete(newSaves, true);
                        CopyDirectory(oldSaves, newSaves);
                    }
                }

                File.WriteAllText(Path.Combine(temp, ".ready"), hash, Encoding.UTF8);
                Directory.CreateDirectory(Path.GetDirectoryName(dir)!);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.Move(temp, dir);
                Log($"已解压 {category} → {dir}");
                return dir;
            }
            catch
            {
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
                throw;
            }
        }

        /// <summary>
        /// 旧 Launcher 的存档可能落在旧游戏缓存或旧引擎缓存（历史 bug：SaveSystem 构造早于
        /// EngineGame.Instance 赋值 → 回退 AppContext.BaseDirectory）。新存档根为空时从这些旧位置复制，不删除旧数据。
        /// 构建侧已从旧明文输出迁到 userData；这里兜底旧 Launcher 缓存。
        /// </summary>
        private static void MigrateLegacySaves(string cacheRoot, string safeName, string saveRoot)
        {
            try
            {
                if (HasAnyFiles(saveRoot)) return;
                var sources = new List<string>
                {
                    Path.Combine(cacheRoot, "games", safeName, "Content", "Saves"),
                    Path.Combine(cacheRoot, "games", safeName, "Saves"),
                };
                string engineRoot = Path.Combine(cacheRoot, "engine");
                if (Directory.Exists(engineRoot))
                {
                    foreach (string engineDir in Directory.GetDirectories(engineRoot))
                    {
                        sources.Add(Path.Combine(engineDir, "Content", "Saves"));
                        sources.Add(Path.Combine(engineDir, "Saves"));
                    }
                }
                foreach (string source in sources)
                {
                    if (!Directory.Exists(source) || !HasAnyFiles(source)) continue;
                    CopyDirectory(source, saveRoot);
                    Log("已迁移旧存档：" + source + " → " + saveRoot);
                    return;
                }
            }
            catch (Exception ex)
            {
                Log("[警告] 旧存档迁移失败（不影响启动）：" + ex.Message);
            }
        }

        // ==================== 工具 ====================

        private static string GetEngineCacheDirectory(string cacheRoot, string name, string version, string hash16)
        {
            if (PathsEqual(cacheRoot, SecurePackagePaths.DefaultCacheRoot))
                return SecurePackagePaths.GetEngineCacheDirectory(name, version, hash16);
            return Path.Combine(cacheRoot, "engine",
                $"{SecurePackagePaths.SanitizeName(name)}-{SecurePackagePaths.SanitizeName(version)}-{hash16}");
        }

        private static string ShortHash(string? value, int length)
        {
            if (string.IsNullOrWhiteSpace(value)) return "0000000000000000";
            string s = value.Trim().ToLowerInvariant();
            return s.Length >= length ? s[..length] : s.PadRight(length, '0');
        }

        private static string ComputeFileSha256(string path)
        {
            using FileStream stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }

        private static string ResolveUnderRoot(string root, string relative)
        {
            string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string candidate = relative.Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(candidate) || candidate.Contains(':'))
                throw new InvalidDataException("路径必须是根内相对路径：" + relative);
            string target = Path.GetFullPath(Path.Combine(fullRoot, candidate));
            if (!PathsEqual(target, fullRoot) && !target.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("路径越出根目录：" + relative);
            return target;
        }

        private static bool PathsEqual(string a, string b)
        {
            try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
            catch { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        }

        private static bool HasAnyFiles(string directory)
        {
            try { return Directory.Exists(directory) && Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Any(); }
            catch { return false; }
        }

        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(source, file);
                string target = Path.Combine(destination, rel);
                string? dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.Copy(file, target, true);
            }
        }

        private static string QuoteForLog(string arg)
            => arg.Contains(' ') ? "\"" + arg + "\"" : arg;

        private static void Log(string message)
        {
            string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
            try { Console.WriteLine(line); } catch { }
            try
            {
                if (!string.IsNullOrEmpty(_logPath))
                {
                    string? dir = Path.GetDirectoryName(_logPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.AppendAllText(_logPath, line + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { /* 日志失败不影响启动 */ }
        }

        private static void PrintUsage()
        {
            Console.WriteLine("StoneEngine.Launcher（安全三包启动器）");
            Console.WriteLine("推荐用法（自解压引擎包，自动发现同目录同名包）：");
            Console.WriteLine("  <Game>.exe [--game <.gpkg>] [--script <.spak>] [Player 参数...]");
            Console.WriteLine();
            Console.WriteLine("显式/旧模式：");
            Console.WriteLine("  StoneEngine.Launcher.exe --engine <engine.epkg|旧 .sepkg> --game <.gpkg|旧 .segpkg>");
            Console.WriteLine();
            Console.WriteLine("Launcher 选项：");
            Console.WriteLine("  --game, -g <path>      游戏资产包（.gpkg）或旧 ZIP 游戏包（.segpkg）；自解压模式缺省自动发现 <base>.gpkg");
            Console.WriteLine("  --script <path>        脚本包 .spak；缺省自动发现同 base 的 <base>.spak");
            Console.WriteLine("  --engine, -e <path>    旧 ZIP 引擎包（.sepkg）；给出时走旧解包路径，不读取自解压 footer");
            Console.WriteLine("  --cache <dir>          包缓存根（默认 %LOCALAPPDATA%\\StoneEngine\\Packages）");
            Console.WriteLine("  --user-data <dir>      用户数据根（默认 %LOCALAPPDATA%\\StoneEngine\\Games）");
            Console.WriteLine("  --log-dir <dir>        Player 日志/validation.log 目录（默认 userData\\<Game>\\Logs）");
            Console.WriteLine("  --save-root <dir>      存档根（默认 userData\\<Game>\\Saves）");
            Console.WriteLine("  --no-wait / --wait     启动后立即退出 / 等待 Player 并透传退出码（默认等待）");
            Console.WriteLine("  --help, -h             显示帮助");
            Console.WriteLine();
            Console.WriteLine("其余参数原样透传给 Player：--validate、--smoke=N、--shot <path>、--shot=<path>、--shot-frame=N、");
            Console.WriteLine("  --probe、--gui-resize-test、--no-ui、--input-probe、--input-script <path> 等；`--` 之后全部透传。");
            Console.WriteLine("说明：安全模式下脚本包密钥 K_game 由 Launcher 读包后经环境变量传给 Player，不会写入日志/输出目录。");
        }
    }
}
