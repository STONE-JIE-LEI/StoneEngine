using System;

namespace StoneEngine.Animation
{
    /// <summary>
    /// <b>动画剪辑宿主</b>（P3b）：状态机（<see cref="AnimationStateMachineComponent"/>）驱动一个「会播放命名剪辑」的组件时
    /// 所需的<b>最小宿主契约</b>。<see cref="Animator"/>（.anim 帧动画）与
    /// <c>StoneEngine.Skeletal.SkeletonRenderer</c>（.skel 骨骼动画）都实现本接口，状态机对二者一视同仁。
    /// <para>
    /// 语义对齐既有 <see cref="Animator"/>（零回归）：<see cref="NormalizedTime"/> = 当前剪辑内归一化进度 [0,1]；
    /// <see cref="PlaybackSpeed"/> 写当前播放速率；事件只来自「当前/入场剪辑」而不来自淡出中的出场剪辑。
    /// </para>
    /// </summary>
    public interface IAnimationClipHost
    {
        /// <summary>当前正在播放的剪辑名；未播放为 null。</summary>
        string? CurrentClipName { get; }

        /// <summary>是否正在播放（非暂停、非已结束）。</summary>
        bool IsPlaying { get; }

        /// <summary>当前剪辑内归一化进度 [0,1]（循环时取当前圈）；无剪辑/时长 0 → 0。</summary>
        float NormalizedTime { get; }

        /// <summary>是否正处于交叉淡化中（出场剪辑尚未退场完成）。</summary>
        bool IsFading { get; }

        /// <summary>宿主当前是否可播放剪辑（例如 SkeletonRenderer 尚未绑定 SkeletonData 时为 false；Animator 恒 true）。</summary>
        bool IsReady { get; }

        /// <summary>剪辑库/骨骼数据中是否存在指定剪辑。</summary>
        bool HasClip(string clipName);

        /// <summary>当前播放速率倍率（读/写）；状态机每帧写入当前状态的 <c>Speed</c>。</summary>
        float PlaybackSpeed { get; set; }

        /// <summary>从头播放指定剪辑（循环策略由宿主决定：Animator 用剪辑自身 LoopMode；SkeletonRenderer 用 .Loop 属性）。</summary>
        void Play(string clipName);

        /// <summary>在 <paramref name="fadeDuration"/> 秒内交叉淡化到指定剪辑；≤0 或未在播放时退化为立即切换。</summary>
        void CrossFade(string clipName, float fadeDuration);

        /// <summary>把当前剪辑时间定位到 <paramref name="seconds"/>（不触发事件；供时间恢复/调试；状态机常规播放不调用）。</summary>
        void Seek(float seconds);

        /// <summary>剪辑开始（首次播放 / 重播 / 交叉淡化入场，含同名重播）；参数 = 剪辑名。</summary>
        event Action<string>? ClipStarted;

        /// <summary>非循环剪辑播放到末尾（Once / ClampForever 语义）；参数 = 剪辑名。</summary>
        event Action<string>? ClipCompleted;

        /// <summary>循环剪辑完成一圈（或 PingPong 回到起点）；参数 = 剪辑名。</summary>
        event Action<string>? ClipLoopCompleted;

        /// <summary>命名动画事件被跨越；参数 = 所属剪辑名, 事件（Name 即事件键）。</summary>
        event Action<string, AnimationEvent>? ClipEventTriggered;
    }
}
