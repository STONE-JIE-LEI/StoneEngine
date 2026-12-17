using StoneEngine;
using StoneEngine.AI;
using StoneEngine.Animation;
using StoneEngine.Audio;
using StoneEngine.Core;
using StoneEngine.GUI;
using StoneEngine.Particles;
using StoneEngine.Physics;
using StoneEngine.Rendering;
using StoneEngine.Resources;
using StoneEngine.Script;
using StoneEngine.Triggers;
using EmptyProject;

namespace EmptyProject;

/// <summary>
/// 游戏入口。
/// 构造函数注册各子系统 Initializer，OnInitialize 中推入第一个场景。
/// </summary>
public sealed class GameEntry : EngineGame
{
    public GameEntry() : base()
    {
        RegisterServices();
    }

    public GameEntry(GameStartConfig cfg) : base(cfg)
    {
        RegisterServices();
    }

    protected override void OnInitialize()
    {
        base.OnInitialize();
        // 推入第一个场景
        Scenes.Push(new GameScene(this));
    }

    /// <summary>
    /// 引擎服务注方法
    /// </summary>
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
        // 启用 AI 系统：寻路请求队列随帧推进（AISystem 进 Components 并由 Services 定位；不注册则寻路纯算法仍可用）
        Services.AddService(typeof(IAISystemInitializer), new AISystemInitializer());
    }
}
