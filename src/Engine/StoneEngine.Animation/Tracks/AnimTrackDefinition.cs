using System;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>
    /// <b>预置轨道目标</b>（与 <see cref="TrackBinders"/> 的 7 个工厂一一对应；JSON 令牌见
    /// <see cref="TrackTargetInfo.JsonToken"/>）。通用「组件类型.属性名」反射寻址为未来扩展。
    /// </summary>
    public enum TrackTarget
    {
        /// <summary>Transform 2D 位置（Vector2）。</summary>
        TransformPosition2D,
        /// <summary>Transform 2D 旋转（float 弧度）。</summary>
        TransformRotation2D,
        /// <summary>Transform 2D 缩放（Vector2）。</summary>
        TransformScale2D,
        /// <summary>Sprite 自身位置（Vector2；不影响 Transform）。</summary>
        SpritePosition,
        /// <summary>Sprite 旋转（float 弧度）。</summary>
        SpriteRotation,
        /// <summary>Sprite 缩放（Vector2）。</summary>
        SpriteScale,
        /// <summary>Sprite 颜色 tint（Color，0..1 归一）。</summary>
        SpriteTint,
    }

    /// <summary>轨道值类型（决定分量数与编辑器控件；与引擎通用数值类型一一对应）。</summary>
    public enum TrackValueType { Float, Vector2, Vector3, Vector4, Color }

    /// <summary>轨道目标的元数据（类型 / JSON 令牌 / 解析 / 显示名）。</summary>
    public static class TrackTargetInfo
    {
        /// <summary>全部目标（下拉数据源）。</summary>
        public static readonly IReadOnlyList<TrackTarget> All =
            (TrackTarget[])Enum.GetValues(typeof(TrackTarget));

        /// <summary>目标的取值类型。</summary>
        public static TrackValueType TypeOf(TrackTarget target) => target switch
        {
            TrackTarget.TransformPosition2D or TrackTarget.TransformScale2D
                or TrackTarget.SpritePosition or TrackTarget.SpriteScale => TrackValueType.Vector2,
            TrackTarget.TransformRotation2D or TrackTarget.SpriteRotation => TrackValueType.Float,
            TrackTarget.SpriteTint => TrackValueType.Color,
            _ => TrackValueType.Float,
        };

        /// <summary>值类型的分量数（Float=1 / Vector2=2 / Vector3=3 / Vector4=Color=4）。</summary>
        public static int ValueLength(TrackValueType type) => type switch
        {
            TrackValueType.Vector2 => 2,
            TrackValueType.Vector3 => 3,
            TrackValueType.Vector4 or TrackValueType.Color => 4,
            _ => 1,
        };

        /// <summary>JSON 令牌（.anim 的 tracks[].target 落盘值）。</summary>
        public static string JsonToken(TrackTarget target) => target switch
        {
            TrackTarget.TransformPosition2D => "transform.position2d",
            TrackTarget.TransformRotation2D => "transform.rotation2d",
            TrackTarget.TransformScale2D => "transform.scale2d",
            TrackTarget.SpritePosition => "sprite.position",
            TrackTarget.SpriteRotation => "sprite.rotation",
            TrackTarget.SpriteScale => "sprite.scale",
            TrackTarget.SpriteTint => "sprite.tint",
            _ => target.ToString().ToLowerInvariant(),
        };

        /// <summary>解析 JSON 令牌（忽略大小写；同时接受枚举名以便手写）。</summary>
        public static bool TryParseTarget(string? token, out TrackTarget target)
        {
            target = default;
            if (string.IsNullOrWhiteSpace(token)) return false;
            foreach (var t in All)
            {
                if (string.Equals(JsonToken(t), token, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t.ToString(), token, StringComparison.OrdinalIgnoreCase))
                {
                    target = t;
                    return true;
                }
            }
            return false;
        }

        /// <summary>编辑器显示名。</summary>
        public static string LabelOf(TrackTarget target) => target switch
        {
            TrackTarget.TransformPosition2D => "节点位置 (Transform 2D)",
            TrackTarget.TransformRotation2D => "节点旋转 (Transform 2D)",
            TrackTarget.TransformScale2D => "节点缩放 (Transform 2D)",
            TrackTarget.SpritePosition => "精灵位置 (Sprite)",
            TrackTarget.SpriteRotation => "精灵旋转 (Sprite)",
            TrackTarget.SpriteScale => "精灵缩放 (Sprite)",
            TrackTarget.SpriteTint => "精灵颜色 (Sprite Tint)",
            _ => target.ToString(),
        };
    }

    /// <summary>轨道关键帧定义（可编辑；值按分量存储——Float=1 / Vector2=2 / Color=4）。</summary>
    public sealed class AnimKeyframeDefinition
    {
        /// <summary>时间（秒）。</summary>
        public float Time { get; set; }

        /// <summary>本帧到下一帧区间的缓动（<see cref="EaseType"/>，33 项）。</summary>
        public EaseType Ease { get; set; } = EaseType.Linear;

        /// <summary>值分量（长度由目标类型的 <see cref="TrackTargetInfo.ValueLength"/> 决定）。</summary>
        public float[] Value { get; set; } = Array.Empty<float>();

        public AnimKeyframeDefinition() { }

        public AnimKeyframeDefinition(float time, float[] value, EaseType ease = EaseType.Linear)
        {
            Time = time;
            Value = value ?? Array.Empty<float>();
            Ease = ease;
        }

        public override string ToString() => $"{Time:0.###}s [{string.Join(",", Value)}] {Ease}";
    }

    /// <summary>
    /// <b>属性轨道定义</b>（.anim 的 tracks[] 条目，可编辑）：
    /// 目标 + 回绕模式 + 关键帧列表。<b>物化为运行时 <see cref="Track{T}"/> 由 <c>TrackBindingFactory</c> 负责</b>。
    /// </summary>
    public sealed class AnimTrackDefinition
    {
        /// <summary>目标（决定绑定工厂与值类型）。</summary>
        public TrackTarget Target { get; set; }

        /// <summary>回绕模式（轨道自身的时间归一策略）。</summary>
        public TrackWrapMode WrapMode { get; set; } = TrackWrapMode.Clamp;

        /// <summary>关键帧（编辑器负责按时间升序维护）。</summary>
        public List<AnimKeyframeDefinition> Keyframes { get; } = new();

        /// <summary>取值类型（由目标推导）。</summary>
        public TrackValueType ValueType => TrackTargetInfo.TypeOf(Target);

        /// <summary>值分量数。</summary>
        public int ValueLength => TrackTargetInfo.ValueLength(ValueType);

        /// <summary>轨道时长（末帧时间；无关键帧为 0）。</summary>
        public float Duration => Keyframes.Count > 0 ? Keyframes[^1].Time : 0f;

        /// <summary>
        /// 添加关键帧（同时间 ±1e-5 覆盖，与 <see cref="Track{T}.AddKeyframe"/> 语义一致；自动保持升序）。
        /// </summary>
        public AnimKeyframeDefinition AddKeyframe(float time, float[] value, EaseType ease = EaseType.Linear)
        {
            for (int i = 0; i < Keyframes.Count; i++)
            {
                if (Math.Abs(Keyframes[i].Time - time) < 1e-5f)
                {
                    Keyframes[i].Value = value ?? Array.Empty<float>();
                    Keyframes[i].Ease = ease;
                    return Keyframes[i];
                }
                if (Keyframes[i].Time > time)
                {
                    var kf = new AnimKeyframeDefinition(time, value, ease);
                    Keyframes.Insert(i, kf);
                    return kf;
                }
            }
            var tail = new AnimKeyframeDefinition(time, value, ease);
            Keyframes.Add(tail);
            return tail;
        }

        /// <summary>按时间升序重排（外部直接改 Time 后调用）。</summary>
        public void SortKeyframes() => Keyframes.Sort(static (a, b) => a.Time.CompareTo(b.Time));

        public override string ToString()
            => $"{TrackTargetInfo.LabelOf(Target)} ({Keyframes.Count} 关键帧, {Duration:0.###}s, {WrapMode})";
    }
}
