using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 需要加载/卸载 GPU 内容（纹理、字体、Effect 等）的对象契约。
    /// 实现该接口的类型会由引擎在适当时机（场景构建、节点挂载）调用
    /// <see cref="LoadContent"/>，并在销毁/场景切换时调用 <see cref="UnloadContent"/>，
    /// 与 MonoGame 的内容生命周期保持一致。
    /// </summary>
    public interface IUsableContent
    {
        /// <summary>
        /// 加载该对象所需的 GPU 内容。仅在拥有 <c>GraphicsDevice</c> 的主线程调用。
        /// 应幂等：重复调用不应重复创建资源（可借助标记位或引用计数）。
        /// </summary>
        void LoadContent();

        /// <summary>
        /// 卸载该对象持有的 GPU 内容并释放引用，避免显存泄漏。
        /// 场景切换或对象销毁时由引擎调用。
        /// </summary>
        void UnloadContent();
    }

    /// <summary>
    /// <b>引擎内部内容驱动面</b>：只能由节点/场景的挂载链调用。
    /// <para>
    /// 可见性即约束：internal ⇒ 脚本/模板游戏编译期看不到（CS0246/CS0122），
    /// 无法在任意时刻重跑一次 GPU 资源加载（会造成重复创建纹理/RT，显存泄漏）。
    /// 引擎组件用<b>显式接口实现</b>，方法不出现在类型上。
    /// </para>
    /// <para>
    /// ★ 与外部面 <see cref="IUsableContent"/> 的关系：驱动链两段式 ——
    /// 先跑本接口（引擎组件），再跑 <see cref="IUsableContent"/>（自定义组件），同一实例只驱动一次。
    /// </para>
    /// </summary>
    internal interface IUsableContentDriver
    {
        /// <summary>加载 GPU 内容（引擎内部专用）。</summary>
        void LoadContent();

        /// <summary>卸载 GPU 内容（引擎内部专用）。</summary>
        void UnloadContent();
    }
}
