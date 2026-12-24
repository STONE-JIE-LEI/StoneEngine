using System;
using System.IO;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Modules;
using StoneEngine.Runtime;

namespace StoneEngine.Player
{
    /// <summary>
    /// 独立游戏宿主入口。由编辑器 F5 生成的输出目录启动：
    /// <code>StoneEngine.Player.exe [--manifest game.json] [--validate] [--smoke=N]</code>
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                return Run(args);
            }
            catch (Exception ex)
            {
                PlayerLog.Error("未处理异常，进程退出。", ex);
                return 1;
            }
        }

        private static int Run(string[] args)
        {
            // 独立运行宿主在 OnInitialize 里立即构建场景：首次脚本编译必须同步完成，
            // 否则 SceneScriptBinder 绑定发生时脚本程序集尚未应用 ⇒ 所有 ScriptComponent 被静默跳过。
            StoneEngine.Script.ScriptOptions.Instance.InitialCompileSynchronous = true;

            string manifestPath = Path.Combine(AppContext.BaseDirectory, GameProjectManifest.FileName);
            bool validate = false;
            bool inputProbe = false;
            bool renderProbe = false;
            bool noUi = false;
            bool guiResizeTest = false;
            int smokeFrames = 0;
            int shotFrame = 30;
            string? shotPath = null;
            string? inputScriptPath = null;
            string? logDirectory = null;
            string? saveRoot = null;
            ScriptedInputScript? inputScript = null;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.Equals(arg, "--validate", StringComparison.OrdinalIgnoreCase))
                {
                    validate = true;
                }
                else if (string.Equals(arg, "--input-probe", StringComparison.OrdinalIgnoreCase))
                {
                    inputProbe = true;
                }
                else if (string.Equals(arg, "--input-script", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    inputScriptPath = args[++i];
                }
                else if (arg.StartsWith("--input-script=", StringComparison.OrdinalIgnoreCase))
                {
                    inputScriptPath = arg["--input-script=".Length..];
                }
                else if (string.Equals(arg, "--manifest", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    manifestPath = Path.GetFullPath(args[++i]);
                }
                else if (arg.StartsWith("--manifest=", StringComparison.OrdinalIgnoreCase))
                {
                    manifestPath = Path.GetFullPath(arg["--manifest=".Length..]);
                }
                else if (string.Equals(arg, "--log-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    logDirectory = Path.GetFullPath(args[++i]);
                }
                else if (arg.StartsWith("--log-dir=", StringComparison.OrdinalIgnoreCase))
                {
                    logDirectory = Path.GetFullPath(arg["--log-dir=".Length..]);
                }
                else if (string.Equals(arg, "--save-root", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    saveRoot = Path.GetFullPath(args[++i]);
                }
                else if (arg.StartsWith("--save-root=", StringComparison.OrdinalIgnoreCase))
                {
                    saveRoot = Path.GetFullPath(arg["--save-root=".Length..]);
                }
                else if (arg.StartsWith("--smoke=", StringComparison.OrdinalIgnoreCase) &&
                         int.TryParse(arg["--smoke=".Length..], out int frames) && frames > 0)
                {
                    smokeFrames = frames;
                }
                else if (string.Equals(arg, "--gui-resize-test", StringComparison.OrdinalIgnoreCase))
                {
                    guiResizeTest = true;
                }
                else if (string.Equals(arg, "--no-ui", StringComparison.OrdinalIgnoreCase))
                {
                    noUi = true;
                }
                else if (string.Equals(arg, "--probe", StringComparison.OrdinalIgnoreCase))
                {
                    renderProbe = true;
                }
                else if (string.Equals(arg, "--shot", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    shotPath = Path.GetFullPath(args[++i]);
                }
                else if (arg.StartsWith("--shot=", StringComparison.OrdinalIgnoreCase))
                {
                    shotPath = Path.GetFullPath(arg["--shot=".Length..]);
                }
                else if (arg.StartsWith("--shot-frame=", StringComparison.OrdinalIgnoreCase) &&
                         int.TryParse(arg["--shot-frame=".Length..], out int shotAt) && shotAt > 0)
                {
                    shotFrame = shotAt;
                }
            }

            string outputRoot = Path.GetDirectoryName(Path.GetFullPath(manifestPath)) ?? AppContext.BaseDirectory;
            // 日志/校验输出目录：安全包模式下由 Launcher 传 --log-dir 指向 userData\Logs；
            // 缺省仍写 manifest 所在目录（旧明文输出/独立调试兼容）。
            string logDir = string.IsNullOrWhiteSpace(logDirectory) ? outputRoot : logDirectory!;
            PlayerLog.Initialize(logDir);
            if (!string.IsNullOrWhiteSpace(inputScriptPath))
            {
                try
                {
                    string json = File.ReadAllText(inputScriptPath);
                    if (ScriptedInputScript.TryParse(json, out inputScript, out string scriptError) && inputScript != null)
                    {
                        PlayerLog.Info($"[ScriptInput] 已加载 {inputScript.Steps.Count} 步，" +
                                       $"最后帧={inputScript.LastFrame}（{inputScriptPath}）");
                    }
                    else
                    {
                        PlayerLog.Warn("[ScriptInput] " + scriptError);
                    }
                }
                catch (Exception ex)
                {
                    PlayerLog.Warn($"[ScriptInput] 读取失败：{ex.GetType().Name}: {ex.Message}");
                }
            }
            PlayerLog.Info($"Player 启动：manifest={manifestPath} validate={validate} smoke={smokeFrames}"
                + (shotPath != null ? $" shot={shotPath}@{shotFrame}" : string.Empty)
                + (renderProbe ? " probe=True" : string.Empty));

            if (validate)
            {
                // P4/Round9：--validate 的校验发生在 EngineModuleHost.Load 之前。可选模块（如 skeletal）的资产别名
                // （SkeletonData/SkeletonAtlas 等）由模块初始化器注册；不预加载时 assets.json 会误报「type 未注册别名」。
                // 修复：先按 manifest.EnabledModules 只做模块预加载（注册别名/loader/白名单，不建 EngineGame、不初始化窗口），
                // 再走原 GameProjectValidator.Validate。预加载失败仅记日志，最终错误/退出码仍由校验器决定。
                try
                {
                    GameProjectManifest validateManifest = GameProjectManifest.Load(manifestPath);
                    EngineModuleLoadResult validateModules = EngineModuleHost.Load(validateManifest);
                    PlayerLog.Info("[Modules/validate] 预加载启用模块（" + (validateModules.Legacy ? "legacy 全量" : "显式清单") + "）：" +
                                   string.Join(", ", validateModules.EnabledIds));
                    foreach (string warning in validateModules.Warnings) PlayerLog.Warn("[Modules/validate] " + warning);
                    foreach (string error in validateModules.Errors) PlayerLog.Warn("[Modules/validate] 预加载出错（交由校验器报告）：" + error);
                    PlayerLog.Info("[Modules/validate] 已预加载可选模块：" +
                                   (validateModules.LoadedOptionalModuleIds.Count == 0 ? "（无）" : string.Join(", ", validateModules.LoadedOptionalModuleIds)));
                }
                catch (Exception ex)
                {
                    PlayerLog.Warn("[Modules/validate] 可选模块预加载失败（继续原校验）：" + ex.GetType().Name + ": " + ex.Message);
                }

                // hostDirectory = 运行宿主所在目录：构建 staging 裁剪后，校验器据 manifest.EnabledModules
                // 核对已启用模块 DLL 是否齐备、未启用模块 DLL 是否已从输出剔除。
                var result = GameProjectValidator.Validate(outputRoot, manifestPath, AppContext.BaseDirectory);
                PlayerLog.WriteValidation(result);
                try
                {
                    File.WriteAllText(Path.Combine(logDir, "validation.log"),
                        result.Summary() + Environment.NewLine +
                        string.Join(Environment.NewLine, result.Errors.ConvertAll(e => "ERROR " + e)) +
                        Environment.NewLine +
                        string.Join(Environment.NewLine, result.Warnings.ConvertAll(w => "WARN  " + w)) +
                        Environment.NewLine);
                }
                catch (Exception ex)
                {
                    PlayerLog.Warn("validation.log 写入失败：" + ex.Message);
                }
                return result.Ok ? 0 : 2;
            }

            // ★ 运行时脚本包密钥（安全三包模式）：Launcher 通过环境变量传 K_scripts（standard base64 32B）。
            //   必须在构造 SceneProjectGame / 首次脚本编译之前写入 PackageKeyOverride；未设置时保持旧反射内置 key 路径（legacy）。
            if (!TryApplyRuntimeScriptKey(out string keyError))
            {
                PlayerLog.Error("[Script] " + keyError);
                return 2;
            }

            var manifest = GameProjectManifest.Load(manifestPath);

            // ★ 动态模块宿主：在构造 EngineGame / 首次场景序列化 / 脚本编译之前，按 manifest.EnabledModules
            //   加载可选模块 DLL（模块初始化器自注册到 EngineModuleRegistry；Particles 的 JSON 转换器也在此时注册）。
            EngineModuleLoadResult moduleLoad = EngineModuleHost.Load(manifest);
            PlayerLog.Info($"[Modules] 启用模块（{(moduleLoad.Legacy ? "legacy 全量" : "显式清单")}）：" +
                           string.Join(", ", moduleLoad.EnabledIds));
            foreach (string warning in moduleLoad.Warnings)
                PlayerLog.Warn("[Modules] " + warning);
            if (!moduleLoad.Ok)
            {
                foreach (string error in moduleLoad.Errors)
                    PlayerLog.Error("[Modules] " + error);
                PlayerLog.Error("[Modules] 模块加载失败，Player 退出。");
                return 2;
            }
            PlayerLog.Info("[Modules] 已加载可选模块：" +
                           (moduleLoad.LoadedOptionalModuleIds.Count == 0
                               ? "（无）"
                               : string.Join(", ", moduleLoad.LoadedOptionalModuleIds)));

            // GUI 相关诊断参数的降级：GUI 未启用（模块未加载）时不能依赖 GUI 模块处理它们，必须给出明确提示，
            // 其中 --gui-resize-test 由 Player 立即失败退出（否则永远等不到断言）；--probe 仍由 Player 输出
            // 场景/渲染诊断并在第 10 帧安全退出。--no-ui 无需处理，正常退出由窗口关闭决定。
            bool guiAvailable = EngineModuleRegistry.Has(EngineModuleIds.Gui);
            if (guiResizeTest && !guiAvailable)
            {
                PlayerLog.Error("[GUI] 当前工程未启用 gui 模块，--gui-resize-test 无法执行；" +
                                "请启用 gui 模块后重新构建并运行。");
                return 2;
            }
            if (noUi && !guiAvailable)
            {
                PlayerLog.Info("[GUI] 当前工程未启用 gui 模块，--no-ui 无需处理（界面组件不会被加载）。");
            }
            if (renderProbe && !guiAvailable)
            {
                PlayerLog.Info("[GUI] 当前工程未启用 gui 模块：--probe 的 GUI 诊断段将跳过（场景/渲染探针仍会输出）。");
            }

            var game = new SceneProjectGame(manifest, smokeFrames, inputProbe, outputRoot, inputScript,
                shotPath, shotFrame, renderProbe, saveRoot);

            // 引擎初始化开始前的模块钩子（GUI 在此解析 --no-ui/--gui-resize-test/--probe/--shot，Audio 在此安装
            // 按名解析器等）；随后才 Run → Initialize（服务初始化 → 场景装配 → OnSceneInitialized 模块钩子）。
            EngineModuleRegistry.OnEngineStarting(game, args);
            game.Run();
            PlayerLog.Info("Player 正常退出。");
            return 0;
        }

        /// <summary>Launcher 传给 Player 的脚本包密钥环境变量（standard base64，32 字节）。</summary>
        private const string RuntimeScriptKeyEnvironmentVariable = "STONE_SCRIPT_PACKAGE_KEY_RUNTIME";

        /// <summary>
        /// 读取并应用运行时脚本包密钥。仅在环境变量存在时生效；为空 = legacy（继续走
        /// <c>ScriptPackageKeyLocator</c> 的反射内置 key）。格式非法返回 false 并给出明确原因。
        /// </summary>
        private static bool TryApplyRuntimeScriptKey(out string error)
        {
            error = string.Empty;
            string? raw = null;
            try { raw = Environment.GetEnvironmentVariable(RuntimeScriptKeyEnvironmentVariable); }
            catch { /* 环境变量不可读时按未设置处理 */ }
            if (string.IsNullOrWhiteSpace(raw)) return true;

            byte[] key;
            try
            {
                key = Convert.FromBase64String(raw.Trim());
            }
            catch (FormatException)
            {
                error = $"{RuntimeScriptKeyEnvironmentVariable} 不是合法的 base64 密钥（期望 32 字节）。";
                return false;
            }
            if (key.Length != StoneEngine.Script.Packaging.ScriptPackageCrypto.KeySize)
            {
                error = $"{RuntimeScriptKeyEnvironmentVariable} 密钥长度错误：{key.Length} 字节（期望 {StoneEngine.Script.Packaging.ScriptPackageCrypto.KeySize}）。";
                return false;
            }
            StoneEngine.Script.ScriptOptions.Instance.PackageKeyOverride = key;
            PlayerLog.Info("[Script] 已接收运行时脚本包密钥（STONE_SCRIPT_PACKAGE_KEY_RUNTIME）。");
            return true;
        }
    }
}
