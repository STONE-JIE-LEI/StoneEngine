using System;
using System.Collections.Generic;

namespace StoneEngine.Skeletal
{
    /// <summary>槽颜色时间轴种类：P2-C1 light 为 rgba/rgb/alpha；P3a dark 为 rgb2（仅 RGB）/rgba2（绝对四通道）。</summary>
    public enum SlotColorKind
    {
        Rgba = 0,
        Rgb = 1,
        Alpha = 2,
        Rgb2 = 3,
        Rgba2 = 4,
    }

    /// <summary>
    /// 槽颜色时间轴（P2-C1；绝对色，非 setup 相对）：0..1 分量，段内组件线性/stepped/Bezier（同一 progress）。
    /// t≤首帧取首值、t≥末帧取末值。写入 Slot.Color；字节 = floor(clamp(v,0,1)*255+0.5)。
    /// </summary>
    public sealed class SlotColorTimeline : SkeletonTimeline
    {
        private readonly double[] _times;
        private readonly float[] _values; // 每 key: 4(rgba)/3(rgb)/1(alpha) 个 float
        private readonly CurveKind[] _curves;
        private readonly float[] _cx1, _cy1, _cx2, _cy2;

        public int SlotIndex { get; }
        public SlotColorKind Kind { get; }
        public override int KeyframeCount => _times.Length;
        public IReadOnlyList<double> Times => _times;
        /// <summary>分量数：rgba/rgba2=4, rgb/rgb2=3, alpha=1。</summary>
        public int ComponentCount => Kind == SlotColorKind.Rgba || Kind == SlotColorKind.Rgba2 ? 4 : Kind == SlotColorKind.Rgb || Kind == SlotColorKind.Rgb2 ? 3 : 1;

        internal SlotColorTimeline(int slotIndex, SlotColorKind kind, double[] times, float[] values,
            CurveKind[] curves, float[] cx1, float[] cy1, float[] cx2, float[] cy2)
        {
            SlotIndex = slotIndex; Kind = kind; _times = times; _values = values;
            _curves = curves; _cx1 = cx1; _cy1 = cy1; _cx2 = cx2; _cy2 = cy2;
        }

        /// <summary>求 time 处分量值（长度=ComponentCount）：rgba → [r,g,b,a]；rgb → [r,g,b]；alpha → [a]。</summary>
        public float[] Evaluate(double time)
        {
            int comps = ComponentCount;
            var result = new float[comps];
            EvaluateInto(time, result);
            return result;
        }

        private void EvaluateInto(double time, float[] dst)
        {
            int n = _times.Length;
            if (n == 0) return;
            int comps = ComponentCount;
            if (time <= _times[0]) { Array.Copy(_values, 0, dst, 0, comps); return; }
            if (time >= _times[n - 1]) { Array.Copy(_values, (n - 1) * comps, dst, 0, comps); return; }
            int i = FindSegment(time);
            float u = (float)((time - _times[i]) / (_times[i + 1] - _times[i]));
            if (u < 0f) u = 0f; else if (u > 1f) u = 1f;
            float progress;
            switch (_curves[i])
            {
                case CurveKind.Stepped: progress = 0f; break;
                case CurveKind.Bezier: progress = CurveEvaluator.BezierProgress(u, _cx1[i], _cy1[i], _cx2[i], _cy2[i]); break;
                default: progress = u; break;
            }
            int a = i * comps, b = (i + 1) * comps;
            for (int c = 0; c < comps; c++) dst[c] = _values[a + c] + (_values[b + c] - _values[a + c]) * progress;
        }

        private int FindSegment(double time)
        {
            int lo = 0, hi = _times.Length - 2;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (_times[mid] <= time) lo = mid; else hi = mid - 1;
            }
            return lo;
        }

        private static byte ToByte(float v)
        {
            if (v < 0f) v = 0f; else if (v > 1f) v = 1f;
            int b = (int)MathF.Floor(v * 255f + 0.5f);
            if (b < 0) b = 0; else if (b > 255) b = 255;
            return (byte)b;
        }

