namespace StoneEngine.Core
{
    /// <summary>
    /// 粒子总系统初始化器桥接接口：宿主注册后由 <c>EngineGame.InitializeComponents</c> 消费，
    /// 创建并挂载全局 <c>ParticleWorld</c> 组件。
    /// </summary>
    public interface IParticleSystemInitializer
    {
        /// <summary>创建全局粒子系统组件并挂到引擎。</summary>
        /// <param name="game">宿主游戏实例（必须是 <c>EngineGame</c>）。</param>
        void Initialize(object game);
    }
}
