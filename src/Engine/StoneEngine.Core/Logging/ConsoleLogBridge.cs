using System;
using System.IO;
using System.Text;

namespace StoneEngine.Core
{
    /// <summary>
    /// 把既有的 <c>Console.WriteLine / Console.Error.WriteLine / System.Diagnostics.Trace</c> 输出
    /// 重定向进 <see cref="DebugLog"/>（按行缓冲，收到换行才产出一条日志），同时转发给原始 writer
    /// 以保留 stdout/stderr（自检/CI 仍能看到）。用法：宿主启动早期调用一次
    /// <c>ConsoleLogBridge.Install()</c>（幂等）。
    /// </summary>
    public static class ConsoleLogBridge
    {
        private static bool _installed;

        /// <summary>安装捕获：SetOut/SetError 包裹 + Trace 监听。重复调用仅首次生效。</summary>
        public static void Install()
        {
            if (_installed) return;
            _installed = true;

            var originalOut = Console.Out;
            var originalError = Console.Error;
            Console.SetOut(new LogRedirectWriter(originalOut, LogLevel.Info));
            Console.SetError(new LogRedirectWriter(originalError, LogLevel.Error));
            System.Diagnostics.Trace.Listeners.Add(new TraceLogBridge());
        }

        /// <summary>
        /// 把写入内容按行送入 DebugLog 并转发原始 writer；跨线程写入用锁串行，避免行缓冲交错。
        /// </summary>
        private sealed class LogRedirectWriter : TextWriter
        {
            private readonly object _gate = new();
            private readonly TextWriter _inner;
            private readonly LogLevel _level;
            private readonly StringBuilder _line = new();

            public override Encoding Encoding => Encoding.UTF8;

            public LogRedirectWriter(TextWriter inner, LogLevel level)
            {
                _inner = inner ?? TextWriter.Null;
                _level = level;
            }

            public override void Write(string? value)
            {
                lock (_gate)
                {
                    // 原始输出先完整转发（含换行原样），不吞 stdout（自检依赖）
                    _inner.Write(value);

                    if (string.IsNullOrEmpty(value))
                    {
                        FlushLine();
                        return;
                    }
                    foreach (var ch in value)
                    {
                        if (ch == '\n')
                        {
                            FlushLine();
                        }
                        else if (ch != '\r') // \r\n 由 \n 触发一次，避免空行重复
                        {
                            _line.Append(ch);
                        }
                    }
                }
            }

            private void FlushLine()
            {
                if (_line.Length == 0) return;
                var text = _line.ToString();
                _line.Clear();
                DebugLog.Log(_level, text);
            }
        }

        /// <summary>捕获 System.Diagnostics.Trace/Debug.WriteLine 输出进日志缓冲（映射为 Info 级）。</summary>
        private sealed class TraceLogBridge : System.Diagnostics.TraceListener
        {
            public override void Write(string? message)
            {
                if (!string.IsNullOrEmpty(message)) DebugLog.Info(message);
            }

            public override void WriteLine(string? message)
            {
                if (!string.IsNullOrEmpty(message)) DebugLog.Info(message);
            }
        }
    }
}