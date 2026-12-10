using StoneEngine;
using StoneEngine.Core;
using System;
using System.Reflection;

namespace StoneEngine.Runtime.Launchers
{
    /// <summary>
    /// 自治模式启动器：运行由调用方提供的（或按需构造的）<see cref="EngineGame"/> 子类实例，
    /// 由开发者自行掌控生命周期，不自动加载任何 <see cref="IModule"/>。
    /// </summary>
    /// <typeparam name="T"><see cref="EngineGame"/> 的子类，需具有无参公共构造函数（或接受 <see cref="GameStartConfig"/> 的构造函数）。</typeparam>
    public sealed class CustomLauncher<T> : IGameLauncher where T : EngineGame, new()
    {
        private T _instance;
        private readonly GameStartConfig _config;

        /// <summary>
        /// 创建自治启动器（使用调用方提供的实例，配置被忽略）。
        /// </summary>
        /// <param name="instance">游戏实例；为 null 时在 <see cref="Launch"/> 阶段通过无参构造自动创建。</param>
        public CustomLauncher(T instance = null)
        {
            _instance = instance;
        }

        /// <summary>
        /// 创建自治启动器（按 <paramref name="config"/> 构造实例）。
        /// 若 <typeparamref name="T"/> 提供接受 <see cref="GameStartConfig"/> 的构造函数，则以该配置创建；
        /// 否则回退到无参构造（配置不生效，走 <see cref="EngineGame"/> 默认）。
        /// </summary>
        /// <param name="config">启动配置。</param>
        public CustomLauncher(GameStartConfig config)
        {
            _config = config;
        }

        /// <summary>
        /// 若无现成实例则自动创建，然后运行游戏（阻塞直至退出）。
        /// </summary>
        public void Launch()
        {
            _instance ??= CreateInstance();
            _instance.Run();
        }

        private T CreateInstance()
        {
            if (_config != null)
            {
                try
                {
                    var ctor = typeof(T).GetConstructor(new[] { typeof(GameStartConfig) });
                    if (ctor != null)
                        return (T)ctor.Invoke(new object[] { _config });
                }
                catch
                {
                    // 反射带参构造失败（例如权限/裁剪等），回退到无参构造
                }
            }
            return new T();
        }

        /// <summary>当前托管的游戏实例；调用 <see cref="Launch"/> 后会保证非 null。</summary>
        public T Instance => _instance;
    }
}
