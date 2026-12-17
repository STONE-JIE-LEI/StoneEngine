using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.AI;
using StoneEngine.Audio;
using StoneEngine.Core;
using StoneEngine.Particles;
using StoneEngine.Physics;
using StoneEngine.Rendering;
using StoneEngine.Resources;
using StoneEngine.Save;
using StoneEngine.Script;
using StoneEngine.Tilemap;
using StoneEngine.Triggers;

namespace GameDemo
{
    public sealed class Demo : EngineGame
    {
        PhysicsController _physicsController;
        TriggerSystem _triggerSystem;

        public PhysicsController PhysicsWorld { get { return _physicsController; } }
        public TriggerSystem TriggerWorld { get { return _triggerSystem; } }

        public Demo() : base() => RegisterServices();

        /// <summary>带启动配置的构造：在“启动游戏前”传入虚拟分辨率、窗口大小等参数（见 <see cref="EngineStartConfig"/>）。</summary>
        public Demo(GameStartConfig cfg) : base(cfg) => RegisterServices();

        private void RegisterServices()
        {
            //自动注册渲染管线
            Services.AddService(typeof(IRenderManagerInitializer), new RenderManagerInitializer());
            //自动注册相机
            Services.AddService(typeof(ICameraFactory), new Camera2DFactory());
            // 启用音频系统：不注册则 Audio.System 为 null，所有音效静默
            Services.AddService(typeof(IAudioSystemInitializer), new AudioSystemInitializer());
            // 启用输入管线：提供分层输入消费（DebugConsole → UI → GamePlayer）
            Services.AddService(typeof(IInputPipelineInitializer), new InputPipelineInitializer());
            // 启用资源管理器：统一类型化缓存 + 引用计数 + 异步预载（需先注册 Initializer）
            Services.AddService(typeof(IResourceManagerInitializer), new ResourceManagerInitializer());
            // 启用脚本系统：运行时 C# 脚本编译（Roslyn）+ 热重载（F5 / Scripts 目录文件保存自动触发）+ 门面 API 沙箱
            Services.AddService(typeof(IScriptSystemInitializer), new ScriptManagerInitializer());
            // 启用物理系统：不注册则 RigidBody2D 组件不执行模拟（等价于纯运动学）
            Services.AddService(typeof(IPhysicsControllerInitializer), new PhysicsControllerInitializer());
            // 启用触发器系统：不注册则 Trigger/TriggerTarget 组件不执行 Enter/Stay/Exit 检测
            Services.AddService(typeof(ITriggerSystemInitializer), new TriggerSystemInitializer());
            // 启用粒子总系统：统一控制粒子更新开关/发射倍率/全局粒子上限
            Services.AddService(typeof(IParticleSystemInitializer), new ParticleSystemInitializer());
            // 启用 AI 系统：寻路请求队列随帧推进（AISystem 进 Components 并由 Services 定位）
            Services.AddService(typeof(IAISystemInitializer), new AISystemInitializer());
            // 启用存档系统：多槽位存档 / 加载 / 版本迁移（F8 存档，F9 读档，见 SaveLoadDemoScene）
            Services.AddService(typeof(ISaveSystemInitializer), new SaveSystemInitializer());
        }

        protected override void OnInitialize()
        {
            // ============================================================
            //  物理 / 触发器已通过 IPhysicsControllerInitializer / ITriggerSystemInitializer
            //  在构造阶段注册到 Services，并在 EngineGame.InitializeComponents() 中自动
            //  创建并加入 Components；此处通过 Instance 单例索引以便游戏代码查询。
            // ============================================================
            _physicsController = PhysicsController.Instance;
            _triggerSystem = TriggerSystem.Instance;

            // 2. 引擎标准初始化流程（会回调所有已注册组件的 Initialize()）
            base.OnInitialize();

            // —— SubScene 架构示例：以 MainScene 为根场景 Push
            //    · 【常驻（切关不变）】MainScene.UINode（完整 GUI，O 键打开测试面板）
            //                           MainScene.HUD  （左上关卡名 / 操作提示）
            //    · 【动态（切关销毁重建）】Level1/2/3 子场景（玩家/地板/假人/脚本方块，每关配色与假人数不同）
            //    · 操作：F4 上一关 / F5 下一关 / O 开关测试面板 / ESC 暂停（递归冻结到子场景）
            var mainScene = new MainScene(this);
            Scenes.Push(mainScene);
        }

        protected override void OnLoadContent()
        {
            base.OnLoadContent();
        }

        protected override void Tick(GameTime gameTime)
        {
            base.Tick(gameTime);
        }

        protected override void FixedTick(GameTime gameTime)
        {
            base.FixedTick(gameTime);
        }

        protected override void Render(GameTime gameTime)
        {
            base.Draw(gameTime);
        }
    }
}
