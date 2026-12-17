using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace StoneEngine.SelfCheck;

/// <summary>
/// 一键自检/冒烟入口：把引擎 ConsoleVerify、编辑器 --selfcheck、Player --validate/--smoke
/// 编排到同一个控制台进程，统一超时、日志与退出码。
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }
        string repoRoot = FindRepoRoot();
        string configuration = GetOption(args, "--configuration") ?? "Debug";
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string logRoot = Path.Combine(Path.GetTempPath(), "StoneEngineSelfCheck", stamp);
        Directory.CreateDirectory(logRoot);

        bool build = args.Contains("--build", StringComparer.OrdinalIgnoreCase);
        bool all = args.Length == 0 || args.Contains("--all", StringComparer.OrdinalIgnoreCase)
                   || args.Contains("--m1", StringComparer.OrdinalIgnoreCase);
        bool engine = all || args.Contains("--engine", StringComparer.OrdinalIgnoreCase);
        bool editor = all || args.Contains("--editor", StringComparer.OrdinalIgnoreCase);
        bool player = all || args.Contains("--player", StringComparer.OrdinalIgnoreCase);

        Console.WriteLine($"[SelfCheck] root={repoRoot}");
        Console.WriteLine($"[SelfCheck] configuration={configuration} log={logRoot}");

        var failures = new List<string>();
        if (build)
        {
            Build(repoRoot, configuration, logRoot, failures);
            if (failures.Count > 0) return Finish(failures, logRoot);
        }

        if (engine) RunEngine(repoRoot, configuration, logRoot, failures);
        if (editor) RunEditor(repoRoot, configuration, logRoot, failures);
        if (player) RunPlayer(repoRoot, configuration, logRoot, failures);

        return Finish(failures, logRoot);
    }

    private static int Finish(List<string> failures, string logRoot)
    {
        Console.WriteLine();
        if (failures.Count == 0)
        {
            Console.WriteLine($"[SelfCheck] ALL_PASS log={logRoot}");
            return 0;
        }

        Console.WriteLine($"[SelfCheck] FAILED ({failures.Count}) log={logRoot}");
        foreach (string failure in failures) Console.WriteLine("  - " + failure);
        return 1;
    }

    private static void Build(string root, string configuration, string logRoot, List<string> failures)
    {
        string[] projects =
        {
            Path.Combine(root, "src", "Engine", "StoneEngine.sln"),
            Path.Combine(root, "src", "Editor", "StoneEngine.Editor.sln"),
            Path.Combine(root, "tools", "StoneEngine.ConsoleVerify", "StoneEngine.ConsoleVerify.csproj"),
        };
        foreach (string project in projects)
        {
            if (!File.Exists(project))
            {
                failures.Add($"构建目标不存在：{project}");
                continue;
            }
            var result = RunProcess("dotnet",
                $"build \"{project}\" -c {configuration} --no-restore --nologo",
                Path.GetDirectoryName(project)!, 600_000,
                Path.Combine(logRoot, $"build-{Path.GetFileNameWithoutExtension(project)}.log"));
            if (result.ExitCode != 0) failures.Add($"构建失败：{Path.GetFileName(project)}");
        }
    }

    private static void RunEngine(string root, string configuration, string logRoot, List<string> failures)
    {
        string exe = Path.Combine(root, "tools", "StoneEngine.ConsoleVerify", "bin",
            configuration, "net8.0-windows", "StoneEngine.ConsoleVerify.exe");
        if (!File.Exists(exe))
        {
            failures.Add($"ConsoleVerify 不存在，请先 --build：{exe}");
            return;
        }

        var result = RunProcess(exe, "", Path.GetDirectoryName(exe)!, 600_000,
            Path.Combine(logRoot, "engine-consoleverify.log"));
        if (result.ExitCode != 0) failures.Add("引擎 ConsoleVerify 退出码非 0");
        if (Regex.IsMatch(result.Output, @"(?m)^FAIL\b|\[FAIL\]", RegexOptions.IgnoreCase))
            failures.Add("引擎 ConsoleVerify 出现 FAIL");
        PrintTail("engine", result);
    }

    private static void RunEditor(string root, string configuration, string logRoot, List<string> failures)
    {
        // 自检是独立工程（StoneEngine.Editor.SelfCheck：整套编辑器源码 + *SelfCheck.cs 另编一个 Exe）；
        // 产品 StoneEngine.Editor 不编入任何自检源文件（仅薄桩），这里先按需构建独立自检产物再运行。
        string project = Path.Combine(root, "src", "Editor", "StoneEngine.Editor.SelfCheck", "StoneEngine.Editor.SelfCheck.csproj");
        string exe = Path.Combine(root, "src", "Editor", "StoneEngine.Editor.SelfCheck", "bin",
            configuration, "net8.0-windows", "StoneEngine.Editor.exe");
        if (!File.Exists(project))
        {
            failures.Add($"编辑器自检工程不存在：{project}");
            return;
        }

        var build = RunProcess("dotnet",
            $"build \"{project}\" -c {configuration} --no-restore --nologo",
            Path.GetDirectoryName(project)!, 600_000,
            Path.Combine(logRoot, "build-editor-selfcheck.log"));
        if (build.ExitCode != 0 || !File.Exists(exe))
        {
            failures.Add($"编辑器自检工程构建失败：{exe}");
            PrintTail("editor-selfcheck-build", build);
            return;
        }

        var result = RunProcess(exe, "--selfcheck --smoke=90", Path.GetDirectoryName(exe)!,
            180_000, Path.Combine(logRoot, "editor-selfcheck.log"));
        if (result.TimedOut) failures.Add("编辑器 selfcheck 超时（180s）");
        if (result.ExitCode != 0) failures.Add($"编辑器 selfcheck 退出码 {result.ExitCode}");
        if (Regex.IsMatch(result.Output, @"(?m)^FAIL\b|\[SelfCheck\].*FAIL|Unhandled exception",
                RegexOptions.IgnoreCase))
            failures.Add("编辑器 selfcheck 出现 FAIL/未处理异常");
        PrintTail("editor", result);
    }

    private static void RunPlayer(string root, string configuration, string logRoot, List<string> failures)
    {
        string playRoot = Path.Combine(root, "src", "Editor", "StoneEngine.Editor", "bin",
            configuration, "Play");
        string? exe = Directory.Exists(playRoot)
            ? Directory.EnumerateFiles(playRoot, "StoneEngine.Player.exe", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;
        if (exe == null)
        {
            Console.WriteLine("[SelfCheck] player SKIP：没有已构建的 Play 输出（先 F5 或传 --player）。");
            return;
        }

        string dir = Path.GetDirectoryName(exe)!;
        var validate = RunProcess(exe, "--validate", dir, 90_000,
            Path.Combine(logRoot, "player-validate.log"));
        if (validate.ExitCode != 0 || !validate.Output.Contains("PLAYER_VALIDATE_PASS", StringComparison.Ordinal))
            failures.Add($"Player --validate 失败：{exe}");
        PrintTail("player-validate", validate);

        var smoke = RunProcess(exe, "--smoke=60", dir, 120_000,
            Path.Combine(logRoot, "player-smoke.log"));
        if (smoke.ExitCode != 0) failures.Add($"Player --smoke 退出码 {smoke.ExitCode}：{exe}");
        PrintTail("player-smoke", smoke);
    }

    private static void PrintTail(string name, ProcessResult result)
    {
        string[] lines = result.Output.Split('\n');
        Console.WriteLine($"\n[SelfCheck] {name} exit={result.ExitCode} timedOut={result.TimedOut} lines={lines.Length}");
        foreach (string line in lines.Where(l => l.Length > 0).TakeLast(8))
            Console.WriteLine("  " + line.TrimEnd());
    }

    private static ProcessResult RunProcess(string exe, string arguments, string workingDirectory,
        int timeoutMs, string logPath)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(exe, arguments)
            {
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            },
        };
        process.Start();
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        bool exited = process.WaitForExit(timeoutMs);
        if (!exited)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            try { process.WaitForExit(5000); } catch { }
        }

        string output = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
        try { File.WriteAllText(logPath, output); } catch { }
        return new ProcessResult(exited ? process.ExitCode : -1, output, !exited);
    }

    private static string? GetOption(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return null;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Engine", "StoneEngine.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("无法定位 StoneEngine 仓库根（缺少 src/Engine/StoneEngine.sln）。");
    }

    private sealed record ProcessResult(int ExitCode, string Output, bool TimedOut);
}
