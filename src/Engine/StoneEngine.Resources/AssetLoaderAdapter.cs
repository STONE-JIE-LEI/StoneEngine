using System;
using StoneEngine.Core;

namespace StoneEngine.Resources
{
    /// <summary>非泛型加载器包装：便于在字典中以统一类型存放任意 <see cref="IAssetLoader{T}"/>。</summary>
    internal interface IAssetLoaderBox
    {
        /// <summary>资产类型。</summary>
        Type AssetType { get; }

        /// <summary>后台 IO 读取原始字节。</summary>
        byte[] LoadBytes(ResourceContext ctx);

        /// <summary>主线程构造资产对象。</summary>
        object Construct(byte[] raw, ResourceContext ctx);

        /// <summary>释放资产。</summary>
        void Release(object asset);
    }

    /// <summary>把 <see cref="IAssetLoader{T}"/> 适配为非泛型 <see cref="IAssetLoaderBox"/>。</summary>
    /// <typeparam name="T">资产类型。</typeparam>
    internal sealed class AssetLoaderAdapter<T> : IAssetLoaderBox
    {
        private readonly IAssetLoader<T> _inner;

        /// <summary>构造适配器。</summary>
        /// <param name="inner">泛型加载器。</param>
        public AssetLoaderAdapter(IAssetLoader<T> inner) => _inner = inner;

        /// <summary>资产类型。</summary>
        public Type AssetType => typeof(T);

        /// <summary>转发后台 IO。</summary>
        public byte[] LoadBytes(ResourceContext ctx) => _inner.LoadBytes(ctx);

        /// <summary>转发构造。</summary>
        public object Construct(byte[] raw, ResourceContext ctx) => _inner.Construct(raw, ctx);

        /// <summary>转发释放。</summary>
        public void Release(object asset) => _inner.Release((T)asset);
    }
}
