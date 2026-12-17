using System;
using System.IO;
using System.Text;

namespace StoneEngine.Player
{
    /// <summary>
    /// 独立运行宿主的最小日志：写到输出目录 <c>player.log</c>，同时镜像到 Console/Debug。
    /// <para>
    /// WinExe 没有可见控制台，若只写 Console 用户排障时看不到任何东西；文件日志是启动失败、
    /// 场景装配告警、校验结果的唯一稳定出口。日志失败不抛异常。
    /// </para>
    /// </summary>
    internal static class PlayerLog
    {
        private static readonly object Gate = new();
        private static string _path = Path.Combine(AppContext.BaseDirectory, "player.log");

        /// <summary>
        /// 日志文件的进程级约定：Player 把最终日志路径写入该环境变量，
        /// 可选模块（如 GUI 的窗口缩放自检）需要绕过 Ticking 的 DebugLog 泵出时机直接落盘时读取它。
        /// </summary>
        public const string LogPathEnvironmentVariable = "STONE_PLAYER_LOG";

        /// <summary>把日志文件切到指定目录（通常是 game.json 所在目录）。</summary>
        public static void Initialize(string directory)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(directory))
                    _path = Path.Combine(directory, "player.log");
                Environment.SetEnvironmentVariable(LogPathEnvironmentVariable, _path);
            }
            catch { /* 路径非法时保留默认 */ }
        }

        public static void Info(string message) => Write("INFO", message, null);
        public static void Warn(string message) => Write("WARN", message, null);
        public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

        public static void WriteValidation(Runtime.GameProjectValidationResult result)
        {
            Write(result.Ok ? "INFO" : "ERROR", result.Summary(), null);
            foreach (string e in result.Errors) Write("ERROR", "  " + e, null);
            foreach (string w in result.Warnings) Write("WARN", "  " + w, null);
        }

        private static void Write(string level, string message, Exception? ex)
        {
            string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}";
            try { Console.WriteLine(line); } catch { }
            System.Diagnostics.Debug.WriteLine(line);
            try
            {
                lock (Gate)
                {
                    string? dir = Path.GetDirectoryName(_path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.AppendAllText(_path, line + Environment.NewLine, new UTF8Encoding(false));
                    if (ex != null)
                        File.AppendAllText(_path, ex + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch { /* 日志失败不影响游戏 */ }
        }
    }
}
