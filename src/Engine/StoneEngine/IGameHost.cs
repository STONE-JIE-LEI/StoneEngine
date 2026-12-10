using Microsoft.Xna.Framework.Content;
using StoneEngine.Core;

namespace StoneEngine
{
    /// <summary>
    /// 游戏退出原因。<b>不是</b>"关进程"的意思——由宿主决定怎么处理：
    /// 编辑器视口预览 ⇒ 结束本次运行会话；独立 Player ⇒ 真正退出进程。
    /// </summary>
    public enum GameExitReason
    {
        /// <summary>玩家或脚本主动请求退出（最常见）。</summary>
        UserRequested = 0,

        /// <summary>一局游戏正常结束（通关 / 失败 / 回主菜单）。</summary>
        GameOver = 1,

        /// <summary>当前场景要求退出（切场景失败、关卡结束等）。</summary>
        SceneRequested = 2,

        /// <summary>不可恢复的运行期错误。</summary>
        Error = 3
    }

    /// <summary>
    /// <b>脚本与游戏逻辑可见的宿主门面</b>（取代此前直接暴露 <see cref="EngineGame"/> 的做法）。
    /// <para>
    /// 存在的理由：<c>EngineGame</c> 继承自 MonoGame 的 <c>Game</c>，其 <c>Exit()</c> 是
    /// <b>非虚方法</b>，语义是"关闭当前图形设备并结束进程"。编辑器视口预览复用同一个
    /// <c>EngineGame</c> 实例，脚本一旦调用 <c>GameHost.Exit()</c> 就会连编辑器一起关掉。
    /// </para>
    /// <para>
    /// 把脚本侧的类型收敛到本接口后：<see cref="RequestExit"/> 只表达"本次运行该结束了"，
    /// 由宿主决定是销毁运行会话还是退出进程；同时脚本也拿不到 <c>GraphicsDevice</c> 这类
    /// 越界成员（与 <c>EngineBottomAttribute</c> 的收口方向一致）。
    /// </para>
    /// <para><b>兼容性</b>：本接口刻意只暴露稳定能力。需要引擎内部对象的脚本请改用
    /// <c>ScriptBehaviour.BoundNode</c> / <c>CurrentScene</c> 等既有入口，不要绕过门面。</para>
    /// </summary>
    public interface IGameHost
    {
        /// <summary>场景管理器（切换 / 压栈 / 查询当前场景）。</summary>
        SceneManager Scenes { get; }

        /// <summary>内容管理器（按名加载已导入资源）。</summary>
        ContentManager Content { get; }

        /// <summary>渲染管理器（可能为 null：未注入渲染模块时）。</summary>
        IRenderManager? RenderManager { get; }

        /// <summary>输入管线（可能为 null：未注入输入模块时）。</summary>
        IInputPipeline? InputPipeline { get; }

        /// <summary>设计分辨率（视口适配基准）。</summary>
        Size2 VirtualResolution { get; }

        /// <summary>宿主当前是否处于运行态（<c>false</c> 表示正在关闭或已结束）。</summary>
        bool IsRunning { get; }

        /// <summary>按类型解析已注册的引擎服务；未注册返回 null。</summary>
        T? GetService<T>() where T : class;

        /// <summary>
        /// 请求结束当前运行。宿主可决定拦截（编辑器：销毁预览会话并回到编辑模式）
        /// 或放行（Player：退出进程）。<b>调用后不要假设进程仍在继续。</b>
        /// </summary>
        void RequestExit(GameExitReason reason = GameExitReason.UserRequested);
    }
}
