using System.Collections.Generic;
using StoneEngine.Core;

namespace StoneEngine.Skeletal.Save
{
    /// <summary>
    /// Skeletal 模块的存档参与者清单（P3a-1）。
    /// <para>
    /// 分层说明：Skeletal 属 L2，不反向引用 <c>StoneEngine.Save</c>；本入口只产出参与者实例，
    /// 实际登记由上层（<c>SaveSystemInitializer</c>）与 <c>Scaffold verify-save</c> 完成。
    /// </para>
    /// </summary>
    public static class SkeletalSaveRegistration
    {
        /// <summary>创建本模块全部参与者实例（参与者无状态，可安全单例化）。</summary>
        /// <returns>参与者序列。</returns>
        public static IEnumerable<ISaveParticipant> CreateParticipants()
        {
            yield return new SkeletonRendererSaveParticipant();
        }
    }
}
