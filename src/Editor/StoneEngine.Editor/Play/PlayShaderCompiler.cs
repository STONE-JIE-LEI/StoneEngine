using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace StoneEngine.Editor.Play
{
    /// <summary>
    /// 把 Play 输出 Content 中的 <c>.fx</c> 编译成同名 <c>.mgfxo</c>。
    /// <para>
    /// 使用 PlayerHost 随包投放的 mgfxc 运行包（<c>StoneEngineBuildTools/mgfxc/mgfxc.dll</c>）；
    /// 编译失败只记警告——引擎运行时会按“资源异常”安全回退，不阻断 Play 启动。
    /// </para>
    /// </summary>
    public static class PlayShaderCompiler
    {
        private const string Profile = "DirectX_11";

        /// <summary>编译 <paramref name="contentDirectory"/> 下全部 .fx；返回警告列表。</summary>
        public static List<string> CompileAll(string contentDirectory, string playerHostDirectory,
            CancellationToken cancellationToken = default)
        {
            var warnings = new List<string>();
            if (!Directory.Exists(contentDirectory)) return warnings;

            string mgfxc = Path.Combine(playerHostDirectory, "StoneEngineBuildTools", "mgfxc", "mgfxc.dll");
            if (!File.Exists(mgfxc))
            {
                warnings.Add("PlayerHost 未携带 mgfxc 运行包，工程 .fx 未编译；请确认 Player 项目设置了 StoneEngineIncludeShaderCompiler=true。");
                return warnings;
            }

            string[] fxFiles;
            try { fxFiles = Directory.GetFiles(contentDirectory, "*.fx", SearchOption.AllDirectories); }
            catch (Exception ex)
            {
                warnings.Add("扫描工程 .fx 失败：" + ex.Message);
                return warnings;
            }

            foreach (string fx in fxFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string mgfxo = Path.ChangeExtension(fx, ".mgfxo");
                try
                {
                    if (File.Exists(mgfxo) &&
                        File.GetLastWriteTimeUtc(mgfxo) >= File.GetLastWriteTimeUtc(fx))
                        continue;
                }
                catch { /* 时间戳读失败：照常尝试编译 */ }

                string? dir = Path.GetDirectoryName(fx);
                if (string.IsNullOrEmpty(dir)) continue;

                var psi = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    Arguments = $"\"{mgfxc}\" \"{Path.GetFileName(fx)}\" \"{Path.GetFileName(mgfxo)}\" /Profile:{Profile}",
                    WorkingDirectory = dir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };

                try
                {
                    using var process = Process.Start(psi);
                    if (process == null)
                    {
                        warnings.Add($"着色器编译启动失败：{Path.GetFileName(fx)}");
                        continue;
                    }
                    try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                    using var cancelReg = cancellationToken.Register(() =>
                    {
                        try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                    });
                    if (!process.WaitForExit(120_000))
                    {
                        try { process.Kill(entireProcessTree: true); } catch { }
                        warnings.Add($"着色器编译超时：{Path.GetFileName(fx)}");
                        continue;
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                    if (process.ExitCode != 0)
                        warnings.Add($"着色器编译失败（exit {process.ExitCode}）：{Path.GetFileName(fx)}");
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    warnings.Add($"着色器编译异常《{Path.GetFileName(fx)}》：{ex.GetType().Name}: {ex.Message}");
                }
            }

            return warnings;
        }
    }
}
