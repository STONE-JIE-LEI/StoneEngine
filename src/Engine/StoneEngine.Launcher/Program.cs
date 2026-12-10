using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using StoneEngine.Packaging;

namespace StoneEngine.Launcher
{
    /// <summary>
    /// 引擎包 + 游戏包启动器：
    /// <code>
    /// StoneEngine.Launcher.exe --engine Engine.sepk --game Game.segpkg [--validate] [--smoke=45] [--no-wait]
    /// </code>
    /// 引擎包解到共享缓存（按 SHA256 复用），游戏包解到独立缓存，
    /// 再用引擎包里的 StoneEngine.Player.exe 加载游戏包的 game.json。
    /// </summary>
    internal static class Program
    {
        private const string LogFileName = "launcher.log";
        private static string _logPath = string.Empty;

        private static int Main(string[] args)
        {
            try
            {
                return Run(args);
            }
            catch (Exception ex)
            {
                Log($"FATAL {ex.GetType().Name}: {ex.Message}");
                return 1;
            }
        }

        private static int Run(string[] args)
        {
            string? enginePackage = null;
            string? gamePackage = null;
            string? cacheRoot = null;
            bool noWait = false;
            bool validate = false;
            bool inputProbe = false;
            int smokeFrames = 0;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg is "--engine" or "-e") { enginePackage = Next(args, ref i, arg); }
                else if (arg is "--game" or "-g") { gamePackage = Next(args, ref i, arg); }
                else if (arg is "--cache") { cacheRoot = Next(args, ref i, arg); }
                else if (arg is "--no-wait") { noWait = true; }
                else if (arg is "--wait") { noWait = false; }
                else if (arg is "--validate") { validate = true; }
                else if (arg is "--input-probe") { inputProbe = true; }
                else if (arg.StartsWith("--smoke=", StringComparison.OrdinalIgnoreCase)
                         && int.TryParse(arg["--smoke=".Length..], out int frames) && frames > 0)
                    smokeFrames = frames;
                else if (arg is "--help" or "-h" or "/?")
                {
                    PrintUsage();
                    return 0;
                }
                else
                {
                    Console.Error.WriteLine($"未知参数：{arg}");
                    PrintUsage();
                    return 2;
                }
            }

            if (string.IsNullOrWhiteSpace(enginePackage) || string.IsNullOrWhiteSpace(gamePackage))
            {
                PrintUsage();
                return 2;
            }

            enginePackage = Path.GetFullPath(enginePackage);
            gamePackage = Path.GetFullPath(gamePackage);
            cacheRoot = string.IsNullOrWhiteSpace(cacheRoot)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "StoneEngine", "Packages")
                : Path.GetFullPath(cacheRoot);
            Directory.CreateDirectory(cacheRoot);
            _logPath = Path.Combine(cacheRoot, LogFileName);

            Log($"Launcher 启动：engine={enginePackage}");
            Log($"Launcher 启动：game={gamePackage}");

            PackageManifest engineManifest = PackageArchive.Verify(enginePackage, PackageKind.Engine);
            PackageManifest gameManifest = PackageArchive.Verify(gamePackage, PackageKind.Game);
            Log($"引擎包：{engineManifest.Name} v{engineManifest.Version}，入口 {engineManifest.Entry}，文件 {engineManifest.FileCount}");
            Log($"游戏包：{gameManifest.Name} v{gameManifest.Version}，入口 {gameManifest.Entry}，文件 {gameManifest.FileCount}");

            string engineDir = EnsureExtracted(enginePackage, engineManifest, "engine", cacheRoot);
            string gameDir = EnsureExtracted(gamePackage, gameManifest, "games", cacheRoot);

            string playerExe = Path.Combine(engineDir, engineManifest.Entry);
            if (!File.Exists(playerExe))
            {
                Log($"引擎包入口不存在：{playerExe}");
                return 1;
            }
            string manifestPath = Path.Combine(gameDir, gameManifest.Entry);
            if (!File.Exists(manifestPath))
            {
                Log($"游戏包入口不存在：{manifestPath}");
                return 1;
            }

            string playerArgs = $"--manifest \"{manifestPath}\"";
            if (validate) playerArgs += " --validate";
            if (inputProbe) playerArgs += " --input-probe";
            if (smokeFrames > 0) playerArgs += $" --smoke={smokeFrames}";

            Log($"启动 Player：{playerExe} {playerArgs}");
            var psi = new ProcessStartInfo(playerExe, playerArgs)
            {
                WorkingDirectory = engineDir,
                UseShellExecute = false,
            };
            using Process process = Process.Start(psi) ?? throw new InvalidOperationException("Player 启动失败");
            if (noWait)
            {
                Log($"Player 已启动（PID={process.Id}），Launcher 退出。");
                return 0;
            }

            process.WaitForExit();
            Log($"Player 退出码：{process.ExitCode}");
            return process.ExitCode;
        }

        private static string EnsureExtracted(string packagePath, PackageManifest manifest,
            string category, string cacheRoot)
        {
            string hash = PackageArchive.ComputeHash(packagePath);
            bool stableGameDir = string.Equals(category, "games", StringComparison.OrdinalIgnoreCase);
            // 游戏数据目录按游戏名固定（更新包时保留 Saves/）；引擎按包哈希隔离，可同时存在多版本。
            string dir = stableGameDir
                ? Path.Combine(cacheRoot, category, Sanitize(manifest.Name))
                : Path.Combine(cacheRoot, category,
                    $"{Sanitize(manifest.Name)}-{manifest.Version}-{hash[..16]}");
            string ready = Path.Combine(dir, ".ready");
            if (File.Exists(ready))
            {
                try
                {
                    if (string.Equals(File.ReadAllText(ready).Trim(), hash, StringComparison.Ordinal))
                        return dir;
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
                    // 存档跟随资源树：游戏包里的 Content/Saves（旧包回退根 Saves）。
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

        private static string Sanitize(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            var chars = (string.IsNullOrWhiteSpace(name) ? "package" : name.Trim())
                .Select(c => invalid.Contains(c) ? '_' : c).ToArray();
            return new string(chars);
        }

        private static string Next(string[] args, ref int i, string option)
        {
            if (i + 1 >= args.Length) throw new ArgumentException($"{option} 缺少参数值");
            return args[++i];
        }

        private static void Log(string message)
        {
            string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
            Console.WriteLine(line);
            try
            {
                if (!string.IsNullOrEmpty(_logPath))
                    File.AppendAllText(_logPath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch { /* 日志失败不影响启动 */ }
        }

        private static void PrintUsage()
        {
            Console.WriteLine("StoneEngine.Launcher");
            Console.WriteLine("  --engine <path.sepk>   引擎运行库包");
            Console.WriteLine("  --game <path.segpkg>   游戏数据包");
            Console.WriteLine("  --cache <dir>          解压缓存目录（默认 %LOCALAPPDATA%\\StoneEngine\\Packages）");
            Console.WriteLine("  --validate             传给 Player：只校验");
            Console.WriteLine("  --smoke=N              传给 Player：冒烟 N 帧");
            Console.WriteLine("  --input-probe          传给 Player：输入探针");
            Console.WriteLine("  --no-wait              启动后立即退出（默认等待 Player 退出并透传退出码）");
        }
    }
}