        public override void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue? events)
        {
            if (_times.Length == 0) return;
            Slot slot = skeleton.Slots[SlotIndex];
            var v = new float[ComponentCount];
            EvaluateInto(time, v);
            bool dark = Kind == SlotColorKind.Rgb2 || Kind == SlotColorKind.Rgba2;
            if (Kind == SlotColorKind.Rgba || Kind == SlotColorKind.Rgba2)
            {
                var c = new Microsoft.Xna.Framework.Color(ToByte(v[0]), ToByte(v[1]), ToByte(v[2]), ToByte(v[3]));
                if (dark) slot.DarkColor = c; else slot.Color = c;
            }
            else if (Kind == SlotColorKind.Rgb || Kind == SlotColorKind.Rgb2)
            {
                var cur = dark ? slot.DarkColor : slot.Color;
                var c = new Microsoft.Xna.Framework.Color(ToByte(v[0]), ToByte(v[1]), ToByte(v[2]), cur.A);
                if (dark) slot.DarkColor = c; else slot.Color = c;
            }
            else
            {
                var cur = slot.Color;
                slot.Color = new Microsoft.Xna.Framework.Color(cur.R, cur.G, cur.B, ToByte(v[0]));
            }
        }

        /// <summary>
        /// P2-C2 单条目 alpha/blend 写入（颜色在 0..1 float 空间混合，逐分量 clamp，最后统一字节四舍五入）：
        /// Replace=lerp(current,target,a)；Setup=lerp(setup,target,a)；Add=current+a*(target−setup)；First=直接写 target。
        /// 未覆盖分量保持当前值（RGB 保留 A；alpha 保留 RGB；rgba/rgba2 全写）。P3a：rgb2/rgba2 写 DarkColor，其余写 Color。
        /// </summary>
        public override void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)
        {
            if (_times.Length == 0) return;
            Slot slot = skeleton.Slots[SlotIndex];
            var v = new float[ComponentCount];
            EvaluateInto(time, v);
            float a = alpha;
            if (float.IsNaN(a) || a < 0f) a = 0f; else if (a > 1f) a = 1f;
            bool dark = Kind == SlotColorKind.Rgb2 || Kind == SlotColorKind.Rgba2;
            Microsoft.Xna.Framework.Color c0 = dark ? slot.DarkColor : slot.Color;
            Microsoft.Xna.Framework.Color s = dark ? slot.Data.DarkColor : slot.Data.Color;
            float r = c0.R / 255f, g = c0.G / 255f, b = c0.B / 255f, al = c0.A / 255f;
            float sr = s.R / 255f, sg = s.G / 255f, sb = s.B / 255f, sa = s.A / 255f;
            if (Kind == SlotColorKind.Rgba || Kind == SlotColorKind.Rgba2)
            {
                r = BlendComp(r, sr, v[0], a, blend);
                g = BlendComp(g, sg, v[1], a, blend);
                b = BlendComp(b, sb, v[2], a, blend);
                al = BlendComp(al, sa, v[3], a, blend);
                var c = new Microsoft.Xna.Framework.Color(ToByte(r), ToByte(g), ToByte(b), ToByte(al));
                if (dark) slot.DarkColor = c; else slot.Color = c;
            }
            else if (Kind == SlotColorKind.Rgb || Kind == SlotColorKind.Rgb2)
            {
                r = BlendComp(r, sr, v[0], a, blend);
                g = BlendComp(g, sg, v[1], a, blend);
                b = BlendComp(b, sb, v[2], a, blend);
                var c = new Microsoft.Xna.Framework.Color(ToByte(r), ToByte(g), ToByte(b), c0.A);
                if (dark) slot.DarkColor = c; else slot.Color = c;
            }
            else
            {
                al = BlendComp(al, sa, v[0], a, blend);
                slot.Color = new Microsoft.Xna.Framework.Color(c0.R, c0.G, c0.B, ToByte(al));
            }
        }

        private static float BlendComp(float p0, float setup, float target, float alpha, MixBlend blend)
        {
            float r;
            switch (blend)
            {
                case MixBlend.First: r = target; break;
                case MixBlend.Setup: r = target + (1f - alpha) * (setup - target); break;
                case MixBlend.Add: r = p0 + alpha * (target - setup); break;
                default: r = target + (1f - alpha) * (p0 - target); break;
            }
            if (r < 0f) r = 0f; else if (r > 1f) r = 1f;
            return r;
        }
    }

    /// <summary>
    /// 骨骼 inherit 时间轴（P2-C1；离散、无 curve）：t&lt;首帧 → setup Data.Inherit；否则取最新 time≤t 的 InheritMode。
    /// 写 Bone.Inherit（运行时覆盖；SetToSetupPose 复位）。
    /// </summary>
    public sealed class InheritTimeline : SkeletonTimeline
    {
        private readonly double[] _times;
        private readonly InheritMode[] _values;

        public int BoneIndex { get; }
        public override int KeyframeCount => _times.Length;
        public IReadOnlyList<double> Times => _times;
        public IReadOnlyList<InheritMode> Values => _values;

        internal InheritTimeline(int boneIndex, double[] times, InheritMode[] values)
        {
            BoneIndex = boneIndex; _times = times; _values = values;
        }

        public InheritMode Evaluate(double time, InheritMode setup)
        {
            if (_times.Length == 0 || time < _times[0]) return setup;
            int lo = 0, hi = _times.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (_times[mid] <= time) lo = mid; else hi = mid - 1;
            }
            return _values[lo];
        }

        public override void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue? events)
        {
            if (_times.Length == 0) return;
            Bone bone = skeleton.Bones[BoneIndex];
            bone.Inherit = Evaluate(time, bone.Data.Inherit);
        }

        /// <summary>P2-C2 离散写入：无条件写 time 处目标（阈值门由 SkeletalAnimationState 判定；Blend/alpha 不参与）。</summary>
        public override void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)
        {
            if (_times.Length == 0) return;
            Bone bone = skeleton.Bones[BoneIndex];
            bone.Inherit = Evaluate(time, bone.Data.Inherit);
        }
    }

    /// <summary>DrawOrder 的单个槽位偏移（offsets[k]）：SlotIndex + 相对其当前下标的有符号偏移（应用时 clamp）。</summary>
    public readonly struct DrawOrderOffset
    {
        public int SlotIndex { get; }
        public int Offset { get; }
        public DrawOrderOffset(int slotIndex, int offset) { SlotIndex = slotIndex; Offset = offset; }
        public override string ToString() => "slot" + SlotIndex + (Offset >= 0 ? "+" : "") + Offset;
    }

    /// <summary>
    /// DrawOrder 时间轴（P2-C1；离散、无 curve）。t&lt;首帧 → setup 顺序；否则取最新 time≤t 的 key：
    /// offsets 省略/空 → 恢复 setup 顺序；否则 Skeleton.ApplyDrawOrderOffsets（以 setup 顺序为基准逐项 remove→insert clamp(idx+offset)）。
    /// </summary>
    public sealed class DrawOrderTimeline : SkeletonTimeline
    {
        private readonly double[] _times;
        private readonly DrawOrderOffset[]?[] _offsets;

        public override int KeyframeCount => _times.Length;
        public IReadOnlyList<double> Times => _times;
        /// <summary>每 key 的 offsets（null/空 = 恢复 setup 顺序）。</summary>
        public IReadOnlyList<DrawOrderOffset[]?> KeyOffsets => _offsets;

        internal DrawOrderTimeline(double[] times, DrawOrderOffset[]?[] offsets)
        {
            _times = times; _offsets = offsets;
        }

        /// <summary>time 处生效的 offsets：null = setup 顺序。</summary>
        public IReadOnlyList<DrawOrderOffset>? EvaluateOffsets(double time)
        {
            if (_times.Length == 0 || time < _times[0]) return null;
            int lo = 0, hi = _times.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (_times[mid] <= time) lo = mid; else hi = mid - 1;
            }
            DrawOrderOffset[]? o = _offsets[lo];
            return (o != null && o.Length > 0) ? o : null;
        }

        public override void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue? events)
        {
            if (_times.Length == 0) return;
            skeleton.ApplyDrawOrderOffsets(EvaluateOffsets(time));
        }

        /// <summary>P2-C2 离散写入：无条件写 time 处目标 offsets（阈值门由 SkeletalAnimationState 判定；Blend/alpha 不参与）。</summary>
        public override void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)
        {
            if (_times.Length == 0) return;
            skeleton.ApplyDrawOrderOffsets(EvaluateOffsets(time));
        }
    }

    /// <summary>
    /// Deform 时间轴（P2-C1；mesh 偏移，线性绑定空间）：每 key 的 value 长度 = unweighted 2V，或 weighted 2I（I=权重影响总数）。
    /// 2026-12-21：weighted deform 的每对 (dx,dy) 按权重影响顺序对应一个骨影响（Spine 4.x 官方语义）。
    /// t&lt;首帧 → 0 偏移（不写）；t≥末帧 → 末值；段内统一 progress 逐分量混合（linear/stepped/Bezier）。
    /// </summary>
    public sealed class DeformTimeline : SkeletonTimeline
    {
        private readonly double[] _times;
        private readonly float[][] _values; // 每 key 长度 2V
        private readonly CurveKind[] _curves;
        private readonly float[] _cx1, _cy1, _cx2, _cy2;

        public int SlotIndex { get; }
        public string SlotName { get; }
        public string AttachmentKey { get; }
        public int VertexCount { get; }
        /// <summary>偏移数组长度（unweighted 2V；weighted 2I 或旧 Stone 2V）。</summary>
        public int DeformLength { get; }
        /// <summary>true=官方 weighted deform（每权重影响 dx,dy）；false=每顶点 dx,dy（旧 Stone 加权 deform 兼容）。</summary>
        public bool PerInfluence { get; }
        public override int KeyframeCount => _times.Length;
        public IReadOnlyList<double> Times => _times;
        /// <summary>各 key 的原始偏移数组（长度 2V；请勿修改）。</summary>
        public IReadOnlyList<float[]> Values => _values;

        internal DeformTimeline(int slotIndex, string slotName, string attachmentKey, int vertexCount,
            double[] times, float[][] values, CurveKind[] curves, float[] cx1, float[] cy1, float[] cx2, float[] cy2, int deformLength = 0, bool perInfluence = false)
        {
            SlotIndex = slotIndex; SlotName = slotName; AttachmentKey = attachmentKey; VertexCount = vertexCount;
            DeformLength = deformLength > 0 ? deformLength : vertexCount * 2;
            PerInfluence = perInfluence;
            _times = times; _values = values; _curves = curves; _cx1 = cx1; _cy1 = cy1; _cx2 = cx2; _cy2 = cy2;
        }

        /// <summary>求 time 处偏移数组（长度 2V）；t&lt;首帧全 0。</summary>
        public float[] EvaluateOffsets(double time)
        {
            var dst = new float[DeformLength];
            EvaluateInto(time, dst);
            return dst;
        }

        private void EvaluateInto(double time, float[] dst)
        {
            int n = _times.Length;
            if (n == 0) return;
            int len = DeformLength;
            if (time < _times[0]) return; // zero
            if (time >= _times[n - 1]) { Array.Copy(_values[n - 1], 0, dst, 0, len); return; }
            int i = 0, hi = n - 2;
            while (i < hi)
            {
                int mid = (i + hi + 1) >> 1;
                if (_times[mid] <= time) i = mid; else hi = mid - 1;
            }
            float u = (float)((time - _times[i]) / (_times[i + 1] - _times[i]));
            if (u < 0f) u = 0f; else if (u > 1f) u = 1f;
            float progress;
            switch (_curves[i])
            {
                case CurveKind.Stepped: progress = 0f; break;
                case CurveKind.Bezier: progress = CurveEvaluator.BezierProgress(u, _cx1[i], _cy1[i], _cx2[i], _cy2[i]); break;
                default: progress = u; break;
            }
            float[] v0 = _values[i], v1 = _values[i + 1];
            for (int k = 0; k < len; k++) dst[k] = v0[k] + (v1[k] - v0[k]) * progress;
        }

        public override void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue? events)
        {
            if (_times.Length == 0) return;
            if (time < _times[0]) return; // t<首帧：0 偏移（不写）
            float[] off = EvaluateOffsets(time);
            bool nonzero = false;
            for (int i = 0; i < off.Length; i++) if (off[i] != 0f) { nonzero = true; break; }
            if (nonzero) skeleton.SetDeformOffsets(SlotIndex, AttachmentKey, off);
            else skeleton.RemoveDeformOffsets(SlotIndex, AttachmentKey); // 全 0 = 无 deform（Get=null；ActiveDeformCount 不计）
        }

        /// <summary>
        /// P2-C2 单条目 alpha/blend 写入（对整个 2V 偏移数组逐分量）：
        /// Replace=P0+a·(T−P0)；Setup=a·T（setup 参考=全 0）；Add=P0+a·T（T 即 setup 相对偏移）；First=T。
        /// 结果全 0 → RemoveDeformOffsets，否则 SetDeformOffsets 覆盖该 (slot,attachmentKey) 的整个数组。t&lt;首帧 T=全 0。
        /// </summary>
        public override void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)
        {
            if (_times.Length == 0) return;
            int len = DeformLength;
            float[] target = EvaluateOffsets(time);
            float[]? p0 = skeleton.GetDeformOffsets(SlotIndex, AttachmentKey);
            float a = alpha;
            if (float.IsNaN(a) || a < 0f) a = 0f; else if (a > 1f) a = 1f;
            var res = new float[len];
            bool nonzero = false;
            for (int k = 0; k < len; k++)
            {
                float cur = p0 != null && k < p0.Length ? p0[k] : 0f;
                float t = target[k];
                float v;
                switch (blend)
                {
                    case MixBlend.First: v = t; break;
                    case MixBlend.Setup: v = t + (1f - a) * (0f - t); break;
                    case MixBlend.Add: v = cur + a * t; break;
                    default: v = t + (1f - a) * (cur - t); break;
                }
                res[k] = v;
                if (v != 0f) nonzero = true;
            }
            if (nonzero) skeleton.SetDeformOffsets(SlotIndex, AttachmentKey, res);
            else skeleton.RemoveDeformOffsets(SlotIndex, AttachmentKey);
        }
    }
}
