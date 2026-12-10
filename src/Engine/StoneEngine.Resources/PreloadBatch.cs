using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace StoneEngine.Resources
{
    /// <summary>单个预载任务项：IO 在后台线程完成后进入待构造队列。</summary>
    internal sealed class PreloadItem
    {
        /// <summary>资产名。</summary>
        public string Name;

        /// <summary>资源标识符。</summary>
        public string Uri;

        /// <summary>非泛型加载器。</summary>
        public IAssetLoaderBox Loader;

        /// <summary>资产类型。</summary>
        public Type AssetType;

        /// <summary>所属批次（进度/完成信号）。</summary>
        public PreloadBatch Batch;

        /// <summary>后台 IO 完成的原始字节。</summary>
        public byte[] Raw;

        /// <summary>是否已取得原始字节。</summary>
        public bool HasRaw;
    }

    /// <summary>一次 PreloadBatch 调用的进度与完成信号。</summary>
    internal sealed class PreloadBatch
    {
        private int _done;

        /// <summary>任务总数。</summary>
        public int Total;

        /// <summary>进度报告（0~1）。</summary>
        public IProgress<float> Progress;

        /// <summary>完成信号（全部构造完成后置成功）。</summary>
        public TaskCompletionSource<bool> Tcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>报告一项完成：更新进度，全部完成时置 Tcs 成功。</summary>
        public void ReportOne()
        {
            int done = Interlocked.Increment(ref _done);
            Progress?.Report(Total > 0 ? (float)done / Total : 1f);
            if (done >= Total) Tcs.TrySetResult(true);
        }
    }
}
