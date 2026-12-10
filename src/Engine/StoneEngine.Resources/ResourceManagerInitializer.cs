using StoneEngine;
using StoneEngine.Core;

namespace StoneEngine.Resources
{
    /// <summary>
    /// 资源管理器接线器。Demo 通过
    /// <c>Services.AddService(typeof(IResourceManagerInitializer), new ResourceManagerInitializer())</c>
    /// 注册，<c>EngineGame.InitializeComponents()</c> 在启动时消费并创建管理器。
    /// </summary>
    public sealed class ResourceManagerInitializer : IResourceManagerInitializer
    {
        /// <summary>
        /// 创建 <see cref="ResourceManager"/> 并接入引擎：注入运行期游戏实例（此时
        /// <c>EngineGame.Instance</c> 尚未赋值，必须显式传入）、注册 IResourceManager 服务、
        /// 初始化内置加载器与可选清单、挂载主线程预载泵。
        /// </summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="EngineGame"/>）。</param>
        public void Initialize(object game)
        {
            var engine = (EngineGame)game;
            var manager = new ResourceManager();
            // 先注入运行期游戏实例（Initialize 阶段 EngineGame.Instance 尚未赋值，必须显式传入）
            manager.SetGame(engine);
            // 直接注册接口服务（GameServiceLocator.Register 对接口类型注册存在缺陷，故用 MonoGame 原生 AddService）
            engine.Services.AddService(typeof(IResourceManager), manager);
            manager.Initialize();   // IInitializable：注册内置加载器 + 可选清单
            manager.Attach(engine);   // 注册主线程预载泵
        }
    }
}
