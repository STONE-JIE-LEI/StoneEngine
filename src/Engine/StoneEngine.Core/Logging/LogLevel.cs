namespace StoneEngine.Core
{
    /// <summary>日志级别（控制台面板按级别着色与过滤）。</summary>
    public enum LogLevel
    {
        /// <summary>调试级（高频细节，面板默认可关闭）。</summary>
        Debug,
        /// <summary>普通信息。</summary>
        Info,
        /// <summary>警告（面板黄色）。</summary>
        Warning,
        /// <summary>错误（面板红色）。</summary>
        Error,
    }
}