using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Editor.Data
{
    /// <summary>一次 SpineImport 调用的结果（UI toast / 无头测试都读它；永不因工具缺失/失败抛异常）。</summary>
    public sealed class SpineImportOutcome
    {
        public bool Success { get; set; }
        /// <summary>工具可执行文件/脚本未找到（≠ 转换失败）。</summary>
        public bool ToolMissing { get; set; }
        public int ExitCode { get; set; } = -1;
        public string Message { get; set; } = string.Empty;
        public string StdOut { get; set; } = string.Empty;
        public string StdErr { get; set; } = string.Empty;
        public string? ToolPath { get; set; }
        public string? OutSkel { get; set; }
        public string? OutAtlas { get; set; }
    }

    /// <summary>
    /// 「导入 Spine JSON」的纯逻辑层（无 ImGui / 可无头测试）：参数构造、输出路径决策、工具查找、进程调用。
    /// <para>
    /// 调用的是独立工具 <c>tools/StoneEngine.SpineImport</c>（进程方式，不改工具、不增加 Editor→tool 工程引用）：
    /// <c>StoneEngine.SpineImport --spine &lt;in.json&gt; --out &lt;out.skel&gt; [--atlas &lt;in.atlas&gt; --out-atlas &lt;out.skatlas&gt;] [--best-effort]</c>。
    /// </para>
    /// <para>
    /// 工具查找顺序：显式路径 → 环境变量 <c>STONE_SPINE_IMPORT</c> → 编辑器输出目录旁 → 从起始目录上溯到仓库根的
    /// <c>tools/StoneEngine.SpineImport/bin/**/StoneEngine.SpineImport.{exe,dll}</c>。找到 .dll 时经 <c>dotnet &lt;dll&gt;</c> 启动。
    /// 找不到 → <see cref="SpineImportOutcome.ToolMissing"/>=true 且 Message 含构建提示；<b>不抛异常</b>。
    /// </para>
    /// </summary>
    public static class SpineImportLauncher
    {
        /// <summary>工具工程相对仓库根的路径（报错提示/查找用）。</summary>
        public const string ToolProjectRelativePath = "tools/StoneEngine.SpineImport/StoneEngine.SpineImport.csproj";

        /// <summary>
        /// 为已选 .json/.skel 找出同目录候选 .atlas（不递归）：同名 stem 优先，其余按文件名排序。
        /// UI 只在「候选恰好 1 个」时自动使用；0 个则完全跳过选图集对话框；>1 个才让用户选。
        /// </summary>
        public static IReadOnlyList<string> FindAtlasCandidates(string inputPath)
        {
            var list = new List<string>();
            try
            {
                if (string.IsNullOrWhiteSpace(inputPath)) return list;
                string full = Path.GetFullPath(inputPath);
                string? dir = Path.GetDirectoryName(full);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return list;
                string stem = Path.GetFileNameWithoutExtension(full);
                foreach (string p in Directory.EnumerateFiles(dir, "*.atlas", SearchOption.TopDirectoryOnly)) list.Add(Path.GetFullPath(p));
                list.Sort((a, b) =>
                {
                    bool sa = string.Equals(Path.GetFileNameWithoutExtension(a), stem, StringComparison.OrdinalIgnoreCase);
                    bool sb = string.Equals(Path.GetFileNameWithoutExtension(b), stem, StringComparison.OrdinalIgnoreCase);
                    if (sa != sb) return sa ? -1 : 1;
                    return string.CompareOrdinal(a, b);
                });
            }
            catch { /* 权限/枚举失败按无候选处理 */ }
            return list;
        }

        /// <summary>输入是否为 Spine 二进制骨骼（.skel）；JSON 输入仍走既有 Spine JSON 路径。</summary>
        public static bool IsBinarySkeletonInput(string? path)
            => !string.IsNullOrWhiteSpace(path) && string.Equals(Path.GetExtension(path), ".skel", StringComparison.OrdinalIgnoreCase);

        /// <summary>构造传给 StoneEngine.SpineImport 的参数列表（不含 exe 自身；顺序稳定；纯函数、可无头断言）。</summary>
        public static IReadOnlyList<string> BuildArguments(string jsonPath, string outSkelPath,
            string? atlasPath = null, string? outAtlasPath = null, string? reportPath = null, bool bestEffort = false,
            string? spineVersion = null)
        {
            if (string.IsNullOrWhiteSpace(jsonPath)) throw new ArgumentException("Spine JSON 输入路径为空。", nameof(jsonPath));
            if (string.IsNullOrWhiteSpace(outSkelPath)) throw new ArgumentException("输出 .skel 路径为空。", nameof(outSkelPath));
            bool hasAtlas = !string.IsNullOrWhiteSpace(atlasPath);
            bool hasOutAtlas = !string.IsNullOrWhiteSpace(outAtlasPath);
            if (hasOutAtlas && !hasAtlas) throw new ArgumentException("--out-atlas 需要同时提供 --atlas。", nameof(outAtlasPath));
            var args = new List<string> { "--spine", jsonPath, "--out", outSkelPath };
            if (hasAtlas) { args.Add("--atlas"); args.Add(atlasPath!); }
            if (hasOutAtlas) { args.Add("--out-atlas"); args.Add(outAtlasPath!); }
            if (!string.IsNullOrWhiteSpace(reportPath)) { args.Add("--report"); args.Add(reportPath!); }
            if (bestEffort) args.Add("--best-effort");
            if (!string.IsNullOrWhiteSpace(spineVersion)) { args.Add("--spine-version"); args.Add(spineVersion!.Trim()); }
            return args;
        }

        /// <summary>
        /// 决定输出路径（纯决策；不会建目录/写文件）：
        /// · JSON 输入：在 Content 内 → 输出同目录；在 Content 外 → 输出到 <c>Content/Skeletal/</c>；
        /// · Spine 二进制 .skel 输入：**始终**输出到 <c>Content/Skeletal/</c>（避免转换产物与 Spine 源文件混在一起/覆盖源文件）；
        /// · 输出名 = 输入文件名去扩展名 + <c>.skel</c>；带 atlas 时输出 <c>&lt;stem&gt;_atlas.skatlas</c>（避免与骨骼同名导致运行时资源冲突）；
        /// · 若目标已存在 → 自动加 <c>_2</c>、<c>_3</c>… 后缀（不覆盖既有资产）。
        /// </summary>
        public static (string SkeletonPath, string? AtlasPath) ResolveOutputs(string jsonPath, string? atlasPath, string? contentDir)
        {
            if (string.IsNullOrWhiteSpace(jsonPath)) throw new ArgumentException("Spine JSON 输入路径为空。", nameof(jsonPath));
            string jsonFull = Path.GetFullPath(jsonPath);
            string stem = Path.GetFileNameWithoutExtension(jsonFull);
            if (string.IsNullOrWhiteSpace(stem)) stem = "Skeleton";
            string jsonDir = Path.GetDirectoryName(jsonFull) ?? string.Empty;
            string outDir = jsonDir;
            bool binaryInput = IsBinarySkeletonInput(jsonFull);
            if (!string.IsNullOrWhiteSpace(contentDir))
            {
                string contentFull = Path.GetFullPath(contentDir!).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                bool inside = jsonDir.Equals(contentFull, StringComparison.OrdinalIgnoreCase)
                    || jsonDir.StartsWith(contentFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                // Spine 二进制 .skel 是外部源格式；转换产物统一写到 Content/Skeletal，绝不覆盖源文件。
                if (binaryInput || !inside) outDir = Path.Combine(contentFull, "Skeletal");
            }
            bool wantAtlas = !string.IsNullOrWhiteSpace(atlasPath);
            string skel = Path.Combine(outDir, stem + ".skel");
            int n = 2;
            while (File.Exists(skel) || (wantAtlas && File.Exists(Path.Combine(outDir, Path.GetFileNameWithoutExtension(skel) + "_atlas.skatlas"))))
            {
                skel = Path.Combine(outDir, stem + "_" + n + ".skel");
                n++;
            }
            string? outAtlas = wantAtlas ? Path.Combine(outDir, Path.GetFileNameWithoutExtension(skel) + "_atlas.skatlas") : null;
            return (skel, outAtlas);
        }

        /// <summary>查找 StoneEngine.SpineImport 工具（exe 或 dll 的完整路径；找不到返回 null）。</summary>
        public static string? FindToolExecutable(string? explicitToolPath = null, string? startDir = null)
        {
            if (!string.IsNullOrWhiteSpace(explicitToolPath))
                return File.Exists(explicitToolPath) ? Path.GetFullPath(explicitToolPath!) : null;

            string? env = Environment.GetEnvironmentVariable("STONE_SPINE_IMPORT");
            if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return Path.GetFullPath(env!);

            string baseDir = string.IsNullOrWhiteSpace(startDir) ? AppContext.BaseDirectory : startDir!;
            // 1) 与编辑器输出同目录（发布时可能被一起带上）。
            foreach (string name in new[] { "StoneEngine.SpineImport.exe", "StoneEngine.SpineImport.dll" })
            {
                string p = Path.Combine(baseDir, name);
                if (File.Exists(p)) return Path.GetFullPath(p);
            }

            // 2) 从起始目录上溯仓库根，找 tools/StoneEngine.SpineImport/bin/**/StoneEngine.SpineImport.{exe,dll}。
            DirectoryInfo? dir = null;
            try { dir = new DirectoryInfo(Path.GetFullPath(baseDir)); } catch { return null; }
            while (dir != null)
            {
                string toolDir = Path.Combine(dir.FullName, "tools", "StoneEngine.SpineImport");
                if (File.Exists(Path.Combine(toolDir, "StoneEngine.SpineImport.csproj")))
                {
                    string binDir = Path.Combine(toolDir, "bin");
                    if (Directory.Exists(binDir))
                    {
                        try
                        {
                            foreach (string pattern in new[] { "StoneEngine.SpineImport.exe", "StoneEngine.SpineImport.dll" })
                            {
                                string? hit = Directory.EnumerateFiles(binDir, pattern, SearchOption.AllDirectories)
                                    .OrderByDescending(p => p.Contains("Debug", StringComparison.OrdinalIgnoreCase))
                                    .ThenByDescending(p => p.Contains("net8.0-windows", StringComparison.OrdinalIgnoreCase))
                                    .FirstOrDefault();
                                if (hit != null) return Path.GetFullPath(hit);
                            }
                        }
                        catch { /* 枚举失败当作未找到，继续上溯 */ }
                    }
                }
                dir = dir.Parent;
            }
            return null;
        }

        /// <summary>缺失工具时的统一提示（UI toast / 日志 / 测试断言共用）。</summary>
        public static string MissingToolMessage =>
            "未找到 StoneEngine.SpineImport 工具。请先构建：`dotnet build " + ToolProjectRelativePath + " -c Debug`" +
            "（或设置环境变量 STONE_SPINE_IMPORT 指向其 exe/dll）。";

        /// <summary>
        /// 以独立进程调用 StoneEngine.SpineImport 完成一次导入。任何失败（缺工具/输入缺失/超时/非零退出）
        /// 都收敛为 <see cref="SpineImportOutcome"/>（不抛）；成功且退出码 0 时产物应已写出。
        /// </summary>
        public static SpineImportOutcome Run(string jsonPath, string outSkelPath,
            string? atlasPath = null, string? outAtlasPath = null, string? reportPath = null, bool bestEffort = false,
            string? explicitToolPath = null, string? searchStartDir = null, int timeoutMs = 60000,
            string? spineVersion = null)
        {
            var outcome = new SpineImportOutcome { OutSkel = outSkelPath, OutAtlas = outAtlasPath };
            try
            {
                if (string.IsNullOrWhiteSpace(jsonPath) || !File.Exists(jsonPath))
                {
                    outcome.Message = "找不到 Spine 输入：" + (jsonPath ?? "<空>");
                    return outcome;
                }
                if (!string.IsNullOrWhiteSpace(atlasPath) && !File.Exists(atlasPath))
                {
                    outcome.Message = "找不到 Spine .atlas 输入：" + atlasPath;
                    return outcome;
                }
                if (string.IsNullOrWhiteSpace(outSkelPath))
                {
                    outcome.Message = "输出 .skel 路径为空。";
                    return outcome;
                }

                string? tool = FindToolExecutable(explicitToolPath, searchStartDir);
                outcome.ToolPath = tool;
                if (tool == null)
                {
                    outcome.ToolMissing = true;
                    outcome.Message = MissingToolMessage;
                    return outcome;
                }

                IReadOnlyList<string> arguments = BuildArguments(jsonPath, outSkelPath, atlasPath, outAtlasPath, reportPath, bestEffort, spineVersion);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outSkelPath))!);
                    if (!string.IsNullOrWhiteSpace(outAtlasPath))
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outAtlasPath!))!);
                }
                catch (Exception ex) { outcome.Message = "无法创建输出目录：" + ex.Message; return outcome; }

                var psi = new ProcessStartInfo
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    // 不设 StandardOutputEncoding：工具在 Windows 重定向时的 Console 输出是系统 OEM 代码页（中文 GBK），
                    // 统一读原始字节后按「UTF-8 严格 → GBK(936) → UTF-8 宽松」解码（见 DecodeChildOutput）。
                    WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(outSkelPath)) ?? Environment.CurrentDirectory,
                };
                if (tool.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) { psi.FileName = "dotnet"; psi.ArgumentList.Add(tool); }
                else psi.FileName = tool;
                foreach (string a in arguments) psi.ArgumentList.Add(a);

                using Process process = new Process { StartInfo = psi };
                if (!process.Start()) { outcome.Message = "无法启动 StoneEngine.SpineImport 进程。"; return outcome; }
                Task<byte[]> outTask = ReadAllAsync(process.StandardOutput.BaseStream);
                Task<byte[]> errTask = ReadAllAsync(process.StandardError.BaseStream);
                bool exited = process.WaitForExit(Math.Max(1000, timeoutMs));
                if (!exited)
                {
                    try { process.Kill(entireProcessTree: true); } catch { }
                    try { process.WaitForExit(2000); } catch { }
                    outcome.Message = $"StoneEngine.SpineImport 超时（>{timeoutMs}ms），已终止。";
                    return outcome;
                }
                process.WaitForExit();
                try
                {
                    outcome.StdOut = DecodeChildOutput(outTask.GetAwaiter().GetResult());
                    outcome.StdErr = DecodeChildOutput(errTask.GetAwaiter().GetResult());
                }
                catch { }
                outcome.ExitCode = process.ExitCode;
                bool filesOk = File.Exists(outSkelPath) && (string.IsNullOrWhiteSpace(outAtlasPath) || File.Exists(outAtlasPath));
                outcome.Success = process.ExitCode == 0 && filesOk;
                if (outcome.Success)
                {
                    outcome.Message = "Spine 导入完成：" + outSkelPath + (string.IsNullOrWhiteSpace(outAtlasPath) ? string.Empty : "；" + outAtlasPath);
                }
                else
                {
                    outcome.Message = "Spine 导入失败（退出码 " + process.ExitCode + "）：" + FirstMeaningfulLine(outcome.StdErr, outcome.StdOut);
                }
                return outcome;
            }
            catch (Exception ex)
            {
                outcome.Message = $"Spine 导入调用异常：{ex.GetType().Name}: {ex.Message}";
                return outcome;
            }
        }

        private static async Task<byte[]> ReadAllAsync(Stream stream)
        {
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms).ConfigureAwait(false);
            return ms.ToArray();
        }

        /// <summary>
        /// 解码子进程输出字节：先按严格 UTF-8；失败则按 GBK(936)（Windows 中文控制台 OEM 代码页）；再失败回退宽松 UTF-8。纯函数。
        /// </summary>
        public static string DecodeChildOutput(byte[]? bytes)
        {
            if (bytes == null || bytes.Length == 0) return string.Empty;
            try { return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes); }
            catch (DecoderFallbackException) { }
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                return Encoding.GetEncoding(936).GetString(bytes);
            }
            catch { return Encoding.UTF8.GetString(bytes); }
        }

        /// <summary>从工具输出中取一行最有用的错误（优先含 ERROR / 失败 / 找不到 的行）。纯函数。</summary>
        public static string FirstMeaningfulLine(string? stderr, string? stdout)
        {
            static string[] Lines(string? s) => string.IsNullOrWhiteSpace(s)
                ? Array.Empty<string>()
                : s!.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string[] errLines = Lines(stderr);
            string[] outLines = Lines(stdout);
            string[] preferred = errLines.Concat(outLines).Where(l =>
                l.Contains("ERROR", StringComparison.OrdinalIgnoreCase)
                || l.Contains("转换失败", StringComparison.Ordinal)
                || l.Contains("找不到", StringComparison.Ordinal)
                || l.Contains("失败", StringComparison.Ordinal)).ToArray();
            string line = preferred.FirstOrDefault() ?? errLines.FirstOrDefault() ?? outLines.LastOrDefault() ?? "（无工具输出）";
            line = line.Trim();
            return line.Length > 300 ? line[..300] + "…" : line;
        }
    }
}
