using StoneEngine.Core;
using System.Collections.Generic;

namespace StoneEngine.Physics.Save
{
    /// <summary>
    /// Physics 模块的存档参与者清单。
    /// <para>
    /// <b>分层说明</b>：Physics 属于 L3，不能反向引用 <c>StoneEngine.Save</c>（同为 L3 但无引用关系）。
    /// 故此入口只负责<b>产出参与者实例</b>，实际登记由上层（<c>SaveSystemInitializer</c>）完成：
    /// <code>foreach (var p in PhysicsSaveRegistration.CreateParticipants())
    ///     registry.Register(p);</code>
    /// </para>
    /// </summary>
    public static class PhysicsSaveRegistration
    {
        /// <summary>创建本模块全部参与者实例（参与者无状态，可安全单例化）。</summary>
        /// <returns>参与者序列。</returns>
        public static IEnumerable<ISaveParticipant> CreateParticipants()
        {
            yield return new RigidBody2DSaveParticipant();
        }
    }
}
