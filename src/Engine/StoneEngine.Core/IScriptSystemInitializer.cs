namespace StoneEngine.Core
{
    /// <summary>
    /// 脚本系统接线契约。由 <c>StoneEngine.Script.ScriptManagerInitializer</c> 实现，
    /// Demo 通过 <c>Services.AddService(typeof(IScriptSystemInitializer), new ScriptManagerInitializer())</c>
    /// 注册，<c>EngineGame.InitializeComponents()</c> 在启动时消费并创建脚本管理器。
    /// 参数为 <see cref="object"/> 以保持在 Core 层不反向依赖宿主程序集（沿用 IRenderManagerInitializer 约定）。
    /// </summary>
    public interface IScriptSystemInitializer
    {
        /// <summary>创建脚本管理器并接入引擎生命周期。</summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="StoneEngine.EngineGame"/>）。</param>
        void Initialize(object game);
    }
}
