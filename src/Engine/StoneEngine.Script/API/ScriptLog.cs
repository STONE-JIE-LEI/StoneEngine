namespace StoneEngine.Script.API
{
    /// <summary>
    /// 脚本日志门面：输出到控制台（统一 [Script] 前缀）。
    /// </summary>
    public sealed class ScriptLog
    {
        /// <summary>信息级日志。</summary>
        public void Info(string message) => ScriptDiagnosticsCollector.Info(message);

        /// <summary>警告级日志。</summary>
        public void Warn(string message) => ScriptDiagnosticsCollector.Warn(message);

        /// <summary>错误级日志。</summary>
        public void Error(string message) => ScriptDiagnosticsCollector.Error(message);
    }
}
