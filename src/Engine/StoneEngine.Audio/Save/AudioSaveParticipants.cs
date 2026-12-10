using StoneEngine.Core;
using System;

namespace StoneEngine.Audio.Save
{
    /// <summary>
    /// <see cref="AudioSource"/> 存档参与者（无状态单例）。
    /// <para>
    /// <b>持久化策略</b>：音频资源（<c>ClipName</c> 指向的 <c>SoundEffect</c>）按名称寻址，
    /// 由内容系统管理，存档只承载<b>播放配置</b>：音量/音高/声像、循环与播放起始开关、
    /// 3D 空间化参数。
    /// </para>
    /// <para>
    /// <b>不</b>持久化：正在播放的通道（<c>CurrentChannel</c>）。音频是有状态的外部资源，
    /// 跨会话恢复播放位置既不可靠也无必要；读档后由 <see cref="AudioSource.PlayOnStart"/>
    /// 或游戏逻辑重新发起播放。
    /// </para>
    /// <para>顺序 400：位于所有世界状态之后（音频是纯表现，不参与状态推导）。</para>
    /// </summary>
    public sealed class AudioSourceSaveParticipant : SaveParticipantBase
    {
        /// <summary>类型键。</summary>
        public const string Key = "Audio.AudioSource";

        private const byte LocalVersion = 1;

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 400;

        /// <inheritdoc />
        public override Type TargetType => typeof(AudioSource);

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var a = (AudioSource)target;
            writer.Write(LocalVersion);
            writer.Write(a.ClipName ?? string.Empty);
            writer.Write((int)a.Category);
            writer.Write(a.PlayOnStart);
            writer.Write(a.Loop);
            writer.Write(a.Volume);
            writer.Write(a.Pitch);
            writer.Write(a.Pan);
            writer.Write(a.Spatialized3D);
            writer.Write(a.MinDistance);
            writer.Write(a.MaxDistance);
            writer.Write(a.PanRange);
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            var a = (AudioSource)target;
            reader.ReadByte();   // LocalVersion

            a.ClipName = reader.ReadString();
            a.Category = (AudioCategoryName)reader.ReadInt32();
            a.PlayOnStart = reader.ReadBool();
            a.Loop = reader.ReadBool();
            a.Volume = reader.ReadFloat();
            a.Pitch = reader.ReadFloat();
            a.Pan = reader.ReadFloat();
            a.Spatialized3D = reader.ReadBool();
            a.MinDistance = reader.ReadFloat();
            a.MaxDistance = reader.ReadFloat();
            a.PanRange = reader.ReadFloat();

            // 读档后由 PlayOnStart 语义决定是否重新播放（由 AudioSource 的 OnEnable/初始化触发）
        }
    }

    /// <summary>
    /// <see cref="AudioListener"/> 存档参与者（无状态单例）。
    /// <para>
    /// 监听器通常跟随相机/玩家节点；<c>FollowNodeTransform=true</c> 时 Position 由 Transform 推导，
    /// 无需入档。本参与者只在 <c>FollowNodeTransform=false</c>（手动指定位置）时保存位置与前向。
    /// </para>
    /// <para>顺序 401。</para>
    /// </summary>
    public sealed class AudioListenerSaveParticipant : SaveParticipantBase
    {
        /// <summary>类型键。</summary>
        public const string Key = "Audio.AudioListener";

        private const byte LocalVersion = 1;

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 401;

        /// <inheritdoc />
        public override Type TargetType => typeof(AudioListener);

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var l = (AudioListener)target;
            writer.Write(LocalVersion);
            writer.Write(l.FollowNodeTransform);
            writer.WriteVector2(l.Position);
            writer.WriteVector2(l.Forward);
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            var l = (AudioListener)target;
            reader.ReadByte();   // LocalVersion

            // 先设 FollowNodeTransform：为 true 时 Position/Forward 每帧由 Transform 覆盖，
            // 此处写入的手动值会被立即覆盖，属于可接受的行为（与运行期一致）。
            l.FollowNodeTransform = reader.ReadBool();
            l.Position = reader.ReadVector2();
            l.Forward = reader.ReadVector2();
        }
    }
}
