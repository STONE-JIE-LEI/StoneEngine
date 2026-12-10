using StoneEngine.Core;
using System;

namespace StoneEngine.Animation.Save
{
    /// <summary>
    /// <see cref="Animator"/> 存档参与者（无状态单例）。
    /// <para>
    /// <b>持久化策略</b>：剪辑库（<c>Clips</c>）是资产引用，由场景代码在骨架阶段注册，
    /// 存档<b>不</b>序列化剪辑内容，只承载<b>播放游标</b>：当前剪辑名、播放时间、
    /// 播放/暂停状态与播放速率。加载时按剪辑名调用 <see cref="Animator.Play(string, float)"/>
    /// 还原到同一时刻。
    /// </para>
    /// <para>
    /// <b>不</b>持久化：<c>CrossFade</c> 的过渡中间态（<c>_isFading</c>/权重/出场播放器）。
    /// 过渡是瞬态表现，读档直接落到目标剪辑即可（视觉上等价于"过渡瞬时完成"）。
    /// </para>
    /// <para>顺序 160：位于 Transform(0)/渲染(100)/物理(150) 之后，
    /// 因为动画会写回 Transform/Sprite，需在其它状态就位后再驱动。</para>
    /// </summary>
    public sealed class AnimatorSaveParticipant : SaveParticipantBase
    {
        /// <summary>类型键。</summary>
        public const string Key = "Animation.Animator";

        private const byte LocalVersion = 1;

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 160;

        /// <inheritdoc />
        public override Type TargetType => typeof(Animator);

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var a = (Animator)target;
            writer.Write(LocalVersion);

            string? clipName = a.CurrentClipName;
            writer.Write(clipName != null);              // 是否有活动剪辑
            if (clipName != null) writer.Write(clipName);

            writer.Write(a.Player.Time);
            writer.Write(a.IsPlaying);
            writer.Write(a.IsPaused);
            writer.Write(a.Player.PlaybackSpeed);
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            var a = (Animator)target;
            reader.ReadByte();   // LocalVersion

            bool hasClip = reader.ReadBool();
            string? clipName = hasClip ? reader.ReadString() : null;
            float time = reader.ReadFloat();
            bool isPlaying = reader.ReadBool();
            bool isPaused = reader.ReadBool();
            float playbackSpeed = reader.ReadFloat();

            a.Player.PlaybackSpeed = playbackSpeed;

            if (string.IsNullOrEmpty(clipName))
            {
                a.Stop();
                return;
            }

            if (!a.HasClip(clipName))
            {
                // 剪辑库由骨架提供；缺失通常意味着骨架未注册该剪辑（版本漂移 / 资源缺失）
                context.Warn($"[Save] Animator 找不到剪辑 '{clipName}'，跳过还原（节点 '{a.MountNode?.Name}'）。");
                a.Stop();
                return;
            }

            a.Play(clipName, time);
            if (isPaused) a.Pause();
            else if (!isPlaying) a.Stop();
        }
    }
}
