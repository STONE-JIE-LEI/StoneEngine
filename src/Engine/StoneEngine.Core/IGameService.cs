using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 游戏服务的生命周期模式，决定服务实例的复用粒度。
    /// </summary>
    public enum GameServiceLifetime
    {
        /// <summary>全局唯一：整个进程生命周期内只存在一个实例。</summary>
        Singleton,
        /// <summary>作用域唯一：每个场景（Scene）持有一个独立实例。</summary>
        Scoped,
        /// <summary>瞬时：每次请求都新建一个实例。</summary>
        Transient
    }

    /// <summary>
    /// 游戏服务契约。引擎子系统（如渲染、音频、资源、输入）通过实现此接口并入册到
    /// <c>GameServiceLocator</c> / Demo 的 <c>Services</c>，供游戏代码按需按接口类型解析。
    /// </summary>
    public interface IGameService
    {
        /// <summary>该服务的生命周期模式（<see cref="GameServiceLifetime"/>）。</summary>
        GameServiceLifetime Lifetime { get; }

        /// <summary>
        /// 此服务对外暴露的接口类型集合。服务会被按这些接口类型注册到定位器，
        /// 解析时使用其中任意一个接口类型即可取到同一实例。
        /// </summary>
        Type[] InterfaceTypes { get; }
    }
}
