using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Runtime.Launchers;
using System;

namespace StoneEngine.Runtime
{
    /// <summary>
    /// 运行时宿主：引擎进程的统一入口。根据所需生命周期模式选择不同的启动方式。
    /// <para>两种启动模式：</para>
    /// <list type="bullet">
    /// <item>自治模式（<see cref="RunCustom{T}(T)"/>）：开发者继承 <see cref="EngineGame"/> 并自行掌控启动与生命周期；
    ///       引擎不加载任何自动模块（托管模式已于 2026-09 移除：它只启动一个无法附加实际游戏的空壳宿主）；</item>
    /// <item>自定义启动器（<see cref="RunWith"/>）：传入任意 <see cref="IGameLauncher"/> 实现，最大灵活性。</item>
    /// </list>
    /// </summary>
    public class RuntimeHost : IDisposable
    {
        /// <summary>
        /// 自治模式启动：开发者继承 <see cref="EngineGame"/> 并提供实例，引擎仅创建游戏并运行，完全由调用方控制生命周期。
        /// </summary>
        /// <typeparam name="T"><see cref="EngineGame"/> 的子类，需有无参构造函数。</typeparam>
        /// <param name="instance">游戏实例；为 null 时会用 <see cref="CustomLauncher{T}"/> 通过无参构造自动创建。</param>
        public static void RunCustom<T>(T instance) where T : EngineGame, new()
        {
            var launcher = new CustomLauncher<T>(instance);
            launcher.Launch();
        }

        /// <summary>
        /// 自治模式启动（带启动配置）：在“启动游戏前”通过 <see cref="GameStartConfig"/> 传入虚拟分辨率、窗口大小等参数，
        /// 不再依赖引擎构造函数的写死值。<typeparamref name="T"/> 需提供接受 <see cref="GameStartConfig"/> 的构造函数
        /// （如 <c>public Demo(EngineStartConfig cfg) : base(cfg)</c>），否则回退无参构造（配置不生效，走默认）。
        /// </summary>
        /// <typeparam name="T"><see cref="EngineGame"/> 的子类，需有无参构造函数。</typeparam>
        /// <param name="config">启动配置。为 null 时退化为无参构造（等价于默认）。</param>
        public static void RunCustom<T>(GameStartConfig config) where T : EngineGame, new()
        {
            var launcher = new CustomLauncher<T>(config);
            launcher.Launch();
        }

        /// <summary>
        /// 使用自定义启动器启动引擎。
        /// </summary>
        /// <param name="launcher">自定义 <see cref="IGameLauncher"/>；为 null 时静默忽略。</param>
        public static void RunWith(IGameLauncher launcher)
        {
            launcher?.Launch();
        }

        /// <summary>
        /// 释放宿主资源。
        /// </summary>
        /// <remarks>
        /// 注：当前实现为空占位，宿主本身的资源释放由各启动器与引擎内部完成。若后续为宿主引入需要显式释放的资源，应在此实现。
        /// </remarks>
        public void Dispose()
        {

        }
    }
}
