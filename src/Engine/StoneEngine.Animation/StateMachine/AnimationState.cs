using System;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 动画状态机中的单个状态：一个状态绑定 <see cref="Animator"/> 剪辑库中的一个剪辑名。
    /// 循环方式由剪辑自身的 <c>LoopMode</c> 决定，状态只负责「播哪个剪辑、以多快速率播」。
    /// </summary>
    public sealed class AnimationState
    {
        /// <summary>状态名称（状态机内唯一）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>对应的剪辑名称（需在 <see cref="Animator.Clips"/> 中存在）。</summary>
        public string ClipName { get; set; } = string.Empty;

        /// <summary>播放速率倍率（1 = 原速；状态机每帧写入 <c>Animator.Player.PlaybackSpeed</c>）。</summary>
        public float Speed { get; set; } = 1f;

        /// <summary>进入本状态时是否从头播放剪辑。false 时保留剪辑当前进度（用于「暂停后继续」类状态）。</summary>
        public bool RestartOnEnter { get; set; } = true;

        /// <summary>创建空状态。</summary>
        public AnimationState() { }

        /// <summary>创建绑定指定剪辑的状态。</summary>
        /// <param name="name">状态名称。</param>
        /// <param name="clipName">剪辑名称。</param>
        /// <param name="speed">播放速率倍率。</param>
        public AnimationState(string name, string clipName, float speed = 1f)
        {
            Name = name;
            ClipName = clipName;
            Speed = speed;
        }
    }
}
