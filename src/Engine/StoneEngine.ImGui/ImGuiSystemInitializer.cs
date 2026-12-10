using StoneEngine.Core;

namespace StoneEngine.ImGui
{
    /// <summary>
    /// ImGui 子系统接线器。游戏/编辑器构造函数注册：
    /// <code>Services.AddService(typeof(IImGuiInitializer), new ImGuiSystemInitializer());</code>
    /// <c>EngineGame.InitializeComponents()</c> 启动期消费，创建 <see cref="ImGuiSystem"/>
    /// 并注册 <see cref="IImGuiSystem"/> 服务。
    /// </summary>
    public sealed class ImGuiSystemInitializer : IImGuiInitializer
    {
        /// <summary>创建 ImGui 系统并接入引擎：注册 IImGuiSystem 服务 + 挂入组件。</summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="EngineGame"/>）。</param>
        public void Initialize(object game)
        {
            var engine = (EngineGame)game;
            var system = new ImGuiSystem(engine);
            engine.Services.AddService(typeof(IImGuiSystem), system);
            engine.Components.Add(system);
        }
    }
}