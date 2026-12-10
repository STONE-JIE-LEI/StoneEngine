using StoneEngine.Core;
using System;

namespace StoneEngine.Animation.Save
{
    /// <summary>
    /// <see cref="TrackPlayer"/> 存档参与者（无状态单例）。
    /// <para>
    /// <b>持久化策略</b>：绑定（<c>ITrackBinding</c>）由场景代码在骨架阶段构建，
    /// 存档只承载<b>时间游标</b>：当前时间、播放/暂停状态与播放速率。
    /// 加载时先设速率，再 <see cref="TrackPlayer.Seek(float)"/> 到同一时刻，
    /// 最后按播放/暂停状态复位（<see cref="TrackPlayer.Seek"/> 不改变播放状态）。
    /// </para>
    /// <para><b>不</b>持久化：绑定委托、事件轨道回调（均为代码资产）。</para>
    /// <para>顺序 161：与 <see cref="AnimatorSaveParticipant"/> 同批（160 之后），
    /// 两者都会驱动 Transform/属性，顺序彼此独立。</para>
    /// </summary>
    public sealed class TrackPlayerSaveParticipant : SaveParticipantBase
    {
        /// <summary>类型键。</summary>
        public const string Key = "Animation.TrackPlayer";

        private const byte LocalVersion = 1;

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 161;

        /// <inheritdoc />
        public override Type TargetType => typeof(TrackPlayer);

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var p = (TrackPlayer)target;
            writer.Write(LocalVersion);
            writer.Write(p.Time);
            writer.Write(p.IsPlaying);
            writer.Write(p.Paused);
            writer.Write(p.PlaybackSpeed);
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            var p = (TrackPlayer)target;
            reader.ReadByte();   // LocalVersion

            float time = reader.ReadFloat();
            bool isPlaying = reader.ReadBool();
            bool paused = reader.ReadBool();
            float playbackSpeed = reader.ReadFloat();

            p.PlaybackSpeed = playbackSpeed;

            // IsPlaying 为只读，只能经 Play/Stop 切换。还原语义：
            // - 存档时在播 → Play（内部 Seek(0)）后拨回目标时刻
            // - 存档时未播 → Stop（回到起点，同时复位事件游标）
            if (isPlaying)
            {
                p.Play();
                p.Seek(time);   // Play 内部 Seek(0)，此处再拨回目标时刻
            }
            else
            {
                p.Stop();
                p.Seek(time);   // Stop 后仍保留时间游标（不播放但停在存档时刻）
            }

            p.Paused = paused;   // 最后设置，避免被 Play/Stop 覆盖
        }
    }
}
