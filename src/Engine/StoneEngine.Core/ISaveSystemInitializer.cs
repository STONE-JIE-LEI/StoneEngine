namespace StoneEngine.Core
{
    /// <summary>
    /// 存档系统桥接初始化器。实现位于 <c>StoneEngine.Save</c>，由游戏在构造函数中注册到
    /// <c>Services</c>（与 <c>IRenderManagerInitializer</c> 等子系统同构）。
    /// 参数为 <see cref="object"/> 以保持 Core 层不反向依赖宿主。
    /// </summary>
    public interface ISaveSystemInitializer
    {
        /// <summary>创建并接入存档系统。</summary>
        /// <param name="game">宿主游戏实例（实际为 <c>EngineGame</c>）。</param>
        void Initialize(object game);
    }
}
