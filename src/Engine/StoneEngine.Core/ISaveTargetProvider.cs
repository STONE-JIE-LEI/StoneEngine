using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 允许 <see cref="ISaveParticipant"/> 自声明它负责序列化的目标对象类型，
    /// 供存档系统的自动发现机制关联「参与者 ↔ 被存档对象类型」。
    /// <para>
    /// 该接口刻意放在 Core：各玩法模块实现参与者时只需引用 Core，
    /// 无需反向依赖 <c>StoneEngine.Save</c> 模块。
    /// </para>
    /// </summary>
    public interface ISaveTargetProvider
    {
        /// <summary>本参与者负责序列化的对象类型。</summary>
        Type TargetType { get; }
    }
}
