using System;
using StoneEngine;
using StoneEngine.Nodes;

namespace StoneEngine.Script.API
{
    public static class ScriptEnvironment
    {
        private static ScriptManager? _manager;

        private static ScriptCycle? _cycle;

        /// <summary>绑定当前周期共享能力（内部由宿主在应用重载时调用）。</summary>
        internal static void BindCycle(ScriptCycle cycle) => _cycle = cycle;

        /// <summary>清除周期绑定（内部由宿主在关闭时调用）。</summary>
        internal static void ClearCycle() => _cycle = null;

        /// <summary>绑定脚本管理器（内部由 Initializer 调用）。</summary>
        internal static void BindManager(ScriptManager manager) => _manager = manager;

        /// <summary>日志门面。</summary>
        public static ScriptLog Log => _cycle?.Log ?? throw NotReady();

        /// <summary>脚本事件分发器（本周期有效；热重载时自动弃置）。</summary>
        public static ScriptEventDispatcher Events => _cycle?.Events ?? throw NotReady();

        /// <summary>触发热重载（编译失败时保留旧脚本运行）。</summary>
        public static void Reload() => _manager?.Reload();

        /// <summary>脚本系统是否已就绪（<see cref="CurrentGame"/> / <see cref="ActiveScene"/> 可访问）。</summary>
        public static bool IsReady => _manager != null;

        /// <summary><b>当前宿主门面</b>（全局唯一引擎实例的门面视图）。</summary>
        /// <exception cref="InvalidOperationException">脚本系统尚未初始化。</exception>
        public static IGameHost CurrentGame => _manager?.Engine ?? throw NotReady();

        /// <summary><b>当前活跃场景</b>（等价于 <c>EngineGame.Scenes.Current</c>）。</summary>
        /// <exception cref="InvalidOperationException">脚本系统尚未初始化。</exception>
        public static Scene ActiveScene => _manager?.Engine.Scenes.Current ?? throw NotReady();

        private static InvalidOperationException NotReady() =>
            new InvalidOperationException(
                "[ScriptGlobals] 脚本全局对象尚未就绪：ScriptManager 未初始化（引擎启动后再访问）。");
    }
}
