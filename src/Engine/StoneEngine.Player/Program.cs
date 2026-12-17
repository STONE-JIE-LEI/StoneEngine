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
            PlayerLog.Initialize(outputRoot);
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
                // hostDirectory = 运行宿主所在目录：构建 staging 裁剪后，校验器据 manifest.EnabledModules
                // 核对已启用模块 DLL 是否齐备、未启用模块 DLL 是否已从输出剔除。
                var result = GameProjectValidator.Validate(outputRoot, manifestPath, AppContext.BaseDirectory);
                PlayerLog.WriteValidation(result);
                try
                {
                    File.WriteAllText(Path.Combine(outputRoot, "validation.log"),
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
                shotPath, shotFrame, renderProbe);

            // 引擎初始化开始前的模块钩子（GUI 在此解析 --no-ui/--gui-resize-test/--probe/--shot，Audio 在此安装
            // 按名解析器等）；随后才 Run → Initialize（服务初始化 → 场景装配 → OnSceneInitialized 模块钩子）。
            EngineModuleRegistry.OnEngineStarting(game, args);
            game.Run();
            PlayerLog.Info("Player 正常退出。");
            return 0;
        }
    }
}
