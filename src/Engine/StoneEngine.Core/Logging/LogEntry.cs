using System;

namespace StoneEngine.Core
{
    /// <summary>一条日志记录（<see cref="DebugLog"/> 环形缓冲的元素，面板快照读取）。</summary>
    public sealed record LogEntry(int Sequence, LogLevel Level, string Message, DateTime NowTime, string? Source = null);
}