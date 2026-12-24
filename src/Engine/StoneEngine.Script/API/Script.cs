using System.Collections.Generic;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Nodes;

namespace StoneEngine.Script.API
{
    /// <summary>
    /// 全局脚本基类。游戏业务逻辑脚本派生此类，由 <c>ScriptManager</c> 统一加载与驱动。
    /// <para>
    /// 脚本访问引擎分两条路：<b>静态全局关键对象</b>用 <see cref="ScriptEnvironment.CurrentGame"/> /
    /// <see cref="ScriptEnvironment.ActiveScene"/>；<b>本实例上下文快照</b>用 <see cref="GameHost"/> /
    /// <see cref="CurrentScene"/>。全局日志 / 事件 / 重载通过 <see cref="ScriptEnvironment"/> 访问。
    /// </para>
    /// </summary>
    public abstract class Script
    {
        /// <summary>脚本运行时上下文（内部注入；脚本不可直接访问）。</summary>
        internal ScriptContext? _context;

        /// <summary>
        /// <b>本脚本激活时的宿主门面</b>（实例上下文快照；全局脚本与行为脚本一致可用）。
        /// <para>与 <see cref="ScriptEnvironment.CurrentGame"/> 的区别：本属性是激活期快照，
        /// 热重载 / 节点脱树后依然可读；静态门面返回的是当前运行态。</para>
        /// <para>★ 结束运行请调用 <see cref="IGameHost.RequestExit"/>（可被宿主拦截），
        /// <b>不要</b>绕过门面去关进程——编辑器视口预览与编辑器共用同一个进程。</para>
        /// </summary>
        public IGameHost? GameHost => _context?.GameHost;

        /// <summary>
        /// <b>本脚本激活时的所属场景</b>（实例上下文快照；节点脱树后仍可取）。
        /// <para>与 <see cref="ScriptEnvironment.ActiveScene"/> 的区别见 <see cref="GameHost"/>。</para>
        /// </summary>
        // 2026-12-23：全局脚本（Node==null）的 CurrentScene 永远跟随当前活跃场景；
        // 旧实现只有 context.Scene（全局脚本创建时恒为 null）⇒ GoL 的 EventCallback 里 CurrentScene.TimeScale 直接 NRE。
        // 行为脚本（Node!=null）仍优先返回激活期快照（脱树后仍可取），无快照时才回退活跃场景。
        public Scene? CurrentScene => _context == null
            ? null
            : (_context.Node == null
                ? (_context.Game?.Scenes?.Current ?? _context.Scene)
                : (_context.Scene ?? _context.Game?.Scenes?.Current));

        /// <summary>是否启用（禁用后 <see cref="OnUpdate"/> / <see cref="OnFixedUpdate"/> 不再被驱动）。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>脚本名称（默认取类型名）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>脚本被创建（首次加载或热重载后无携带状态）时调用。</summary>
        protected internal virtual void OnCreate() { }

        /// <summary>每帧调用。</summary>
        /// <param name="deltaTime">本帧耗时（秒）。</param>
        protected internal virtual void OnUpdate(float deltaTime) { }

        /// <summary>固定步长调用（约 60Hz）。</summary>
        /// <param name="deltaTime">固定步长（秒，恒为 <see cref="EngineGame.FixedTimeStep"/>）。</param>
        protected internal virtual void OnFixedUpdate(float deltaTime) { }

        /// <summary>活动场景切换时调用。</summary>
        protected internal virtual void OnSceneActivated() { }

        /// <summary>
        /// 热重载前调用：返回需要携带到新脚本实例的状态（键值对）。
        /// 注意：状态值应使用基元类型 / string / 集合（BCL 类型），
        /// 若放置脚本自定义类型会导致旧程序集无法被 GC 卸载。
        /// </summary>
        /// <returns>携带状态；不携带返回 null。</returns>
        protected internal virtual IDictionary<string, object?>? OnBeforeReload() => null;

        /// <summary>热重载后调用（携带旧实例返回的状态）。</summary>
        /// <param name="state">旧实例 <see cref="OnBeforeReload"/> 返回的状态；首次加载为 null。</param>
        protected internal virtual void OnAfterReload(IDictionary<string, object?>? state) { }

        /// <summary>脚本被销毁（热重载前 / 引擎退出 / 行为桥被移除）时调用。</summary>
        protected internal virtual void OnDestroy() { }

        /// <summary>
        /// 激活脚本：注入上下文并触发 OnCreate / OnAfterReload（内部由宿主调用）。
        /// <para>
        /// ★ 此处统一压入 <see cref="ScriptBoundaryGuard"/> 的脚本回调深度 —— 生命周期钩子
        /// （OnCreate / OnAfterReload）与帧回调（OnUpdate / OnFixedUpdate）一样是脚本代码，
        /// 在其中主动调用底层成员同样属越界。放在这里而非各调用点，是为了<b>不会漏</b>：
        /// 新增钩子调用点时深度已自动就位。
        /// </para>
        /// </summary>
        internal void Activate(ScriptContext ctx, IDictionary<string, object?>? state)
        {
            _context = ctx;
            ScriptBoundaryGuard.EnterScriptCall();
            try
            {
                if (state != null)
                {
                    OnAfterReload(state);
                }
                else
                {
                    OnCreate();
                }
            }
            finally
            {
                ScriptBoundaryGuard.ExitScriptCall();
            }
        }
    }
}
