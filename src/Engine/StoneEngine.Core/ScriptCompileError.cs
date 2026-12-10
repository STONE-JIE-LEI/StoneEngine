namespace StoneEngine.Core
{
    /// <summary>
    /// 脚本编译 / 沙箱校验错误信息（DTO，纯数据，跨程序集传递）。
    /// </summary>
    public sealed class ScriptCompileError
    {
        /// <summary>出错文件路径（语法/编译错误时非空；配置类错误可为空）。</summary>
        public string File { get; set; } = string.Empty;

        /// <summary>出错行号（从 1 开始；无行号信息时为 0）。</summary>
        public int Line { get; set; }

        /// <summary>出错列号（从 1 开始；无列号信息时为 0）。</summary>
        public int Column { get; set; }

        /// <summary>诊断编号：CSxxxx 为 Roslyn 编译错误，SE1xxx 为危险 API 沙箱违规，SE3xxx 为语法级沙箱违规。</summary>
        public string ErrorCode { get; set; } = string.Empty;

        /// <summary>人类可读的错误描述（中文）。</summary>
        public string Message { get; set; } = string.Empty;

        /// <summary>是否属于沙箱违规（危险 API / 语法黑名单命中）。</summary>
        public bool IsSandboxViolation { get; set; }
    }
}
