using System;
using System.Linq;
using StoneEngine.Core;

namespace StoneEngine.Script
{
    /// <summary>
    /// 脚本诊断输出工具：统一 <c>[Script]</c> 前缀、错误格式化与控制台输出。
    /// </summary>
    public static class ScriptDiagnosticsCollector
    {
        /// <summary>
        /// 初始化底层越界的日志通道：把 <see cref="ScriptBoundaryGuard"/> 的观测记录接到既有日志出口。
        /// 由 <c>ScriptManagerInitializer</c> 调用一次。
        /// <para>★ 用 ASCII 标记（SE-BOUNDARY）便于在 GBK 日志里用 grep 定位 —— 本项目 UI/日志
        /// 字体图集与编码对非 ASCII 符号不友好。</para>
        /// </summary>
        public static void BindBoundaryGuard()
        {
            ScriptBoundaryGuard.Violated -= OnBoundaryViolated;
            ScriptBoundaryGuard.Violated += OnBoundaryViolated;
        }

        private static void OnBoundaryViolated(ScriptViolation v)
        {
            // 去重节流：同一成员短时间内只报一次，避免每帧刷屏淹没控制台。
            string key = v.Member;
            long now = Environment.TickCount64;
            if (_lastViolation.TryGetValue(key, out var last) && now - last < ViolationThrottleMs)
                return;
            _lastViolation[key] = now;

            Warn($"[SE-BOUNDARY] 底层越界（观测层，不阻断）：{v.Member}"
               + $" 类别={v.Category} 原因={v.Reason}");
        }

        /// <summary>同一成员的重复越界上报节流窗口（毫秒）。</summary>
        private const long ViolationThrottleMs = 5000;

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> _lastViolation
            = new(System.StringComparer.Ordinal);

        /// <summary>输出一条信息级诊断。</summary>
        public static void Info(string message) => Console.WriteLine($"[Script] {message}");

        /// <summary>输出一条警告级诊断。</summary>
        public static void Warn(string message) => Console.WriteLine($"[Script] ⚠ {message}");

        /// <summary>输出一条错误级诊断。</summary>
        public static void Error(string message) => Console.Error.WriteLine($"[Script] ✗ {message}");

        /// <summary>输出脚本异常（含脚本类型名与堆栈首行）。</summary>
        public static void Error(string scriptName, Exception ex) =>
            Error($"{scriptName} 异常：{ex.GetType().Name} {ex.Message}");

        /// <summary>把错误集合格式化为多行文本（首行总览 + 每错误一行）。</summary>
        public static string FormatErrors(System.Collections.Generic.IReadOnlyList<ScriptCompileError> errors)
        {
            if (errors == null || errors.Count == 0) return "（无错误）";
            var lines = errors.Select(e =>
                $"  [{e.ErrorCode}] {e.File}({e.Line},{e.Column})：{e.Message}");
            return $"{errors.Count} 个错误：\n" + string.Join("\n", lines);
        }
    }
}
