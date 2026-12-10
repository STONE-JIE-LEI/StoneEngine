using System.Collections.Generic;

namespace StoneEngine.Core
{
    /// <summary>
    /// 可存档参与者契约。<b>参与者应当是无状态单例</b>：被序列化的对象由参数传入，
    /// 参与者自身只承载「类型键 + 顺序 + 序列化逻辑」。
    /// <para>
    /// 任何希望参与存档的组件 / 节点 / 模块系统实现本接口，即可被 <c>StoneEngine.Save</c>
    /// 的序列化编排自动发现（无需修改任何基类）。
    /// </para>
    /// <para>
    /// 实现者须保证 <see cref="SaveTypeKey"/> 稳定（建议 "模块.类名"），已发布后不得改名；
    /// 如需兼容旧存档，应新增迁移而非改键。建议在负载首字节写参与者私有版本号（LocalVersion）。
    /// </para>
    /// </summary>
    public interface ISaveParticipant
    {
        /// <summary>参与者的稳定类型键（全局唯一）。</summary>
        string SaveTypeKey { get; }

        /// <summary>序列化顺序：值小者先写（依赖项优先，如 Transform 为 0）。</summary>
        int SaveOrder { get; }

        /// <summary>
        /// 采集阶段：把 <paramref name="target"/> 的状态写入 <paramref name="writer"/>。
        /// 主线程执行，禁止 IO；跨对象引用请用 <see cref="ISaveWriter.WriteGuidRef"/>。
        /// </summary>
        /// <param name="target">被存档的对象（组件 / 节点 / 系统）。</param>
        /// <param name="writer">写入器。</param>
        /// <param name="context">存档上下文。</param>
        void OnSave(object target, ISaveWriter writer, SaveContext context);

        /// <summary>
        /// 应用阶段：把存档状态回填到 <paramref name="target"/>。在全部实体建好后的第二阶段调用，
        /// 此时 <see cref="SaveContext.ResolveNode"/> 可解析引用。
        /// </summary>
        /// <param name="target">被回填的对象。</param>
        /// <param name="reader">读取器。</param>
        /// <param name="context">存档上下文。</param>
        void OnLoad(object target, ISaveReader reader, SaveContext context);
    }
}
