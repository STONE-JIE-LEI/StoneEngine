using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Modules;

namespace StoneEngine.Particles
{
    /// <summary>
    /// Particles 可选模块的运行时生命周期实现（Player 动态宿主）。
    /// <para>
    /// task-8 迁移：
    /// <list type="bullet">
    /// <item>原 <c>SceneProjectGame.RegisterServices</c> 的 <see cref="IParticleSystemInitializer"/> 注册；</item>
    /// <item>原 <c>Program.Run</c> 的 <see cref="ParticlesSceneSerialization.RegisterSceneConverters"/> 调用
    /// （改由本程序集加载时的模块初始化器执行，保证任何宿主在首次场景序列化前完成注册）；</item>
    /// <item>原 <c>SceneProjectGame.OnInitialize</c> 的粒子装配诊断（<c>ParticleScale</c> / 发射器计数）。</item>
    /// </list>
    /// </para>
    /// </summary>
    public sealed class ParticlesEngineModule : IEngineModule
    {
        private bool _diagnosticsLogged;

        /// <inheritdoc/>
        public string Id => EngineModuleIds.Particles;

        /// <inheritdoc/>
        public int Order => 40;

        /// <inheritdoc/>
        public void RegisterServices(EngineGame game)
        {
            game.Services.AddService(typeof(IParticleSystemInitializer), new ParticleSystemInitializer());
        }

        /// <inheritdoc/>
        public void OnTick(EngineGame game, GameTime gameTime)
        {
            if (_diagnosticsLogged) return;
            _diagnosticsLogged = true;

            // 原 SceneProjectGame.OnInitialize 的引擎配置诊断（粒子部分）。
            DebugLog.Info($"引擎配置应用：ParticleScale={ParticleWorld.Instance?.EmissionScale:0.##}");

            // 粒子（M3）装载诊断：装配结果里的 ParticleSystem/发射器数量。
            // 独立运行的粒子不发日志（渲染器只画存活粒子），这条是"场景里的发射器配置真的进了 Player"的唯一可见证据。
            int particleSystems = 0, particleEmitters = 0;
            if (game.Scenes?.Current is { } scene)
            {
                foreach (StoneEngine.Nodes.Node node in StoneEngine.Scene.EnumerateAllNodesRecursive(scene))
                {
                    foreach (ParticleSystem system in node.Components.GetAll<ParticleSystem>())
                    {
                        particleSystems++;
                        particleEmitters += system.EmitterCount;
                    }
                }
            }
            DebugLog.Info($"粒子系统装配：{particleSystems} 个组件 / {particleEmitters} 个发射器");
        }
    }

    /// <summary>
    /// Particles 模块自注册（程序集被动态加载时执行）。
    /// 场景 JSON 转换器必须在任何 SceneAssetSerializer 使用之前注册，故与模块注册同处一个初始化器。
    /// </summary>
    internal static class ParticlesEngineModuleRegistration
    {
        [ModuleInitializer]
        internal static void Register()
        {
            ParticlesSceneSerialization.RegisterSceneConverters();
            EngineModuleRegistry.Register(new ParticlesEngineModule());
        }
    }
}
