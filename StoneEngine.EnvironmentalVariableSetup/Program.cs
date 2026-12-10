using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace StoneEngineSetup
{
    class Program
    {
        private const string DotNetMajorVersion = "8.0";

        static void Main(string[] args)
        {
            Console.WriteLine("=== Stone Engine 环境配置工具 ===\n");

            // 引擎根目录：显式 --root > 从当前目录向上找 src/Engine/StoneEngine.sln > 回退程序目录。
            // 不能只看 BaseDirectory：从 bin/Debug/net8.0 启动时那只是 bin 目录，会把 STONE_ENGINE_ROOT 指错。
            string engineRoot = ResolveEngineRoot(args);
            Console.WriteLine($"引擎根目录: {engineRoot}");
            if (!File.Exists(Path.Combine(engineRoot, "src", "Engine", "StoneEngine.sln")))
            {
                Console.WriteLine("⚠️ 未找到 src/Engine/StoneEngine.sln；请确认该目录是 StoneEngine 仓库根，或用 --root <路径> 指定。");
            }

            //检查并提示安装 .NET 8 运行时
            if (IsDotNet8Installed())
            {
                //设置环境变量 STONE_ENGINE_ROOT
                SetEnvironmentVariable(engineRoot);
            }
            else
            {
                CheckAndInstallDotNetRuntime(engineRoot);
            }
            Console.WriteLine();
            Console.WriteLine("按任意键退出...");
            Console.ReadKey();
        }

        /// <summary>
        /// 解析引擎仓库根目录：
        /// ① <c>--root &lt;path&gt;</c>；② 从程序目录向上查找 <c>src/Engine/StoneEngine.sln</c>；
        /// ③ 都找不到时回退程序目录（保持旧行为，便于用户手动修正）。
        /// </summary>
        private static string ResolveEngineRoot(string[] args)
        {
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (string.Equals(args[i], "--root", StringComparison.OrdinalIgnoreCase))
                    return Path.GetFullPath(args[i + 1]).TrimEnd('\\', '/');
            }

            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "src", "Engine", "StoneEngine.sln")))
                    return dir.FullName.TrimEnd('\\', '/');
                dir = dir.Parent;
            }
            return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
        }

        /// <summary>
        /// 设置用户环境变量 STONE_ENGINE_ROOT
        /// </summary>
        private static void SetEnvironmentVariable(string value)
        {
            const string varName = "STONE_ENGINE_ROOT";
            string current = Environment.GetEnvironmentVariable(varName, EnvironmentVariableTarget.User);

            if (!string.IsNullOrEmpty(current) && current.Equals(value, StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"✅ 环境变量 {varName} 已正确设置为: {current}");
            }
            else
            {
                try
                {
                    Environment.SetEnvironmentVariable(varName, value, EnvironmentVariableTarget.User);
                    Console.WriteLine($"✅ 已设置用户环境变量 {varName} = {value}");
                    // 广播系统通知，使变更立即生效（新进程将继承）
                    BroadcastEnvironmentChange();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"❌ 设置环境变量失败: {ex.Message}");
                    Console.WriteLine("请尝试以管理员身份运行本程序（但设置为用户变量通常不需要管理员权限）。");
                }
            }
        }

        /// <summary>
        /// 广播 Windows 环境变量变更消息
        /// </summary>
        private static void BroadcastEnvironmentChange()
        {
            try
            {
                const int HWND_BROADCAST = 0xffff;
                const int WM_SETTINGCHANGE = 0x001A;
                const int SMTO_ABORTIFHUNG = 0x0002;
                SendMessageTimeout(new IntPtr(HWND_BROADCAST), WM_SETTINGCHANGE, IntPtr.Zero, "Environment", 0, 1000, out _);
            }
            catch
            {
                // 广播失败不影响主要功能
            }
        }

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        /// <summary>
        /// 检查是否已安装 .NET 8 运行时，若未安装则询问用户操作
        /// </summary>
        private static void CheckAndInstallDotNetRuntime(string engineRoot)
        {
            Console.WriteLine();
            Console.WriteLine("正在检测 .NET 运行时...");

            bool isInstalled = IsDotNet8Installed();
            if (isInstalled)
            {
                Console.WriteLine("✅ 已检测到 .NET 8 运行时。");
            }

            Console.WriteLine("⚠️ 未检测到 .NET 8 运行时。");
            Console.Write("是否要安装 .NET 8 运行时？(y/n): ");
            string answer = Console.ReadLine()?.Trim().ToLowerInvariant();
            if (answer != "y" && answer != "yes")
            {
                Console.WriteLine("跳过安装。请确保已安装 .NET 8 运行时以编译和运行引擎项目。");
            }

            // 尝试在引擎根目录查找安装包
            string installerPath = FindDotNetInstaller(engineRoot);
            if (!string.IsNullOrEmpty(installerPath))
            {
                Console.WriteLine($"找到安装包: {installerPath}");
                Console.WriteLine("正在启动安装程序...");
                try
                {
                    Process.Start(installerPath);
                    Console.WriteLine("安装程序已启动，请按提示完成安装。");
                    Console.WriteLine("安装完成后，重新运行本程序以确认环境。");
                    // 这里不等待安装结束，避免阻塞
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"❌ 无法启动安装程序: {ex.Message}");
                    OpenDownloadPage();
                }
            }
            else
            {
                Console.WriteLine("在引擎根目录未找到 .NET 8 安装包。");
                OpenDownloadPage();
            }
        }

        /// <summary>
        /// 检测 .NET 8 运行时是否已安装
        /// </summary>
        private static bool IsDotNet8Installed()
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    Arguments = "--list-runtimes",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8
                };

                using var process = Process.Start(startInfo);
                if (process == null) return false;

                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit(3000);

                if (process.ExitCode != 0) return false;

                // 查找包含 "Microsoft.NETCore.App 8.0." 的行
                return output.Contains("Microsoft.NETCore.App " + DotNetMajorVersion);
            }
            catch
            {
                // dotnet 命令不存在或无法运行
                return false;
            }
        }

        /// <summary>
        /// 在指定目录中查找 .NET 8 运行时安装包（匹配 dotnet-runtime-8.*.exe）
        /// </summary>
        private static string FindDotNetInstaller(string directory)
        {
            try
            {
                var files = Directory.GetFiles(directory, "dotnet-runtime-8.*.exe", SearchOption.TopDirectoryOnly);
                if (files.Length > 0)
                    return files[0]; // 取第一个匹配项

                // 如果没找到，尝试更宽泛的匹配（比如 dotnet-runtime-*.exe）
                files = Directory.GetFiles(directory, "dotnet-runtime-*.exe", SearchOption.TopDirectoryOnly);
                foreach (var file in files)
                {
                    // 检查文件名是否包含 "8.0" 或 "8."，进一步过滤
                    string name = Path.GetFileName(file);
                    if (name.Contains("8.0") || name.Contains("8."))
                        return file;
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 打开浏览器跳转到 .NET 8 运行时下载页面
        /// </summary>
        private static void OpenDownloadPage()
        {
            string url = "https://dotnet.microsoft.com/en-us/download/dotnet/8.0";
            Console.WriteLine($"正在打开浏览器: {url}");
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ 无法打开浏览器: {ex.Message}");
                Console.WriteLine($"请手动访问 {url} 下载并安装 .NET 8 运行时。");
            }
        }
    }
}
