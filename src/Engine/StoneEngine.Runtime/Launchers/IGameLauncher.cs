namespace StoneEngine.Runtime.Launchers
{
    /// <summary>
    /// 游戏启动器契约。抽象"如何创建并运行引擎游戏实例"，便于 <see cref="RuntimeHost"/> 以统一方式接入不同的启动策略
    /// （托管 / 自治 / 自定义）。
    /// </summary>
    public interface IGameLauncher
    {
        /// <summary>创建并启动引擎游戏。该调用通常阻塞直至游戏退出。</summary>
        void Launch();
    }
}
