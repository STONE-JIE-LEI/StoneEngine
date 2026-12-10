using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Core
{
    /// <summary>
    /// 表示为类约定初始化方法的接口（<b>外部兼容面</b>）。
    /// <para>
    /// 引擎内部组件请实现 <see cref="IInitializableDriver"/>（internal）：驱动入口对外不可见，
    /// 脚本拿到组件实例也调不到 <c>Initialize()</c>。自定义组件仍可实现本接口 ——
    /// 驱动链会在内部面跑完后，用本接口兜底驱动一次。
    /// </para>
    /// </summary>
    public interface IInitializable
    {
        /// <summary>初始化。</summary>
        void Initialize();
    }

    /// <summary>
    /// <b>引擎内部初始化驱动面</b>：只能由节点/场景的挂载链调用。
    /// <para>
    /// 可见性即约束：internal 接口 ⇒ 脚本程序集编译期看不到（CS0246/CS0122），
    /// 无法伪造一次初始化。引擎组件用<b>显式接口实现</b>（<c>void IInitializableDriver.Initialize()</c>），
    /// 方法不会出现在类型上，外部连 <c>component.Initialize()</c> 都写不出来。
    /// </para>
    /// <para>
    /// ★ 与外部面 <see cref="IInitializable"/> 的关系：驱动链两段式 ——
    /// 先跑 <see cref="IInitializableDriver"/>（引擎组件），再跑 <see cref="IInitializable"/>（自定义组件），
    /// 同一实例只驱动一次（实现内部面即跳过外部面）。
    /// </para>
    /// </summary>
    internal interface IInitializableDriver
    {
        /// <summary>初始化（引擎内部专用）。</summary>
        void Initialize();
    }
}
