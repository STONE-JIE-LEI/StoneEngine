namespace StoneEngine.Core
{
    /// <summary>
    /// 资源管理器接线契约。由 <c>StoneEngine.Resources.ResourceManagerInitializer</c> 实现，
    /// Demo 通过 <c>Services.AddService(typeof(IResourceManagerInitializer), new ResourceManagerInitializer())</c>
    /// 注册，<c>EngineGame.InitializeComponents()</c> 在启动时消费并创建管理器。
    /// 参数为 <see cref="object"/> 以保持在 Core 层不反向依赖宿主程序集（沿用 IRenderManagerInitializer 约定）。
    /// </summary>
    public interface IResourceManagerInitializer
    {
        void Initialize(object game);
    }
}
