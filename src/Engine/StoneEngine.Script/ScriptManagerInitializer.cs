using StoneEngine;
using StoneEngine.Core;

namespace StoneEngine.Script
{
    /// <summary>
    /// 脚本管理器接线器。Demo 通过
    /// <c>Services.AddService(typeof(IScriptSystemInitializer), new ScriptManagerInitializer())</c>
    /// 注册，<c>EngineGame.InitializeComponents()</c> 在启动时消费并创建脚本管理器。
    /// </summary>
    public sealed class ScriptManagerInitializer : IScriptSystemInitializer
    {
        /// <summary>
        /// 创建 <see cref="ScriptManager"/> 并接入引擎：注册 IScriptSystem 服务、
        /// 初始化（触发首次后台编译）、挂载为 GameComponent 并启动文件监视。
        /// </summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="EngineGame"/>）。</param>
        public void Initialize(object game)
        {
            var engine = (EngineGame)game;
            var manager = new ScriptManager(engine);
            // 直接注册接口服务（GameServiceLocator.Register 对接口类型注册存在缺陷，故用 MonoGame 原生 AddService）
            engine.Services.AddService(typeof(IScriptSystem), manager);
            // 绑定宿主侧静态门面（Scripts.Reload / AttachBehaviour 与脚本侧 ScriptEnvironment.Reload 使用）
            Scripts.Bind(manager);
            // 命名清晰的全局关键对象门面（当前游戏 / 活跃场景）；SE 仅保留 Log / Events / Reload
            API.ScriptEnvironment.BindManager(manager);
            // 底层越界观测记录接到既有 [Script] 日志出口（守卫在 Core，日志在 Script，故在此接线）
            ScriptDiagnosticsCollector.BindBoundaryGuard();
            manager.Initialize();   // 触发首次后台编译（不阻塞启动）
            manager.Attach(engine); // 挂载 GameComponent + 文件监视
        }
    }
}
