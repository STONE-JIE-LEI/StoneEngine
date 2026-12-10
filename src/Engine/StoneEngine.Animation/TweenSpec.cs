using StoneEngine.Core;
using Microsoft.Xna.Framework;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 可由场景资产（检查器）创作的补间通道。
    /// <para>
    /// 新创作优先使用<b>类型化通道</b>：<see cref="Position"/> / <see cref="Scale"/> 对应 Vector2，
    /// 一条补间同时驱动 X/Y；<see cref="Rotation2D"/> / <see cref="SpriteOpacity"/> /
    /// <see cref="SpriteRotation"/> 对应 float。
    /// </para>
    /// <para>
    /// <see cref="PositionX"/> / <see cref="PositionY"/> / <see cref="ScaleX"/> / <see cref="ScaleY"/>
    /// 是旧版单分量通道，仅为旧场景 JSON 兼容保留，<b>不再出现在检查器通道下拉</b>。
    /// </para>
    /// </summary>
    public enum TweenChannel
    {
        /// <summary>节点本地位置（Vector2，世界单位；同时写入 X/Y）。</summary>
        Position,

        /// <summary>节点本地绕 Z 轴旋转（float 弧度；与 Transform.SetRotation2D 同单位）。</summary>
        Rotation2D,

        /// <summary>节点本地缩放（Vector2；同时写入 X/Y）。</summary>
        Scale,

        /// <summary>同节点 Sprite 的不透明度（float 0~1；无 Sprite 时该条告警跳过）。</summary>
        SpriteOpacity,

        /// <summary>同节点 Sprite 的旋转（float 弧度；无 Sprite 时该条告警跳过）。</summary>
        SpriteRotation,

        // ===== 旧版单分量通道：兼容旧场景，检查器隐藏 =====

        /// <summary>【旧】节点本地位置 X。请改用 <see cref="Position"/>。</summary>
        PositionX,

        /// <summary>【旧】节点本地位置 Y。请改用 <see cref="Position"/>。</summary>
        PositionY,

        /// <summary>【旧】节点本地缩放 X。请改用 <see cref="Scale"/>。</summary>
        ScaleX,

        /// <summary>【旧】节点本地缩放 Y。请改用 <see cref="Scale"/>。</summary>
        ScaleY,
    }

    /// <summary>
    /// 一条补间的可序列化定义（场景资产 → 运行时 <see cref="Tween{T}"/>）。
    /// <para>
    /// 语义与 <see cref="Tween{T}"/> 对齐：<see cref="To"/> 必填；<see cref="UseCurrentAsStart"/> 为 true 时
    /// 起播瞬间读取目标属性的当前值作为起点（"从当前值到 To"），否则先写入 <see cref="From"/> 再起播。
    /// </para>
    /// <para>
    /// 该类型只承载数据，不持有任何运行时对象；每个 <see cref="TweenComponent"/> 在播放时按列表物化。
    /// 嵌套成员全部带 <see cref="ScenePropertyAttribute"/>，并实现 <see cref="IScenePropertyInlineEditable"/>
    /// ⇒ 检查器的「补间列表」可直接展开每个元素编辑字段（无需专用面板）。
    /// </para>
    /// </summary>
    public sealed class TweenSpec : IScenePropertyInlineEditable
    {
        /// <summary>检查器可选的通道（旧版单分量通道不进入下拉）。</summary>
        public static readonly IReadOnlyList<TweenChannel> EditableChannels = new[]
        {
            TweenChannel.Position,
            TweenChannel.Rotation2D,
            TweenChannel.Scale,
            TweenChannel.SpriteOpacity,
            TweenChannel.SpriteRotation,
        };

        /// <summary>该通道是否使用 Vector2 值（Position / Scale）。</summary>
        public static bool IsVectorChannel(TweenChannel channel)
            => channel == TweenChannel.Position || channel == TweenChannel.Scale;

        /// <summary>通道显示名（检查器下拉/列表）。</summary>
        public static string LabelOf(TweenChannel channel) => channel switch
        {
            TweenChannel.Position => "位置（Vector2）",
            TweenChannel.Rotation2D => "旋转（float）",
            TweenChannel.Scale => "缩放（Vector2）",
            TweenChannel.SpriteOpacity => "Sprite 不透明度（float）",
            TweenChannel.SpriteRotation => "Sprite 旋转（float）",
            TweenChannel.PositionX => "位置 X（旧）",
            TweenChannel.PositionY => "位置 Y（旧）",
            TweenChannel.ScaleX => "缩放 X（旧）",
            TweenChannel.ScaleY => "缩放 Y（旧）",
            _ => channel.ToString(),
        };

        /// <summary>当前通道是否使用 <see cref="FromVector"/> / <see cref="ToVector"/>。</summary>
        public bool UsesVectorValue => IsVectorChannel(Channel);

        /// <summary>补间通道（决定读写的目标属性）。</summary>
        [SceneProperty(Category = "Tween", Label = "通道", Order = 10)]
        public TweenChannel Channel { get; set; } = TweenChannel.Position;

        /// <summary>
        /// 是否以"起播时的当前值"为起点（默认 true）。
        /// <para>false 时先写入 <see cref="From"/>，再起播；适合"从固定 A 到 B"的确定性动画。</para>
        /// </summary>
        [SceneProperty(Category = "Tween", Label = "从当前值开始", Order = 20)]
        public bool UseCurrentAsStart { get; set; } = true;

        /// <summary>固定起点（float 通道；仅 <see cref="UseCurrentAsStart"/> = false 时生效）。</summary>
        [SceneProperty(Category = "Tween", Label = "起点（float）", Order = 21)]
        public float From { get; set; }

        /// <summary>终点值（float 通道，必填）。</summary>
        [SceneProperty(Category = "Tween", Label = "终点（float）", Order = 30)]
        public float To { get; set; }

        /// <summary>固定起点（Vector2 通道：Position / Scale；仅 <see cref="UseCurrentAsStart"/> = false 时生效）。</summary>
        [SceneProperty(Category = "Tween", Label = "起点（Vector2）", Order = 22)]
        public Vector2 FromVector { get; set; }

        /// <summary>终点值（Vector2 通道：Position / Scale，必填）。</summary>
        [SceneProperty(Category = "Tween", Label = "终点（Vector2）", Order = 31)]
        public Vector2 ToVector { get; set; }

        /// <summary>时长（秒）。0 = 起播即到终点。</summary>
        [SceneProperty(Category = "Tween", Label = "时长", Order = 40, Min = 0, Max = 600, Step = 0.05)]
        public float Duration { get; set; } = 1f;

        /// <summary>起播延时（秒）。延时期间不写入任何值。</summary>
        [SceneProperty(Category = "Tween", Label = "延时", Order = 50, Min = 0, Max = 600, Step = 0.05)]
        public float Delay { get; set; }

        /// <summary>缓动曲线。</summary>
        [SceneProperty(Category = "Tween", Label = "缓动", Order = 60)]
        public EaseType Ease { get; set; } = EaseType.Linear;

        /// <summary>循环模式（None / Loop / Yoyo）。</summary>
        [SceneProperty(Category = "Tween", Label = "循环", Order = 70)]
        public TweenLoopMode LoopMode { get; set; } = TweenLoopMode.None;

        /// <summary>
        /// 循环重复次数（仅 Loop/Yoyo 生效）：-1 = 无限，0 = 只播一次，N = 首播后再重复 N 次。
        /// </summary>
        [SceneProperty(Category = "Tween", Label = "重复次数", Order = 80, Min = -1, Max = 9999, Step = 1)]
        public int RepeatCount { get; set; }

        /// <summary>是否启用该条补间（false 时不物化、不参与播放）。</summary>
        [SceneProperty(Category = "Tween", Label = "启用", Order = 90)]
        public bool Enabled { get; set; } = true;
    }
}
