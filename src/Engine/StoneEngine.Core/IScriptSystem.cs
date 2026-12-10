using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 脚本系统契约。由 <c>StoneEngine.Script.ScriptManager</c> 实现（宿主侧 GameComponent），
    /// 供引擎侧 / 游戏侧代码查询脚本状态、触发热重载或订阅重载结果。
    /// 签名只使用基元类型 / string / DTO，保持 Core 零依赖。
    /// </summary>
    public interface IScriptSystem : IGameService
    {
        /// <summary>脚本系统是否已初始化并处于运行状态。</summary>
        bool IsRunning { get; }

        /// <summary>当前是否正在编译（后台编译期间为 true）。</summary>
        bool IsCompiling { get; }

        /// <summary>最近一次重载是否成功。</summary>
        bool LastReloadSucceeded { get; }

        /// <summary>最近一次重载 / 编译的错误集合（成功为空）。</summary>
        ScriptCompileError[] LastErrors { get; }

        /// <summary>
        /// 底层边界守卫累计观测到的越界记录（脚本主动触发了底层调用级成员）。
        /// <para><b>观测层语义，不阻断</b>：编译期扫描才是硬门禁；此项供编辑器面板展示与诊断。</para>
        /// </summary>
        ScriptViolation[] Violations { get; }

        /// <summary>手动触发热重载（从脚本目录重新编译并加载；失败时保留旧脚本运行）。</summary>
        void Reload();

        /// <summary>
        /// 宿主侧延迟调度：<paramref name="seconds"/> 秒后调用 <paramref name="action"/>
        /// （与脚本 <c>ScriptBehaviour.After</c> 同一条队列，由脚本系统在帧末统一驱动）。
        /// </summary>
        void ScheduleDelayed(float seconds, Action action);

        /// <summary>
        /// 清空延迟调度队列。<b>运行会话结束时宿主必须调用</b>：会话里排的回调会捕获
        /// 即将销毁的场景/节点，残留到下一次播放就是幽灵行为。
        /// </summary>
        void ClearDelayedCallbacks();

        /// <summary>当前待执行的延迟回调数量（诊断 / 会话边界自检用）。</summary>
        int PendingDelayedCount { get; }

        /// <summary>启用 / 禁用脚本执行（禁用后脚本的 OnUpdate 不再被驱动，但已挂载的行为桥仍在节点上）。</summary>
        /// <param name="enabled">是否启用。</param>
        void SetScriptsEnabled(bool enabled);

        /// <summary>一次重载流程开始时触发（编译阶段）。</summary>
        event Action ReloadStarted;

        /// <summary>一次重载流程结束时触发，携带结果（成功或失败）。</summary>
        event Action<ScriptReloadResult> Reloaded;
    }
}
