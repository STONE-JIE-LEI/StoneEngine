using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 存档版本迁移契约。当文件全局版本低于当前引擎版本时，迁移管道按
    /// <see cref="FromVersion"/> → <see cref="ToVersion"/> 逐级（每次 +1）应用。
    /// <para>
    /// 迁移作用于「读出的托管模型」而非原始文件字节：实现通过 <see cref="Migrate"/> 收到的
    /// <see cref="ISaveMigrationContext"/> 改写组件负载、类型键与元数据，改写结果直接供本次加载的反序列化使用。
    /// 磁盘上的旧档<b>不会被修改</b>；加载成功后再次存档即自然升级为新版本。
    /// </para>
    /// </summary>
    public interface ISaveMigration
    {
        /// <summary>应用本迁移前文件所处的全局版本。</summary>
        int FromVersion { get; }

        /// <summary>迁移后的目标版本；必须等于 <see cref="FromVersion"/> + 1。</summary>
        int ToVersion { get; }

        /// <summary>
        /// 执行迁移：把读出的存档从 <see cref="FromVersion"/> 结构改写为 <see cref="ToVersion"/> 结构。
        /// <para>
        /// 实现注意：本方法在加载路径上执行，<b>禁止访问引擎运行时对象</b>（Node/Component/GPU 等），
        /// 只允许通过 <paramref name="context"/> 操作读出的存档模型；抛出异常将导致本次加载失败（旧档保持原样，可安全重试）。
        /// </para>
        /// </summary>
        /// <param name="context">迁移上下文（读出模型的受控改写视图）。</param>
        void Migrate(ISaveMigrationContext context);
    }
}
