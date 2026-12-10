using StoneEngine.Core;

namespace StoneEngine.Audio
{
    /// <summary>
    /// 音频系统桥接初始化器。与 RenderManagerInitializer 同模式。
    /// 用户游戏在构造函数中注册：Services.AddService(typeof(IAudioSystemInitializer), new AudioSystemInitializer());
    /// EngineGame.InitializeComponents() 取出并调用 Initialize(this)。
    /// </summary>
    public class AudioSystemInitializer : IAudioSystemInitializer
    {
        /// <summary>
        /// 创建 <see cref="AudioSystem"/> 并接入引擎：初始化分类状态、绑定 <see cref="Audio"/> 静态门面、
        /// 注册到 Services、加入 Components（由引擎每帧驱动）。
        /// </summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="EngineGame"/>）。</param>
        public void Initialize(object game)
        {
            if (game is not EngineGame engineGame) throw new ArgumentException("game must be an EngineGame instance", nameof(game));

            // 创建音频系统
            var system = new AudioSystem(engineGame);

            // 初始化分类状态
            system.Initialize();

            // 绑定静态门面
            Audio.SetAudio(system);

            // 注册到 Services（服务定位器可查询）
            engineGame.Services.AddService(typeof(IAudioSystem), system);

            // 加入 Components（MonoGame base.Update 自动驱动每帧 Update）
            engineGame.Components.Add(system);
        }
    }
}
