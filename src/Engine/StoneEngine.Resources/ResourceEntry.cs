using System;
using StoneEngine.Core;

namespace StoneEngine.Resources
{
    /// <summary>缓存中的单项资产记录。引用计数与释放状态均在此维护。</summary>
    internal sealed class ResourceEntry
    {
        /// <summary>资产实例（类型由 <see cref="AssetType"/> 决定）。</summary>
        public object Asset;

        /// <summary>资产运行时类型。</summary>
        public Type AssetType;

        /// <summary>资源标识符（文件路径 / 嵌入资源协议）。</summary>
        public string Uri;

        /// <summary>对应的非泛型加载器包装。</summary>
        public IAssetLoaderBox Loader;

        /// <summary>引用计数（归零时释放）。</summary>
        public int RefCount;

        /// <summary>是否已释放。</summary>
        public bool IsDisposed;

        /// <summary>最近使用时间（UTC）。</summary>
        public DateTime LastUsedUtc;

        /// <summary>预载用：原始字节已完成 IO，等待主线程 Construct。</summary>
        public byte[] PendingRaw;

        /// <summary>是否有待构造的原始字节。</summary>
        public bool HasPendingRaw;
    }
}
