using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using StoneEngine.Core;

namespace StoneEngine.Core
{
    /// <summary>一次被全局异常守卫捕获的异常快照（供日志/弹窗/诊断消费）。</summary>
    public sealed class GameExceptionInfo
    {
        public Exception Exception { get; }
        /// <summary>异常来自哪个阶段（例如 EngineGame.Update / EngineGame.Draw / ImGui.OnFrame）。</summary>
        public string Source { get; }
        /// <summary>可选补充上下文（例如 handler 序号/线程信息）。</summary>
        public string Context { get; }
        public DateTime Time { get; }
        public int Sequence { get; }
        public int ThreadId { get; }
        public string Summary => Exception.GetType().Name + ": " + Exception.Message;
        public string Details => Exception.ToString();
        internal GameExceptionInfo(Exception exception, string source, string context, DateTime time, int sequence, int threadId)
        {
            Exception = exception; Source = source; Context = context; Time = time; Sequence = sequence; ThreadId = threadId;
        }
        public override string ToString() => $"[{Source}] {Summary}";
    }

    /// <summary>
    /// 全局异常捕获与分发守卫（2026-12-22）。
    /// <para>目标：游戏/编辑器主循环（Update/Draw 生命周期与 ImGui 面板）里抛出的异常不再打穿 MonoGame 主循环终止进程；
    /// 统一记录到控制台 / DebugLog / 最近异常列表，并通知宿主（Editor 订阅后弹出错误/警告对话框并安全结束视口预览）。</para>
    /// <para>注意：真正未处理的非主线程异常（AppDomain.UnhandledException）仍可能终止进程，这里只做最后日志留证。</para>
    /// </summary>
    public static class GlobalExceptionGuard
    {
        private const int MaxRecent = 64;
        private static readonly object Sync = new();
        private static readonly List<GameExceptionInfo> Recent = new();
        private static int _sequence;
        private static int _handlersInstalled;
        private static string? _lastLogPath;

        /// <summary>捕获到异常后同步触发（在捕获线程上；订阅者必须自己保证线程安全，异常不得外抛）。</summary>
        public static event Action<GameExceptionInfo>? ExceptionCaptured;

        /// <summary>累计捕获次数（含重复异常）。</summary>
        public static int CapturedCount { get; private set; }

        /// <summary>最近捕获的异常（最旧→最新，最多 64 条；返回副本）。</summary>
        public static IReadOnlyList<GameExceptionInfo> RecentExceptions
        {
            get { lock (Sync) { return Recent.ToArray(); } }
        }

        /// <summary>最近一次异常落盘日志路径（%TEMP%/StoneEngine/last-exception.log；失败时为 null）。</summary>
        public static string? LastLogPath => _lastLogPath;

        /// <summary>清空最近异常列表（测试用；不清 CapturedCount）。</summary>
        public static void ClearRecent() { lock (Sync) { Recent.Clear(); } }

        /// <summary>安装 AppDomain / TaskScheduler 级最后兜底处理器（幂等）。</summary>
        public static void InstallGlobalHandlers()
        {
            if (Interlocked.Exchange(ref _handlersInstalled, 1) != 0) return;
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                Exception ex = e.ExceptionObject as Exception ?? new Exception("未知的非托管/未处理异常：" + e.ExceptionObject);
                Capture(ex, "AppDomain.UnhandledException", "IsTerminating=" + e.IsTerminating);
            };
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                e.SetObserved();
                Capture(e.Exception, "TaskScheduler.UnobservedTaskException", "后台 Task 异常（已 SetObserved，不终止进程）");
            };
        }

        /// <summary>
        /// 捕获异常：规范化（解包 TargetInvocation/Aggregate）→ 记录（DebugLog + Console.Error + 临时日志）→ 通知订阅者。
        /// 本方法自身绝不向外抛异常；返回规范化后的异常快照（极端失败时返回 null）。
        /// </summary>
        public static GameExceptionInfo? Capture(Exception exception, string source, string? context = null)
        {
            try
            {
                if (exception == null) return null;
                exception = Normalize(exception);
                var info = new GameExceptionInfo(exception, string.IsNullOrWhiteSpace(source) ? "Unknown" : source!,
                    context ?? string.Empty, DateTime.Now, Interlocked.Increment(ref _sequence), Environment.CurrentManagedThreadId);
                lock (Sync)
                {
                    Recent.Add(info);
                    if (Recent.Count > MaxRecent) Recent.RemoveRange(0, Recent.Count - MaxRecent);
                    CapturedCount++;
                }
                string tag = $"[全局异常] #{info.Sequence} {info.Source}" + (info.Context.Length > 0 ? " (" + info.Context + ")" : string.Empty);
                try { DebugLog.Error(tag + " → " + info.Exception.GetType().FullName + ": " + info.Exception.Message, info.Exception); } catch { }
                try { Console.Error.WriteLine(tag + " 线程=" + info.ThreadId); Console.Error.WriteLine(info.Exception.ToString()); } catch { }
                try { AppendLogFile(info); } catch { }
                Notify(info);
                return info;
            }
            catch (Exception guardError)
            {
                try { Console.Error.WriteLine("[全局异常] 异常守卫自身失败（已忽略）：" + guardError); } catch { }
                return null;
            }
        }

        private static void Notify(GameExceptionInfo info)
        {
            Action<GameExceptionInfo>? handlers = ExceptionCaptured;
            if (handlers == null) return;
            Delegate[] list = handlers.GetInvocationList();
            for (int i = 0; i < list.Length; i++)
            {
                try { ((Action<GameExceptionInfo>)list[i])(info); }
                catch (Exception handlerError)
                {
                    // 订阅者（弹窗/恢复逻辑）自己出错不得再次打穿/递归。
                    try { Console.Error.WriteLine("[全局异常] 订阅者处理异常失败（已忽略）：" + handlerError); } catch { }
                }
            }
        }

        private static Exception Normalize(Exception ex)
        {
            while (true)
            {
                if (ex is System.Reflection.TargetInvocationException tie && tie.InnerException != null) { ex = tie.InnerException; continue; }
                if (ex is AggregateException agg && agg.InnerExceptions.Count == 1) { ex = agg.InnerExceptions[0]; continue; }
                return ex;
            }
        }

        private static void AppendLogFile(GameExceptionInfo info)
        {
            string dir = Path.Combine(Path.GetTempPath(), "StoneEngine");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "last-exception.log");
            FileInfo fi = new FileInfo(path);
            if (fi.Exists && fi.Length > 256 * 1024) fi.Delete();
            File.AppendAllText(path,
                "============================================================\n" +
                "[" + info.Time.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] " + info.Source +
                (info.Context.Length > 0 ? " (" + info.Context + ")" : "") + " 线程=" + info.ThreadId + "\n" +
                info.Exception + "\n");
            _lastLogPath = path;
        }
    }
}
