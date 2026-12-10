using StoneEngine;
using StoneEngine.Nodes;
using StoneEngine.Script.API;

namespace StoneEngine.Script
{
    /// <summary>
    /// 脚本实例上下文（内部）：每个脚本实例一个，持有周期共享能力（<see cref="Cycle"/>）与
    /// 实例特有的绑定节点（<see cref="Node"/>）。由 <see cref="ScriptHost"/> 在激活脚本时注入。
    /// <para>★ 2026-10-10：<see cref="Node"/> 由 <c>ScriptNode</c>（歧义包装）改为<b>引擎真实
    /// <see cref="StoneEngine.Nodes.Node"/></b>。脚本已具备全量直连能力，包装层只会造成
    /// "两个 Node 语义"歧义，且每次取回都是新包装实例（按引用比较必然失败）。</para>
    /// </summary>
    internal sealed class ScriptContext
    {
        /// <summary>宿主游戏实例（引擎内部使用；脚本侧请用 <see cref="GameHost"/> 门面）。</summary>
        public EngineGame Game = null!;

        /// <summary>
        /// 脚本可见的<b>宿主门面</b>。退出语义经 <see cref="IGameHost.RequestExit"/> 表达，
        /// 由宿主决定"结束预览会话"还是"退出进程"（见 <see cref="IGameHost"/> 注释）。
        /// </summary>
        public IGameHost GameHost = null!;

        /// <summary>脚本宿主（驱动脚本实例、持有周期程序集）。</summary>
        public ScriptHost Host = null!;

        /// <summary>当前脚本绑定的引擎节点（全局脚本为 null）。</summary>
        public Node? Node;

        /// <summary>
        /// 激活时的所属场景<b>快照</b>。
        /// <para>节点销毁是"先摘出父树、再 Dispose 组件"，此时 <see cref="Node.OwnerScene"/>（递归属性）
        /// 已经变 null —— <c>OnDestroy</c> 里若要访问场景（注销事件等）就得靠这份快照。</para>
        /// </summary>
        public Scene? Scene;

        /// <summary>周期共享能力（事件 / 输入 / 音频 / 时间 / 场景 / 日志 / 游戏门面）。</summary>
        public ScriptCycle Cycle = null!;
    }
}
