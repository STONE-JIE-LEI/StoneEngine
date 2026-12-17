using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using StoneEngine.Core;
using StoneEngine.Resources;
using StoneEngine.SceneAssets;

namespace StoneEngine.Runtime
{
    /// <summary>独立运行输出目录的校验结果（错误 = 不能启动；警告 = 可启动但需关注）。</summary>
    public sealed class GameProjectValidationResult
    {
        public List<string> Errors { get; } = new();
        public List<string> Warnings { get; } = new();
        public bool Ok => Errors.Count == 0;

        /// <summary>汇总成一行，便于写入 player.log / validation.log。</summary>
        public string Summary()
            => $"PLAYER_VALIDATE_{(Ok ? "PASS" : "FAIL")} errors={Errors.Count} warnings={Warnings.Count}";
    }

    /// <summary>
    /// 校验一个已构建的独立运行输出目录：宿主文件、入口场景、组合场景图、资产清单、脚本目录、着色器产物。
    /// <para>
    /// 只做文件/JSON 级校验，<b>不需要 GraphicsDevice</b>，因此可以在编辑器后台线程、Player 的
    /// <c>--validate</c> 模式、以及 ConsoleVerify 中复用。
    /// </para>
    /// </summary>
    public static class GameProjectValidator
    {
        /// <summary>校验输出目录中的 <c>game.json</c> 及其引用的全部资源。</summary>
        /// <param name="rootDirectory">游戏数据根（game.json / Content / Scenes 所在；EngineGamePackages 下为游戏包解压目录）。</param>
        /// <param name="manifestPath">game.json 路径。</param>
        /// <param name="hostDirectory">
        /// 宿主文件（Player exe/dll、引擎模块 DLL、deps/runtimeconfig）所在目录。
        /// 缺省 = <paramref name="rootDirectory"/>（编辑器构建输出/旧自检调用）；
        /// Player 经 Launcher 启动或分离包校验时传 <c>AppContext.BaseDirectory</c>（引擎解压目录）。
        /// </param>
        public static GameProjectValidationResult Validate(string rootDirectory, string manifestPath,
            string? hostDirectory = null)
        {
            var result = new GameProjectValidationResult();
            if (string.IsNullOrWhiteSpace(rootDirectory))
            {
                result.Errors.Add("输出根目录为空。");
                return result;
            }

            string root = Path.GetFullPath(rootDirectory);
            string hostRoot = string.IsNullOrWhiteSpace(hostDirectory) ? root : Path.GetFullPath(hostDirectory);
            if (!Directory.Exists(root))
            {
                result.Errors.Add($"输出目录不存在：{root}");
                return result;
            }

            // —— 宿主文件 ——
            // 单文件自包含发布只有一个 exe（PDB/xml 可能随行），不能按普通目录要求 DLL。
            var (singleFile, _) = ReadBuildFlags(root);
            string[] requiredHost = singleFile
                ? new[] { "StoneEngine.Player.exe" }
                : new[]
                {
                    "StoneEngine.Player.exe",
                    "StoneEngine.Player.dll",
                    "StoneEngine.Player.deps.json",
                    "StoneEngine.Player.runtimeconfig.json",
                    // 两个最能代表“引擎 + 图形框架是否完整”的程序集
                    "StoneEngine.Rendering.dll",
                    "MonoGame.Framework.dll",
                };
            foreach (string required in requiredHost)
            {
                if (!File.Exists(Path.Combine(hostRoot, required)))
                    result.Errors.Add($"缺少运行宿主文件：{required}");
            }

            // —— 清单 ——
            if (!File.Exists(manifestPath))
            {
                result.Errors.Add($"缺少游戏清单：{manifestPath}");
                return result;
            }

            GameProjectManifest manifest;
            try
            {
                manifest = GameProjectManifest.Load(manifestPath);
            }
            catch (Exception ex)
            {
                result.Errors.Add($"game.json 读取失败：{ex.Message}");
                return result;
            }

            result.Errors.AddRange(manifest.ValidateBasic());

            // —— 模块 DLL 双向检查 ——
            // 仅显式 EnabledModules 且非单文件：启用模块必须存在、未启用模块必须不存在；legacy(null) 保持旧基线逻辑。
            // 单文件没有可检查的模块 DLL（模块代码已合并进 exe），只做清单校验。
            // 注意 module DLL 位于 hostRoot（分离包时是引擎目录），不能拿游戏数据根去查。
            if (manifest.EnabledModules != null && !singleFile)
            {
                var enabledModules = new HashSet<string>(
                    EngineModuleCatalog.ResolveEnabled(manifest.EnabledModules),
                    StringComparer.OrdinalIgnoreCase);
                foreach (var module in EngineModuleCatalog.All)
                {
                    bool exists = File.Exists(Path.Combine(hostRoot, module.AssemblyName + ".dll"));
                    if (enabledModules.Contains(module.Id))
                    {
                        if (!exists)
                        {
                            result.Errors.Add(
                                $"缺少已启用模块的程序集：{module.AssemblyName}.dll" +
                                $"（模块「{module.DisplayName}」/{module.Id}）。请重新构建输出或调整模块配置。");
                        }
                    }
                    else if (exists)
                    {
                        result.Errors.Add(
                            $"输出包含未启用模块的程序集：{module.AssemblyName}.dll" +
                            $"（模块「{module.DisplayName}」/{module.Id} 未启用）。请重新构建输出或启用该模块。");
                    }
                }
            }

            // —— 入口场景 + 组合场景图 ——
            string entryPath;
            try
            {
                entryPath = manifest.ResolveEntryScenePath(root);
            }
            catch (Exception ex)
            {
                result.Errors.Add($"entryScene 解析失败：{ex.Message}");
                return result;
            }

            if (!File.Exists(entryPath))
            {
                result.Errors.Add($"入口场景不存在：{manifest.EntryScene}");
            }
            else
            {
                try
                {
                    var graph = new SceneDocumentGraphLoader().LoadFromFile(entryPath);
                    foreach (string warning in graph.Warnings)
                        result.Warnings.Add("[SceneGraph] " + warning);

                    if (graph.Root.IsMissing)
                    {
                        result.Errors.Add($"入口场景文件缺失：{manifest.EntryScene}");
                    }
                    else
                    {
                        foreach (var node in graph.EnumeratePreOrder())
                        {
                            if (node.IsMissing)
                            {
                                result.Errors.Add($"子场景文件缺失：{node.PathLabel} → {node.ReferencedPath}");
                                continue;
                            }
                            if (string.IsNullOrWhiteSpace(node.FilePath))
                            {
                                result.Errors.Add($"场景没有磁盘路径：{node.PathLabel}");
                                continue;
                            }
                            if (!GameProjectManifest.IsUnderRoot(root, node.FilePath!))
                            {
                                result.Errors.Add($"场景文件越出输出根目录：{node.PathLabel} → {node.FilePath}");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"组合场景图装载失败：{ex.GetType().Name}: {ex.Message}");
                }
            }

            // —— Content / assets.json ——
            string contentDir = Path.Combine(root, "Content");
            if (!Directory.Exists(contentDir))
            {
                result.Errors.Add("输出目录缺少 Content/。");
            }
            else
            {
                string manifestAssetPath = Path.Combine(contentDir, "assets.json");
                if (!File.Exists(manifestAssetPath))
                {
                    result.Errors.Add("Content/assets.json 缺失（请先在编辑器中刷新资产目录）。");
                }
                else
                {
                    ValidateAssetManifest(contentDir, manifestAssetPath, result);
                }

                // 自定义着色器：.fx 必须有不超过源码时间戳的 .mgfxo（缺失时运行时会安全回退为 null）
                try
                {
                    foreach (string fx in Directory.EnumerateFiles(contentDir, "*.fx", SearchOption.AllDirectories))
                    {
                        string mgfxo = Path.ChangeExtension(fx, ".mgfxo");
                        if (!File.Exists(mgfxo))
                        {
                            result.Warnings.Add($"着色器缺少编译产物：{Path.GetRelativePath(contentDir, fx)} → 期望 .mgfxo");
                        }
                    }
                }
                catch (Exception ex)
                {
                    result.Warnings.Add($"着色器产物检查失败：{ex.Message}");
                }
            }

            // —— Scripts ——
            string scriptsDir = Path.Combine(root, "Scripts");
            if (string.Equals(manifest.ScriptMode, "EncryptedPackage", StringComparison.OrdinalIgnoreCase))
            {
                string packageRel = string.IsNullOrWhiteSpace(manifest.ScriptPackageFile)
                    ? "Scripts/scripts.spak" : manifest.ScriptPackageFile;
                string packagePath = Path.GetFullPath(Path.Combine(root,
                    packageRel.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar)));
                if (!File.Exists(packagePath))
                    result.Errors.Add($"缺少脚本加密包：{packageRel}");
            }
            else if (!Directory.Exists(scriptsDir))
            {
                result.Warnings.Add("输出目录没有 Scripts/（工程没有运行时脚本时属正常）。");
            }
            else
            {
                try
                {
                    int count = Directory.EnumerateFiles(scriptsDir, "*.cs", SearchOption.AllDirectories).Count();
                    if (count == 0) result.Warnings.Add("Scripts/ 存在但没有 .cs 脚本。");
                }
                catch (Exception ex)
                {
                    result.Warnings.Add($"Scripts/ 扫描失败：{ex.Message}");
                }
            }

            return result;
        }

        /// <summary>读取 build-info.json 的 selfContained/singleFile（旧输出无文件时都 false）。</summary>
        private static (bool SingleFile, bool SelfContained) ReadBuildFlags(string root)
        {
            try
            {
                string path = Path.Combine(root, GameProjectManifest.BuildInfoFileName);
                if (!File.Exists(path)) return (false, false);
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var r = doc.RootElement;
                bool single = r.TryGetProperty("singleFile", out var sf) && sf.ValueKind == JsonValueKind.True;
                bool self = r.TryGetProperty("selfContained", out var sc) && sc.ValueKind == JsonValueKind.True;
                return (single, self);
            }
            catch
            {
                return (false, false);
            }
        }

        private static void ValidateAssetManifest(string contentDir, string manifestPath,
            GameProjectValidationResult result)
        {
            AssetManifest? manifest;
            try
            {
                manifest = JsonSerializer.Deserialize<AssetManifest>(File.ReadAllText(manifestPath));
            }
            catch (Exception ex)
            {
                result.Errors.Add($"Content/assets.json 解析失败：{ex.Message}");
                return;
            }

            if (manifest?.assets == null)
            {
                result.Warnings.Add("Content/assets.json 没有 assets 列表。");
                return;
            }

            foreach (var entry in manifest.assets)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.name)) continue;
                if (string.IsNullOrWhiteSpace(entry.type))
                {
                    result.Errors.Add($"资产《{entry.name}》缺少 type。");
                    continue;
                }
                if (!ManifestParser.TryResolveAlias(entry.type, out _))
                {
                    result.Errors.Add($"资产《{entry.name}》的 type '{entry.type}' 未注册别名。");
                }
                if (string.IsNullOrWhiteSpace(entry.uri)) continue;
                if (entry.uri.StartsWith("res:", StringComparison.OrdinalIgnoreCase)) continue;
                if (Path.IsPathRooted(entry.uri)) continue;

                string uri = entry.uri;
                if (!string.IsNullOrEmpty(manifest.basePath))
                    uri = manifest.basePath.TrimEnd('/', '\\') + "/" + uri.TrimStart('/', '\\');
                string full = Path.GetFullPath(Path.Combine(contentDir,
                    uri.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar)));
                if (!File.Exists(full))
                    result.Errors.Add($"资产文件缺失：{entry.name} → {entry.uri}");
            }
        }
    }
}
