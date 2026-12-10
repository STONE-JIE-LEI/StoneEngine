using System;
using System.IO;
using StoneEngine;
using StoneEngine.Core;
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
            // 模块级场景序列化转换器必须在任何 SceneAssetSerializer 使用之前注册
            // （与编辑器/Scaffold 启动阶段同一约定；漏掉会导致含粒子等模块属性的场景校验/装载失败）。
            StoneEngine.Particles.ParticlesSceneSerialization.RegisterSceneConverters();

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
                var result = GameProjectValidator.Validate(outputRoot, manifestPath);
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
            var game = new SceneProjectGame(manifest, smokeFrames, inputProbe, outputRoot, inputScript,
                shotPath, shotFrame, renderProbe, noUi, guiResizeTest);
            game.Run();
            PlayerLog.Info("Player 正常退出。");
            return 0;
        }
    }
}
