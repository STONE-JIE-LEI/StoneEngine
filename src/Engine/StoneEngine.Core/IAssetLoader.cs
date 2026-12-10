using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 可插拔资产加载器契约（两阶段加载，线程安全设计）。
    /// <list type="bullet">
    /// <item><see cref="LoadBytes"/>：仅做文件 / 嵌入资源 IO，可在后台线程执行。</item>
    /// <item><see cref="Construct"/>：把原始字节构造成 GPU / 托管对象。
    ///   由于 MonoGame 的 <c>Texture2D</c> / <c>Effect</c> 必须在拥有 GraphicsDevice 的
    ///   主线程创建，<see cref="Construct"/> 只会在主线程被调用（见 ResourcePreloadPump）。</item>
    /// <item><see cref="Release"/>：引用计数归零时释放底层资源。</item>
    /// </list>
    /// </summary>
    public interface IAssetLoader<T>
    {
        byte[] LoadBytes(ResourceContext ctx);
        T Construct(byte[] raw, ResourceContext ctx);
        void Release(T asset);
    }
}
