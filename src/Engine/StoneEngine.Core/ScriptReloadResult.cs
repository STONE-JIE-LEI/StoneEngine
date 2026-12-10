namespace StoneEngine.Core
{
    /// <summary>
    /// 脚本重载结果（DTO，纯数据，跨程序集传递）。重载成功或失败均产生一份结果。
    /// </summary>
    public sealed class ScriptReloadResult
    {
        /// <summary>本次重载是否成功（编译 + 沙箱校验 + 加载均通过）。</summary>
        public bool Success { get; set; }

        /// <summary>加载的全局脚本实例数。</summary>
        public int ScriptCount { get; set; }

        /// <summary>加载的行为脚本类型数（ScriptBehaviour 子类数量）。</summary>
        public int BehaviourTypeCount { get; set; }

        /// <summary>本次重载总耗时（毫秒，含后台编译与主线程应用）。</summary>
        public double ElapsedMs { get; set; }

        /// <summary>失败时的错误集合（成功时为空）。</summary>
        public ScriptCompileError[] Errors { get; set; } = System.Array.Empty<ScriptCompileError>();
    }
}
