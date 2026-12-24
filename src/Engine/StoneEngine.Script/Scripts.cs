using StoneEngine.Nodes;
using System;
using System.Linq;

namespace StoneEngine.Script
{
    /// <summary>
    /// 脚本宿主侧静态门面（仿 <c>StoneEngine.Input</c> / <c>StoneEngine.Audio.Audio</c>）。
    /// 供引擎侧 / 游戏侧代码查询脚本状态、触发热重载或按类型名挂载行为脚本。
    /// 脚本自身的全局环境门面见 <see cref="API.ScriptEnvironment"/>。
    /// </summary>
    public static class Scripts
    {
        private static ScriptManager? _manager;

        /// <summary>由 <see cref="ScriptManagerInitializer"/> 在启动时注入管理器实例。</summary>
        internal static void Bind(ScriptManager manager) => _manager = manager;

        /// <summary>脚本系统是否已就绪。</summary>
        public static bool IsInitialized => _manager != null;

        /// <summary>
        /// 当前由 <c>ScriptHost</c> 实例化并驱动的全局脚本实例（<c>Script</c> 派生、非 ScriptBehaviour）。
        /// <para>全局脚本没有宿主节点，但它们是<b>真实存在的实例</b>，可作为 GUI 控件事件 / 动画事件的回调目标。
        /// 未初始化脚本系统时返回空列表。</para>
        /// </summary>
        public static IReadOnlyList<API.Script> GlobalScripts
            => _manager?.Host.Globals ?? (IReadOnlyList<API.Script>)Array.Empty<API.Script>();

        /// <summary>
        /// 当前已编译脚本程序集中的全部可用 <see cref="API.ScriptBehaviour"/> 派生类
        /// （非抽象；按类型全名引用）。检查器「脚本类」下拉数据源；未加载程序集时为空列表。
        /// </summary>
        public static IReadOnlyList<System.Type> BehaviourTypes
        {
            get
            {
                var host = _manager?.Host;
                var assembly = host?.Assembly;
                if (assembly == null) return Array.Empty<System.Type>();
                try
                {
                    return assembly.GetTypes()
                        .Where(t => !t.IsAbstract && typeof(API.ScriptBehaviour).IsAssignableFrom(t))
                        .OrderBy(t => t.FullName, StringComparer.Ordinal)
                        .ToList();
                }
                catch (System.Reflection.ReflectionTypeLoadException ex)
                {
                    // 程序集依赖解析失败时仍返回已加载的类型（避免向 UI 帧抛异常导致 ImGui Begin/End 失衡）
                    return (ex.Types ?? Array.Empty<System.Type>())
                        .Where(t => t != null && !t.IsAbstract && typeof(API.ScriptBehaviour).IsAssignableFrom(t))
                        .Select(t => t!)
                        .OrderBy(t => t.FullName, StringComparer.Ordinal)
                        .ToList();
                }
            }
        }

        /// <summary>
        /// 当前已编译脚本程序集中的全部可用全局脚本类（<see cref="API.Script"/> 派生、非 ScriptBehaviour、非抽象）。
        /// 这些类型由 ScriptHost 自动实例化；按类型全名排序，未加载程序集时为空列表。
        /// </summary>
        public static IReadOnlyList<System.Type> GlobalScriptTypes
        {
            get
            {
                var assembly = _manager?.Host.Assembly;
                if (assembly == null) return Array.Empty<System.Type>();
                static bool IsGlobal(System.Type? t) => t != null && t.IsClass && !t.IsAbstract
                    && typeof(API.Script).IsAssignableFrom(t)
                    && !typeof(API.ScriptBehaviour).IsAssignableFrom(t);
                try
                {
                    return assembly.GetTypes()
                        .Where(t => IsGlobal(t))
                        .OrderBy(t => t.FullName, StringComparer.Ordinal)
                        .ToList();
                }
                catch (System.Reflection.ReflectionTypeLoadException ex)
                {
                    return (ex.Types ?? Array.Empty<System.Type>())
                        .Where(IsGlobal)
                        .Select(t => t!)
                        .OrderBy(t => t.FullName, StringComparer.Ordinal)
                        .ToList();
                }
            }
        }

        /// <summary>触发热重载（编译失败时保留旧脚本运行）。</summary>
        public static void Reload() => _manager?.Reload();

        /// <summary>
        /// 把行为脚本按类型全名挂载到节点（类型须在当前已加载的脚本程序集中，且派生自
        /// <see cref="API.ScriptBehaviour"/>）。
        /// </summary>
        /// <param name="scriptTypeFullName">脚本类型全名（如 "GameDemoScripts.PlayerBehaviour"）。</param>
        /// <param name="node">目标节点。</param>
        /// <returns>挂载成功返回 true。</returns>
        public static bool AttachBehaviour(string scriptTypeFullName, Node node)
        {
            return _manager != null && _manager.Host.AttachBehaviour(scriptTypeFullName, node);
        }

        /// <summary>
        /// 按「节点 + 脚本类型全名」查询已挂载的行为脚本实例（未挂载返回 false）。
        /// 场景绑定后据此刻读 [ScriptField] 并回填字段值。
        /// </summary>
        public static bool TryGetBehaviour(string scriptTypeFullName, Node node, out API.ScriptBehaviour? instance)
        {
            instance = null;
            if (_manager == null) return false;
            instance = _manager.Host.FindBehaviour(node, scriptTypeFullName);
            return instance != null;
        }
    }
}
