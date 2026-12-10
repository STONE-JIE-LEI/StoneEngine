namespace StoneEngine.Core
{
    /// <summary>
    /// 存档处理阶段。
    /// </summary>
    public enum SavePhase
    {
        /// <summary>采集/写入阶段：把运行时状态写入存档（主线程）。</summary>
        Capturing,

        /// <summary>
        /// 应用阶段（Phase A）：把存档中<b>自包含</b>的字段回填到运行时对象（主线程）。
        /// 此时全部实体已建好/覆盖完毕，但尚未执行延迟回填。
        /// </summary>
        Applying,

        /// <summary>
        /// 回填阶段（Phase B）：在 Phase A 结束后执行跨对象引用解析。
        /// 参与者若需要"所有实体都就绪"才能完成，应在 <see cref="SaveContext.DeferBackpatch"/> 登记动作。
        /// </summary>
        Backpatching
    }
}
