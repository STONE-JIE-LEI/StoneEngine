using StoneEngine.Core;

namespace StoneEngine
{
    /// <summary>
    /// 输入管线桥接初始化器（与 RenderManagerInitializer / AudioSystemInitializer 同模式）。
    /// 用户游戏在构造函数中注册：
    /// <code>Services.AddService(typeof(IInputPipelineInitializer), new InputPipelineInitializer());</code>
    /// EngineGame.InitializeComponents() 取出并调用 Initialize(this)。
    /// </summary>
    public class InputPipelineInitializer : IInputPipelineInitializer
    {
        /// <summary>
        /// 创建 <see cref="InputPipeline"/> 并接入引擎：绑定 <c>EngineGame.InputPipeline</c>、
        /// 注册到 Services、加入 Components（由引擎每帧驱动）。
        /// </summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="EngineGame"/>）。</param>
        public void Initialize(object game)
        {
            if (game is not EngineGame engineGame)
                throw new System.ArgumentException("game must be an EngineGame instance", nameof(game));

            // InputPipeline 构造函数中已默认注册 DebugConsole / UI / GamePlayer 三层内置层
            // （并以 DebugConsoleInputLayer / UIInputLayer / GamePlayerInputLayer 公开属性暴露），
            // 这里不再重复 RegisterLayer，避免层名冲突。
            var pipeline = new InputPipeline(engineGame);

            // 绑定到 EngineGame 属性（方便直接访问）
            engineGame.InputPipeline = pipeline;

            // 注册到 Services（服务定位器可查询）
            engineGame.Services.AddService(typeof(IInputPipeline), pipeline);

            // 加入 Components（MonoGame base.Update 自动驱动每帧 Update）
            engineGame.Components.Add(pipeline);
        }
    }
}
