using StoneEngine.Core;
using System.Collections.Generic;

namespace StoneEngine.Animation.Save
{
    /// <summary>
    /// Animation 模块的存档参与者清单。
    /// <para>
    /// <b>分层说明</b>：Animation 属于 L3，不能反向引用 <c>StoneEngine.Save</c>。
    /// 故此入口只负责<b>产出参与者实例</b>，实际登记由上层（<c>SaveSystemInitializer</c>）完成。
    /// </para>
    /// </summary>
    public static class AnimationSaveRegistration
    {
        /// <summary>创建本模块全部参与者实例（参与者无状态，可安全单例化）。</summary>
        /// <returns>参与者序列。</returns>
        public static IEnumerable<ISaveParticipant> CreateParticipants()
        {
            yield return new AnimatorSaveParticipant();
            yield return new TrackPlayerSaveParticipant();
            yield return new AnimationStateMachineSaveParticipant();
            yield return new TweenComponentSaveParticipant();
        }
    }
}
