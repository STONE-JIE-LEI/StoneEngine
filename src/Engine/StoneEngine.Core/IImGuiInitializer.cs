namespace StoneEngine.Core
{
    /// <summary>
    /// ImGui 子系统接线契约。实现放 <c>StoneEngine.ImGui</c>（<c>ImGuiSystemInitializer</c>），
    /// 由编辑器/游戏在构造函数 <c>Services.AddService(typeof(IImGuiInitializer), ...)</c> 注册，
    /// <c>EngineGame.InitializeComponents()</c> 在启动期消费并创建 ImGui 系统。
    /// 参数为 <see cref="object"/> 以保持 Core 层不反向依赖宿主。未注册则静默禁用。
    /// </summary>
    public interface IImGuiInitializer
    {
        /// <summary>创建并接入 ImGui 系统（实际参数为 <c>EngineGame</c>）。</summary>
        void Initialize(object game);
    }
}