using StoneEngine.Core;
using System;

namespace StoneEngine.Save.Async
{
    /// <summary>保存作业状态。</summary>
    public enum SaveJobState
    {
        /// <summary>空闲。</summary>
        Idle,

        /// <summary>主线程分帧采集快照中。</summary>
        Snapshotting,

        /// <summary>后台线程写出中。</summary>
        Writing,

        /// <summary>主线程收尾（原子替换 + 缩略图 + 元数据）中。</summary>
        Finalizing,

        /// <summary>已完成。</summary>
        Completed,

        /// <summary>失败。</summary>
        Faulted
    }
}
