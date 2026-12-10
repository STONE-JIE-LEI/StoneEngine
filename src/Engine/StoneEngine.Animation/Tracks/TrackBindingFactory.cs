using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Nodes;
using StoneEngine.Rendering.Sprites;
using System;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>
    /// <b>轨道定义 → 运行时 Track&lt;T&gt; + TrackBinders 绑定的桥</b>（运行时装载与编辑器预览共用）。
    /// <para>
    /// 职责：把可序列化的 <see cref="AnimTrackDefinition"/>（float[] 分量值）物化为类型化
    /// <see cref="Track{T}"/>（含 WrapMode 与逐帧 Ease），再经 <see cref="TrackBinders"/> 的预置工厂
    /// 绑定到节点上的 Transform / Sprite；目标组件缺失（如 Sprite 系目标但节点无 Sprite）时
    /// <b>告警并跳过，不抛</b>。
    /// </para>
    /// </summary>
    public static class TrackBindingFactory
    {
        /// <summary>
        /// 物化一条轨道并绑定到 <paramref name="player"/>。
        /// 返回 false 表示目标不可用（组件缺失 / 值分量不符），已写入 warnings。
        /// </summary>
        public static bool Bind(Node node, TrackPlayer player, AnimTrackDefinition def, List<string>? warnings = null)
        {
            if (node == null || player == null || def == null) return false;

            switch (def.Target)
            {
                // ====== Transform 2D（节点恒有 Transform，无需存在性检查）======
                case TrackTarget.TransformPosition2D:
                {
                    var track = BuildTrack<Vector2>(def, v => new Vector2(v[0], v[1]), warnings);
                    if (track == null) return false;
                    player.AddBinding(TrackBinders.Position2D(node.Transform, track));
                    return true;
                }
                case TrackTarget.TransformRotation2D:
                {
                    var track = BuildTrack<float>(def, v => v[0], warnings);
                    if (track == null) return false;
                    player.AddBinding(TrackBinders.Rotation2D(node.Transform, track));
                    return true;
                }
                case TrackTarget.TransformScale2D:
                {
                    var track = BuildTrack<Vector2>(def, v => new Vector2(v[0], v[1]), warnings);
                    if (track == null) return false;
                    player.AddBinding(TrackBinders.Scale2D(node.Transform, track));
                    return true;
                }

                // ====== Sprite（需同节点 Sprite 组件，缺失则告警跳过）======
                case TrackTarget.SpritePosition:
                case TrackTarget.SpriteRotation:
                case TrackTarget.SpriteScale:
                case TrackTarget.SpriteTint:
                {
                    var sprite = node.GetComponent<Sprite>();
                    if (sprite == null)
                    {
                        warnings?.Add($"[Anim] 轨道「{TrackTargetInfo.LabelOf(def.Target)}」跳过：" +
                            "节点上没有 Sprite 组件（无法绑定）。");
                        return false;
                    }
                    switch (def.Target)
                    {
                        case TrackTarget.SpritePosition:
                        {
                            var track = BuildTrack<Vector2>(def, v => new Vector2(v[0], v[1]), warnings);
                            if (track == null) return false;
                            player.AddBinding(TrackBinders.SpritePosition(sprite, track));
                            return true;
                        }
                        case TrackTarget.SpriteRotation:
                        {
                            var track = BuildTrack<float>(def, v => v[0], warnings);
                            if (track == null) return false;
                            player.AddBinding(TrackBinders.SpriteRotation(sprite, track));
                            return true;
                        }
                        case TrackTarget.SpriteScale:
                        {
                            var track = BuildTrack<Vector2>(def, v => new Vector2(v[0], v[1]), warnings);
                            if (track == null) return false;
                            player.AddBinding(TrackBinders.SpriteScale(sprite, track));
                            return true;
                        }
                        default: // SpriteTint
                        {
                            var track = BuildTrack<Color>(def, ToColor, warnings);
                            if (track == null) return false;
                            player.AddBinding(TrackBinders.Tint(sprite, track));
                            return true;
                        }
                    }
                }

                default:
                    warnings?.Add($"[Anim] 未知轨道目标 {def.Target}，已跳过。");
                    return false;
            }
        }

        /// <summary>
        /// <b>非泛型轨道求值门面</b>（编辑器预览 / 只读采样用）：
        /// 把定义物化为内部 <see cref="Track{T}"/>（复用 <see cref="BuildTrack{T}"/>，避免与运行时逻辑漂移），
        /// 求值结果按分量写入外部缓冲（<b>无每帧分配</b>）。
        /// </summary>
        public interface ITrackEvaluator
        {
            /// <summary>值分量数（Float=1 / Vector2=2 / Color=4）。</summary>
            int Length { get; }

            /// <summary>轨道时长（末帧时间；秒）。</summary>
            float Duration { get; }

            /// <summary>按时间求值并写入 <paramref name="into"/>（长度须 ≥ <see cref="Length"/>）。</summary>
            void Evaluate(float time, float[] into);
        }

        /// <summary>
        /// 由轨道定义创建求值器（<b>只求值不绑定</b>）；定义不可用（值分量不符）时返回 null。
        /// </summary>
        public static ITrackEvaluator? CreateEvaluator(AnimTrackDefinition def)
        {
            if (def == null) return null;
            switch (def.ValueType)
            {
                case TrackValueType.Vector2:
                {
                    var track = BuildTrack<Vector2>(def, v => new Vector2(v[0], v[1]), null);
                    return track == null ? null : new Evaluator<Vector2>(track, static (in Vector2 v, float[] into) =>
                    {
                        into[0] = v.X;
                        into[1] = v.Y;
                    });
                }
                case TrackValueType.Vector3:
                {
                    var track = BuildTrack<Vector3>(def, v => new Vector3(v[0], v[1], v[2]), null);
                    return track == null ? null : new Evaluator<Vector3>(track, static (in Vector3 v, float[] into) =>
                    {
                        into[0] = v.X;
                        into[1] = v.Y;
                        into[2] = v.Z;
                    });
                }
                case TrackValueType.Vector4:
                {
                    var track = BuildTrack<Vector4>(def, v => new Vector4(v[0], v[1], v[2], v[3]), null);
                    return track == null ? null : new Evaluator<Vector4>(track, static (in Vector4 v, float[] into) =>
                    {
                        into[0] = v.X;
                        into[1] = v.Y;
                        into[2] = v.Z;
                        into[3] = v.W;
                    });
                }
                case TrackValueType.Color:
                {
                    var track = BuildTrack<Color>(def, ToColor, null);
                    return track == null ? null : new Evaluator<Color>(track, static (in Color c, float[] into) =>
                    {
                        into[0] = c.R / 255f;
                        into[1] = c.G / 255f;
                        into[2] = c.B / 255f;
                        into[3] = c.A / 255f;
                    });
                }
                default:
                {
                    var track = BuildTrack<float>(def, v => v[0], null);
                    return track == null ? null : new Evaluator<float>(track, static (in float f, float[] into) => into[0] = f);
                }
            }
        }

        /// <summary>泛型求值器适配（把 <see cref="Track{T}"/> 的结果摊平成 float[] 分量）。</summary>
        private sealed class Evaluator<T> : ITrackEvaluator
        {
            private readonly Track<T> _track;
            private readonly WriteComponents _write;

            public delegate void WriteComponents(in T value, float[] into);

            public Evaluator(Track<T> track, WriteComponents write)
            {
                _track = track;
                _write = write;
            }

            public int Length => TrackTargetInfo.ValueLength(ValueTypeOf);

            public float Duration => _track.Duration;

            public void Evaluate(float time, float[] into) => _write(_track.Evaluate(time), into);

            /// <summary>由泛型参数推导值类型（仅用于 Length 计算）。</summary>
            private static TrackValueType ValueTypeOf =>
                typeof(T) == typeof(Vector2) ? TrackValueType.Vector2
                : typeof(T) == typeof(Vector3) ? TrackValueType.Vector3
                : typeof(T) == typeof(Vector4) ? TrackValueType.Vector4
                : typeof(T) == typeof(Color) ? TrackValueType.Color
                : TrackValueType.Float;
        }

        /// <summary>
        /// 把 0..1 归一颜色分量打包为 ImGui 颜色（<b>IM_COL32 = 0xAABBGGRR</b>，R 在低字节）；
        /// 供预览区 tint 应用（与 .anim 的 Color 0..1 表示一致）。
        /// </summary>
        public static uint PackTint(float r, float g, float b, float a)
        {
            uint R = (uint)(Math.Clamp(r, 0f, 1f) * 255f + 0.5f);
            uint G = (uint)(Math.Clamp(g, 0f, 1f) * 255f + 0.5f);
            uint B = (uint)(Math.Clamp(b, 0f, 1f) * 255f + 0.5f);
            uint A = (uint)(Math.Clamp(a, 0f, 1f) * 255f + 0.5f);
            return (A << 24) | (B << 16) | (G << 8) | R;
        }

        /// <summary>构造类型化轨道（WrapMode + 逐帧值/缓动）；值分量不符时告警并返回 null。</summary>
        private static Track<T>? BuildTrack<T>(AnimTrackDefinition def,
            Func<float[], T> convert, List<string>? warnings)
        {
            int expect = TrackTargetInfo.ValueLength(TrackTargetInfo.TypeOf(def.Target));
            var track = new Track<T> { WrapMode = def.WrapMode };
            int i = 0;
            foreach (var kf in def.Keyframes)
            {
                if (kf.Value == null || kf.Value.Length != expect)
                {
                    warnings?.Add($"[Anim] 轨道「{TrackTargetInfo.LabelOf(def.Target)}」关键帧[{i}] " +
                        $"值分量 {kf.Value?.Length ?? 0} 不符（需 {expect}），已跳过该帧。");
                    i++;
                    continue;
                }
                track.AddKeyframe(kf.Time, convert(kf.Value), kf.Ease);
                i++;
            }
            return track;
        }

        /// <summary>Color 分量 → XNA Color（先钳制 0..1；历史越界数据 alpha 被钳到 0 时修为 1）。</summary>
        private static Color ToColor(float[] v)
        {
            bool invalid = v[0] > 1f || v[1] > 1f || v[2] > 1f || v[3] < 0f;
            float r = Math.Clamp(v[0], 0f, 1f);
            float g = Math.Clamp(v[1], 0f, 1f);
            float b = Math.Clamp(v[2], 0f, 1f);
            float a = Math.Clamp(v[3], 0f, 1f);
            if (invalid && a <= 0f) a = 1f;
            return new Color(r, g, b, a);
        }

        /// <summary>
        /// 把一组分量值<b>直接写入</b>目标节点属性（不做时间求值/绑定）。
        /// 供编辑器预览按当前时间采样后应用、渲染前/后快照恢复使用；目标组件缺失返回 false。
        /// </summary>
        public static bool ApplyValue(Node node, TrackTarget target, float[] value)
        {
            if (node == null || value == null) return false;
            switch (target)
            {
                case TrackTarget.TransformPosition2D:
                    if (value.Length < 2) return false;
                    node.Transform.SetPosition2D(value[0], value[1]);
                    return true;
                case TrackTarget.TransformRotation2D:
                    if (value.Length < 1) return false;
                    node.Transform.SetRotation2D(value[0]);
                    return true;
                case TrackTarget.TransformScale2D:
                    if (value.Length < 2) return false;
                    node.Transform.SetScale2D(value[0], value[1]);
                    return true;
                case TrackTarget.SpritePosition:
                {
                    var s = node.GetComponent<Sprite>();
                    if (s == null || value.Length < 2) return false;
                    s.Position = new Vector2(value[0], value[1]);
                    return true;
                }
                case TrackTarget.SpriteRotation:
                {
                    var s = node.GetComponent<Sprite>();
                    if (s == null || value.Length < 1) return false;
                    s.Rotation = value[0];
                    return true;
                }
                case TrackTarget.SpriteScale:
                {
                    var s = node.GetComponent<Sprite>();
                    if (s == null || value.Length < 2) return false;
                    s.Scale = new Vector2(value[0], value[1]);
                    return true;
                }
                case TrackTarget.SpriteTint:
                {
                    var s = node.GetComponent<Sprite>();
                    if (s == null || value.Length < 4) return false;
                    s.Color = ToColor(value);
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>
        /// 读取节点上目标属性的<b>当前实时值</b>（供编辑器「记录当前值」）；
        /// 目标不可读（如无 Sprite）返回 null。
        /// </summary>
        public static float[]? ReadValue(Node node, TrackTarget target)
        {
            if (node == null) return null;
            switch (target)
            {
                case TrackTarget.TransformPosition2D:
                {
                    var p = node.Transform.GetPosition2D();
                    return new[] { p.X, p.Y };
                }
                case TrackTarget.TransformRotation2D:
                    return new[] { node.Transform.GetRotation2D() };
                case TrackTarget.TransformScale2D:
                {
                    var sc = node.Transform.Scale;
                    return new[] { sc.X, sc.Y };
                }
                case TrackTarget.SpritePosition:
                {
                    var s = node.GetComponent<Sprite>();
                    return s == null ? null : new[] { s.Position.X, s.Position.Y };
                }
                case TrackTarget.SpriteRotation:
                {
                    var s = node.GetComponent<Sprite>();
                    return s == null ? null : new[] { s.Rotation };
                }
                case TrackTarget.SpriteScale:
                {
                    var s = node.GetComponent<Sprite>();
                    return s == null ? null : new[] { s.Scale.X, s.Scale.Y };
                }
                case TrackTarget.SpriteTint:
                {
                    var s = node.GetComponent<Sprite>();
                    // Color 归一 0..1（与 .anim 落盘表示一致）
                    return s == null ? null : new[] { s.Color.R / 255f, s.Color.G / 255f, s.Color.B / 255f, s.Color.A / 255f };
                }
                default:
                    return null;
            }
        }
    }
}
