using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StoneEngine.Core;

namespace StoneEngine.Modules
{
    /// <summary>
    /// 可选引擎模块的运行时生命周期契约。模块程序集在自身加载时向
    /// <see cref="EngineModuleRegistry"/> 注册一个实现；可执行宿主（Player）按
    /// game.json 中启用的模块加载对应程序集后，由注册表驱动初始化和场景钩子。
    /// </summary>
    public interface IEngineModule
    {
        /// <summary>与 <c>EngineModuleCatalog</c> 一致的稳定模块 ID（例如 audio/physics）。</summary>
        string Id { get; }

        /// <summary>同序注册多个模块时的顺序（默认 0）。</summary>
        int Order => 0;

        /// <summary>构造期（Run/Initialize 之前）注册引擎服务（I*Initializer 等）。</summary>
        void RegisterServices(EngineGame game) { }

        /// <summary>引擎初始化开始前的可选配置（只用于早期需要的钩子）。</summary>
        void OnEngineStarting(EngineGame game, IReadOnlyList<string> args) { }

        /// <summary>场景资产完成装载、可选功能 binder 应挂接时调用。</summary>
        void OnSceneInitialized(EngineGame game, Scene scene, bool isRootScene, List<string> warnings) { }

        /// <summary>
        /// 资源管理器初始化时调用（在内置加载器登记之后、默认 assets.json 清单应用之前）。
        /// 可选模块可在此登记自己的资产类型加载器与清单别名。
        /// </summary>
        void OnResourceManagerInitializing(IResourceManager resources) { }

        /// <summary>每帧 Tick（在场景/引擎更新之后）。</summary>
        void OnTick(EngineGame game, GameTime gameTime) { }
    }

    /// <summary>
    /// 模块生命周期注册表：让基础设施（SceneAssets/Player）不必在编译期引用任何可选模块。
    /// 可选模块通过 <c>[ModuleInitializer]</c> 自注册；程序集未加载 = 模块未启用。
    /// </summary>
    public static class EngineModuleRegistry
    {
        private static readonly object Sync = new();
        private static readonly Dictionary<string, IEngineModule> Registered =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>注册模块（同 ID 幂等；后注册的实现覆盖先注册者以便开发期热更）。</summary>
        public static void Register(IEngineModule module)
        {
            if (module == null) throw new ArgumentNullException(nameof(module));
            if (string.IsNullOrWhiteSpace(module.Id)) throw new ArgumentException("模块 ID 不能为空。", nameof(module));
            lock (Sync) Registered[module.Id] = module;
        }

        /// <summary>清空注册表（单元测试用；不要在正常运行期调用）。</summary>
        public static void Clear()
        {
            lock (Sync) Registered.Clear();
        }

        /// <summary>当前已注册模块（按 Order、Id 稳定排序）。</summary>
        public static IReadOnlyList<IEngineModule> Modules
        {
            get
            {
                lock (Sync)
                    return Registered.Values.OrderBy(m => m.Order).ThenBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToArray();
            }
        }

        public static IEngineModule? Find(string id)
        {
            lock (Sync) return Registered.TryGetValue(id, out var module) ? module : null;
        }

        public static bool Has(string id) => Find(id) != null;

        public static void RegisterServices(EngineGame game)
        {
            foreach (var module in Modules) module.RegisterServices(game);
        }

        public static void OnEngineStarting(EngineGame game, IReadOnlyList<string> args)
        {
            foreach (var module in Modules) module.OnEngineStarting(game, args);
        }

        public static void OnSceneInitialized(EngineGame game, Scene scene, bool isRootScene, List<string> warnings)
        {
            foreach (var module in Modules) module.OnSceneInitialized(game, scene, isRootScene, warnings);
        }

        public static void OnResourceManagerInitializing(IResourceManager resources)
        {
            foreach (var module in Modules) module.OnResourceManagerInitializing(resources);
        }

        public static void OnTick(EngineGame game, GameTime gameTime)
        {
            foreach (var module in Modules) module.OnTick(game, gameTime);
        }
    }
}
