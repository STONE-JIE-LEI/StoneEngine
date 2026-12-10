using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 引擎级调试日志门面：任何程序集均可调用 <c>DebugLog.Info/Warn/Error/Debug</c> 输出日志。
    /// 采用有界环形缓冲（容量 <see cref="BufferCapacity"/>，超出淘汰最旧条目），编辑器控制台面板
    /// 每帧通过 <see cref="GetAll"/> 快照渲染；<see cref="ConsoleLogBridge"/> 另把既有的
    /// <c>Console.WriteLine / Console.Error / Trace.WriteLine</c> 输出汇入本缓冲。
    /// 线程安全由轻量锁保证（日志量级远小于锁开销）；日志写入绝不触碰 ImGui（渲染线程外安全）。
    /// </summary>
    public static class DebugLog
    {
        /// <summary>环形缓冲容量（超出后淘汰最旧条目，避免界面卡顿）。</summary>
        public const int BufferCapacity = 2048;

        private static readonly object Gate = new();
        private static readonly LogEntry[] Buffer = new LogEntry[BufferCapacity];
        private static int _head;     // 下一个写入位置
        private static int _count;    // 有效条目数（<= 容量）
        private static int _sequence; // 单调自增序号（面板据此判定“新增”）

        /// <summary>最新已写入序号（从未写入为 0）。</summary>
        public static int LatestSequence
        {
            get { lock (Gate) { return _sequence; } }
        }

        public static void Debug(string message) => Log(LogLevel.Debug, message);
        public static void Info(string message) => Log(LogLevel.Info, message);
        public static void Info(string message, Exception? exception) => Write(LogLevel.Info, message, exception);
        public static void Warn(string message) => Log(LogLevel.Warning, message);
        public static void Error(string message) => Log(LogLevel.Error, message);
        public static void Error(string message, Exception? exception) => Write(LogLevel.Error, message, exception);

        /// <summary>写入一条日志（捕获层/上层门面共用）。空消息忽略。</summary>
        public static void Log(LogLevel level, string message) => Write(level, message, null);

        private static void Write(LogLevel level, string message, Exception? exception)
        {
            string text = exception == null ? message : $"{message}：{exception}";
            if (string.IsNullOrEmpty(text)) return;
            var entry = new LogEntry(0, level, text, DateTime.Now);
            lock (Gate)
            {
                entry = entry with { Sequence = _sequence + 1 };
                Buffer[_head] = entry;
                _head = (_head + 1) % BufferCapacity;
                if (_count < BufferCapacity) _count++;
                _sequence = entry.Sequence;
            }
        }

        /// <summary>返回缓冲内全部条目的有序快照（最旧→最新；拷贝副本，遍历安全）。</summary>
        public static LogEntry[] GetAll()
        {
            lock (Gate)
            {
                if (_count == 0) return Array.Empty<LogEntry>();
                var result = new LogEntry[_count];
                int start = (_head - _count + BufferCapacity) % BufferCapacity;
                for (int i = 0; i < _count; i++)
                    result[i] = Buffer[(start + i) % BufferCapacity];
                return result;
            }
        }

        /// <summary>清空缓冲（序号一并归零）。</summary>
        public static void Clear()
        {
            lock (Gate)
            {
                Array.Clear(Buffer, 0, BufferCapacity);
                _head = 0;
                _count = 0;
                _sequence = 0;
            }
        }
    }
}