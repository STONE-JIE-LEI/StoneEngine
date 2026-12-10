using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 版本迁移上下文：<see cref="ISaveMigration.Migrate"/> 收到的「读出存档模型」受控改写视图。
    /// <para>
    /// 由 <c>StoneEngine.Save</c> 的迁移管道在加载路径上创建并传递；改写只作用于内存中的读出模型，
    /// 磁盘上的存档文件不受影响。首次改写组件负载时，读取器会自动把组件负载从流式（按偏移 seek）
    /// 晋升为缓冲（拷入内存）——这是迁移期间的一次性成本，仅发生在「确需迁移的旧档」上。
    /// </para>
    /// </summary>
    public interface ISaveMigrationContext
    {
        /// <summary>本迁移步骤的源版本（等于迁移的 FromVersion）。</summary>
        int FromVersion { get; }

        /// <summary>
        /// 按<b>当前</b>类型键定位组件，把每个匹配组件的负载整体替换为 <paramref name="rewriter"/> 的返回值。
        /// <para>典型用途：旧版负载缺字段 → 补默认值；旧版负载字段布局变化 → 重排字节。
        /// 负载长度允许变化（管道会同步更新长度；后续 <c>OnLoad</c> 读的是改写后的新负载）。</para>
        /// </summary>
        /// <param name="typeKey">参与者的稳定类型键（与 <c>ISaveParticipant.SaveTypeKey</c> 一致）。</param>
        /// <param name="rewriter">负载改写委托：入参为旧负载字节，返回新负载字节（返回 null 视为原样保留）。</param>
        /// <returns>实际改写的组件数（0 表示该类型键在存档中不存在）。</returns>
        int RewriteComponentPayloads(string typeKey, Func<byte[], byte[]> rewriter);

        /// <summary>
        /// 重命名组件类型键（参与者的 <c>SaveTypeKey</c> 发生变更时使用）。
        /// 同时更新类型表与已解析的组件记录，使反序列化能按新键找到参与者。
        /// </summary>
        /// <param name="oldKey">旧键。</param>
        /// <param name="newKey">新键。</param>
        /// <returns>改写影响的组件数。</returns>
        int RenameTypeKey(string oldKey, string newKey);

        /// <summary>元数据段 JSON（可读写）。迁移可在此补写 / 修正元数据字段。</summary>
        string MetadataJson { get; set; }
    }
}
