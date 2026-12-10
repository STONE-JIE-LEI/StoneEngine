using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace StoneEngine
{
    /// <summary>
    /// 游戏服务定位器（静态门面）。负责把实现 <see cref="IGameService"/> 的服务类型
    /// 注册/解析到 <see cref="TargetGame"/> 的 <see cref="GameServiceContainer"/>：
    /// <list type="bullet">
    /// <item><see cref="ScanAssembly"/>：扫描程序集，收集所有 IGameService 实现类型；</item>
    /// <item><see cref="Register{TService}"/> / <see cref="Register{TInterface, TImplementation}"/>：注册服务；</item>
    /// <item><see cref="Get{TService}"/> / <see cref="InitializeServices"/>：解析/实例化并缓存。</item>
    /// </list>
    /// </summary>
    public static class GameServiceLocator
    {
        private static readonly Dictionary<Type, Type> _implementations = new(); // 接口->实现
        private static readonly List<Type> _markedTypes = new();

        /// <summary>当前游戏宿主（由 <see cref="EngineGame"/> 启动时注入）。</summary>
        public static EngineGame TargetGame { get; set; }

        /// <summary>注册一个服务实例（已存在则覆盖；同时按 <see cref="IGameService.InterfaceTypes"/> 注册接口键）。</summary>
        /// <typeparam name="TService">服务类型（实现 <see cref="IGameService"/>）。</typeparam>
        /// <param name="service">服务实例。</param>
        public static void Register<TService>(TService service) where TService : class, IGameService
        {
            //检查是否有相同的服务
            if (TargetGame?.Services.ContainsService<TService>() ?? false)
            {
                //如果有，则更新服务
                TargetGame?.Services.SetService<TService>(service);
            }
            if (service.InterfaceTypes != null)
            {
                foreach (var iface in service.InterfaceTypes)
                {
                    // iface 本身已是 Type（不可是 iface.GetType()——那会得到 RuntimeType，导致接口键错误）
                    TargetGame?.Services.SetService(iface, service);
                }
            }
        }

        /// <summary>注册「接口 → 实现类型」映射（解析时按需实例化）。</summary>
        /// <typeparam name="TInterface">服务接口。</typeparam>
        /// <typeparam name="TImplementation">实现类型。</typeparam>
        public static void Register<TInterface, TImplementation>() where TImplementation : class
        {
            _implementations[typeof(TInterface)] = typeof(TImplementation);
            TargetGame?.Services.SetService(typeof(TInterface), typeof(TImplementation));
        }

        /// <summary>解析服务：先查已注册实例，其次查接口映射，最后查扫描标记类型；未命中返回 null。</summary>
        /// <typeparam name="TService">服务类型。</typeparam>
        /// <returns>服务实例或 null。</returns>
        public static TService Get<TService>() where TService : class, IGameService
        {
            var existing = TargetGame?.Services.GetService(typeof(TService)) as TService;
            if (typeof(TService).IsInterface && _implementations.TryGetValue(typeof(TService), out var implType))
            {
                return CreateAndCache(implType, typeof(TService)) as TService;
            }

            // 扫描类型
            var markedType = _markedTypes.FirstOrDefault(t => t == typeof(TService));

            if (markedType != null)
            {
                return CreateAndCache(markedType, typeof(TService)) as TService;
            }

            return null;
        }

        /// <summary>从指定游戏的服务容器移除服务。</summary>
        /// <typeparam name="TService">服务类型。</typeparam>
        /// <param name="game">游戏宿主。</param>
        public static void Remove<TService>(EngineGame game) where TService : class, IGameService, new()
        {
            game.Services.RemoveService(typeof(TService));
        }

        /// <summary>扫描程序集，收集全部实现 <see cref="IGameService"/> 的具体类型（抽象/接口排除）。</summary>
        /// <param name="assembly">目标程序集。</param>
        public static void ScanAssembly(Assembly assembly)
        {
            try
            {
                var serviceTypes = assembly.GetTypes().Where(t => typeof(IGameService).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
                foreach (var serviceType in serviceTypes)
                {
                    _markedTypes.Add(serviceType);
                }
            }
            catch(Exception ex)
            {
                Debug.WriteLine(ex.ToString());
            }
        }

        /// <summary>初始化所有已注册的服务（实例化 + 调用 <see cref="IInitializable.Initialize"/> 并缓存）。</summary>
        public static void InitializeServices()
        {
            foreach (var type in _markedTypes)
            {
                if (TargetGame?.Services.ContainsService(type) ?? false)
                {
                    CreateAndCache(type, type);
                }
            }
        }

        private static object CreateAndCache(Type implementationType, Type requestedType)
        {
            var instance = Activator.CreateInstance(implementationType)!;
            TargetGame?.Services.SetService(implementationType, instance);
            TargetGame?.Services.SetService(requestedType, instance);

            // 初始化回调
            if (instance is IInitializable init)
            {
                init.Initialize();
            }

            return instance;
        }
    }
}
