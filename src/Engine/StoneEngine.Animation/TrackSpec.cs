using StoneEngine.Core;
using StoneEngine.Nodes;
using System;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>
    /// TrackPlayer 自带的<b>可创作轨道</b>：目标节点 + 属性目标 + 回绕模式 + 关键帧。
    /// <para>
    /// 与 <see cref="AnimTrackDefinition"/>（.anim 内的轨道）的区别：
    /// <list type="bullet">
    /// <item><see cref="AnimTrackDefinition"/> 的目标节点固定为播放器所在节点（由 Animator 驱动）；</item>
    /// <item><see cref="TrackSpec"/> 通过 <see cref="TargetNodePath"/> 可以驱动<b>场景内任意节点</b>
    /// （空 = 自身；否则是场景根开始的 <c>/</c> 分隔路径）。</item>
    /// </list>
    /// 数据随场景资产保存（<see cref="TrackPlayer.Tracks"/>），不依赖 .anim 文件。
    /// </para>
    /// </summary>
    public sealed class TrackSpec
    {
        /// <summary>轨道显示名（仅编辑器用，不参与求值）。</summary>
        [SceneProperty(Category = "Track", Label = "名称", Order = 10)]
        public string Name { get; set; } = "轨道";

        /// <summary>
        /// 目标节点路径：空 = TrackPlayer 所在节点；否则为场景根开始的 <c>/</c> 分隔路径
        /// （如 <c>Player/Weapon</c>）。编辑器提供场景节点下拉，运行时按名字逐段解析。
        /// <para>仅作可读冗余与 Guid 失效时的回退；正常运行优先使用 <see cref="TargetNodeGuid"/>（抗改名/重挂）。</para>
        /// </summary>
        [SceneProperty(Category = "Track", Label = "目标节点", Order = 20)]
        public string TargetNodePath { get; set; } = string.Empty;

        /// <summary>
        /// 目标节点身份（<see cref="StoneEngine.Nodes.Node.Guid"/> 的字符串形式；空 = 自身）。
        /// 用 Guid 而不是仅路径：节点改名/换父级后仍然指向同一对象。
        /// </summary>
        [SceneProperty(Category = "Track", Label = "目标节点 Guid", Order = 21)]
        public string TargetNodeGuid { get; set; } = string.Empty;

        /// <summary>驱动哪个属性（预置 7 个目标，见 <see cref="TrackTargetInfo"/>）。</summary>
        [SceneProperty(Category = "Track", Label = "属性", Order = 30)]
        public TrackTarget Target { get; set; } = TrackTarget.TransformPosition2D;

        /// <summary>轨道自身的时间回绕策略（Clamp / Loop / PingPong）。</summary>
        [SceneProperty(Category = "Track", Label = "回绕", Order = 40)]
        public TrackWrapMode WrapMode { get; set; } = TrackWrapMode.Clamp;

        /// <summary>是否参与播放（false 时不物化、不绑定）。</summary>
        [SceneProperty(Category = "Track", Label = "启用", Order = 50)]
        public bool Enabled { get; set; } = true;

        /// <summary>关键帧（编辑器按时间升序维护；运行时按同一顺序物化）。</summary>
        [SceneProperty(Category = "Track", Label = "关键帧", Order = 60)]
        public List<TrackKeyframeSpec> Keyframes { get; set; } = new List<TrackKeyframeSpec>();

        /// <summary>是否缩放类目标（默认值用 1 而不是 0）。</summary>
        public static bool IsScaleTarget(TrackTarget target)
            => target == TrackTarget.TransformScale2D || target == TrackTarget.SpriteScale;

        /// <summary>把当前定义物化为运行时轨道（运行时与编辑器预览共用同一份转换）。</summary>
        public AnimTrackDefinition BuildDefinition()
        {
            var def = new AnimTrackDefinition { Target = Target, WrapMode = WrapMode };
            if (Keyframes == null) return def;

            // 编辑器可能直接改 Time，不保证升序；物化前排序，避免运行时插值区间错乱。
            var ordered = new List<TrackKeyframeSpec>(Keyframes);
            ordered.Sort(static (a, b) => a.Time.CompareTo(b.Time));
            foreach (var kf in ordered)
            {
                if (kf == null) continue;
                def.AddKeyframe(kf.Time, kf.ToArray(Target), kf.Ease);
            }
            return def;
        }

        /// <summary>按目标类型规范化关键帧分量（补默认值，避免 Color 的 alpha 变 0 / Scale 变 0）。</summary>
        public void NormalizeKeyframes()
        {
            if (Keyframes == null) return;
            foreach (var kf in Keyframes)
                kf?.NormalizeFor(Target);
        }

        /// <summary>
        /// 切换目标属性：把每个关键帧的值改为<b>目标节点当前属性值</b>（保留时间/缓动）。
        /// 这样"位置 → SpriteTint"不会把位置分量（可能几百）留作颜色，避免越界/透明。
        /// </summary>
        public void Retarget(TrackTarget newTarget, Node? targetNode)
        {
            Target = newTarget;
            float[]? current = targetNode != null
                ? TrackBindingFactory.ReadValue(targetNode, newTarget)
                : null;
            if (Keyframes == null) return;
            foreach (var kf in Keyframes)
                kf?.SetArray(newTarget, current);
        }

        /// <summary>按当前轨道求值（用于在播放头处新增关键帧，避免新帧值跳变）。无关键帧返回 null。</summary>
        public float[]? EvaluateAt(float time)
        {
            if (Keyframes == null || Keyframes.Count == 0) return null;
            var def = BuildDefinition();
            var evaluator = TrackBindingFactory.CreateEvaluator(def);
            if (evaluator == null) return null;
            var value = new float[evaluator.Length];
            evaluator.Evaluate(time, value);
            return value;
        }

        public override string ToString()
            => $"{Name} → {TrackTargetInfo.LabelOf(Target)}（{Keyframes?.Count ?? 0} 关键帧）";
    }

    /// <summary>
    /// 一条关键帧：时间 + 最多 4 个分量 + 到下一帧的缓动。
    /// 用四个独立 float 而不是 <c>Vector4</c>/<c>Color</c>，是为了走 <see cref="ScenePropertyAttribute"/>
    /// 的标量白名单（Vector4 不在 Core 的支持类型里），保证能落盘、能被通用编辑器读写。
    /// </summary>
    public sealed class TrackKeyframeSpec
    {
        /// <summary>时间（秒，≥0）。</summary>
        [SceneProperty(Category = "Track", Label = "时间", Order = 10, Min = 0, Step = 0.05)]
        public float Time { get; set; }

        /// <summary>分量 X（Float 目标即完整值；Vector2 为 X；Color 为 R）。</summary>
        [SceneProperty(Category = "Track", Label = "X / R", Order = 20)]
        public float X { get; set; }

        /// <summary>分量 Y（Vector2 的 Y；Color 的 G）。</summary>
        [SceneProperty(Category = "Track", Label = "Y / G", Order = 30)]
        public float Y { get; set; }

        /// <summary>分量 Z（仅 Color 的 B）。</summary>
        [SceneProperty(Category = "Track", Label = "Z / B", Order = 40)]
        public float Z { get; set; }

        /// <summary>分量 W（仅 Color 的 A）。</summary>
        [SceneProperty(Category = "Track", Label = "W / A", Order = 50)]
        public float W { get; set; }

        /// <summary>本帧到下一帧区间的缓动。</summary>
        [SceneProperty(Category = "Track", Label = "缓动", Order = 60)]
        public EaseType Ease { get; set; } = EaseType.Linear;

        /// <summary>按目标类型取有效分量数组（长度 = 1/2/3/4；Color 强制钳制到 0..1）。</summary>
        public float[] ToArray(TrackTarget target)
        {
            var type = TrackTargetInfo.TypeOf(target);
            int len = TrackTargetInfo.ValueLength(type);
            var v = new float[len];
            v[0] = X;
            if (len >= 2) v[1] = Y;
            if (len >= 3) v[2] = Z;
            if (len >= 4) v[3] = W;
            if (type == TrackValueType.Color)
            {
                ClampColorComponents(v);
            }
            return v;
        }

        /// <summary>
        /// 从任意分量数组写入（用于"以节点当前值为默认"和切目标）。
        /// <paramref name="value"/> 为 null 时按目标类型给安全默认（Color=白、Scale=1、其余 0）。
        /// </summary>
        public void SetArray(TrackTarget target, float[]? value)
        {
            if (value == null || value.Length == 0)
            {
                NormalizeFor(target);
                return;
            }
            X = value.Length > 0 ? value[0] : 0f;
            Y = value.Length > 1 ? value[1] : 0f;
            Z = value.Length > 2 ? value[2] : 0f;
            W = value.Length > 3 ? value[3] : 0f;

            switch (TrackTargetInfo.TypeOf(target))
            {
                case TrackValueType.Float:
                    Y = 0f; Z = 0f; W = 0f;
                    break;
                case TrackValueType.Vector2:
                    Z = 0f; W = 0f;
                    break;
                case TrackValueType.Vector3:
                    W = 0f;
                    break;
                case TrackValueType.Color:
                {
                    var arr = new[] { X, Y, Z, W };
                    ClampColorComponents(arr);
                    X = arr[0]; Y = arr[1]; Z = arr[2]; W = arr[3];
                    break;
                }
            }
        }

        /// <summary>以目标节点当前属性值创建关键帧（组件缺失时退回安全默认）。</summary>
        public static TrackKeyframeSpec CreateFromNode(Node? node, TrackTarget target, float time)
        {
            var kf = new TrackKeyframeSpec { Time = Math.Max(0f, time) };
            float[]? value = node != null ? TrackBindingFactory.ReadValue(node, target) : null;
            kf.SetArray(target, value);
            return kf;
        }

        /// <summary>按目标类型补齐/裁剪分量（切换属性时调用；Color 会钳制并把越界值修为不透明）。</summary>
        public void NormalizeFor(TrackTarget target)
        {
            var type = TrackTargetInfo.TypeOf(target);
            switch (type)
            {
                case TrackValueType.Float:
                    Y = 0f; Z = 0f; W = 0f;
                    break;
                case TrackValueType.Vector2:
                    Z = 0f; W = 0f;
                    if (TrackSpec.IsScaleTarget(target) && X == 0f && Y == 0f) { X = 1f; Y = 1f; }
                    break;
                case TrackValueType.Vector3:
                    W = 0f;
                    break;
                case TrackValueType.Vector4:
                    break;
                case TrackValueType.Color:
                    if (X == 0f && Y == 0f && Z == 0f && W == 0f)
                    {
                        X = 1f; Y = 1f; Z = 1f; W = 1f;
                    }
                    else
                    {
                        var arr = new[] { X, Y, Z, W };
                        ClampColorComponents(arr);
                        X = arr[0]; Y = arr[1]; Z = arr[2]; W = arr[3];
                    }
                    break;
            }
        }

        /// <summary>
        /// Color 分量钳制：RGB 到 0..1；alpha 到 0..1。
        /// 历史坏数据（RGB &gt;1 或 alpha &lt;0）若 alpha 已被钳到 0，则修成 1，
        /// 避免"默认值导致节点直接透明消失"（显式 rgba(...,0) 的淡出仍保留）。
        /// </summary>
        private static void ClampColorComponents(float[] v)
        {
            bool invalid = v[0] > 1f || v[1] > 1f || v[2] > 1f || v[3] < 0f;
            v[0] = Math.Clamp(v[0], 0f, 1f);
            v[1] = Math.Clamp(v[1], 0f, 1f);
            v[2] = Math.Clamp(v[2], 0f, 1f);
            v[3] = Math.Clamp(v[3], 0f, 1f);
            if (invalid && v[3] <= 0f) v[3] = 1f;
        }

        /// <summary>按目标类型创建一个合理的默认关键帧（Scale=1，Tint=白，其余 0）。</summary>
        public static TrackKeyframeSpec CreateDefault(TrackTarget target, float time)
        {
            var kf = new TrackKeyframeSpec { Time = Math.Max(0f, time) };
            var type = TrackTargetInfo.TypeOf(target);
            if (type == TrackValueType.Color)
            {
                kf.X = 1f; kf.Y = 1f; kf.Z = 1f; kf.W = 1f;
            }
            else if (type == TrackValueType.Vector2 && TrackSpec.IsScaleTarget(target))
            {
                kf.X = 1f; kf.Y = 1f;
            }
            return kf;
        }

        public override string ToString()
            => $"{Time:0.###}s [{X:0.###},{Y:0.###},{Z:0.###},{W:0.###}] {Ease}";
    }
}
