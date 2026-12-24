using System;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>2026-12-21：Spine 4.3 Slider 约束实例 —— 读驱动骨属性（或 SliderTime 覆盖）映射为 scrub 时间，按 mix/additive 把目标动画应用到当前姿态。</summary>
    public sealed class SliderConstraintInstance : ConstraintInstance
    {
        public new SliderConstraintData Data { get; }
        public Bone? Bone { get; }

        internal SliderConstraintInstance(SliderConstraintData data, Skeleton skeleton) : base(data)
        {
            Data = data;
            Bone = data.HasProperty && data.BoneIndex >= 0 && data.BoneIndex < skeleton.Bones.Count ? skeleton.Bones[data.BoneIndex] : null;
        }

        public float EffectiveTime => GetEffectiveProperty(ConstraintPropertyChannel.SliderTime);
        public float EffectiveMix => GetEffectiveProperty(ConstraintPropertyChannel.SliderMix);

        public override void Solve(Skeleton skeleton)
        {
            float mix = EffectiveMix;
            if (!(mix > 0f)) return;
            AnimationData? animation = skeleton.Data.GetAnimation(Data.AnimationName);
            if (animation == null) return;

            float time;
            if (Data.HasProperty && Bone != null)
            {
                float value = ReadBoneProperty(Bone, Data.Property, Data.Local);
                time = Data.Offset + (value - Data.PropertyOffset) * Data.Scale;
            }
            else time = EffectiveTime;

            double duration = animation.Duration;
            if (Data.Loop && duration > 0d)
            {
                double d = time % duration; if (d < 0d) d += duration;
                time = (float)d;
            }
            else if (time < 0f) time = 0f;

            ApplyAnimationAt(skeleton, animation, time, Math.Clamp(mix, 0f, 1f), Data.Additive);
        }

        /// <summary>把动画在 time 处按 mix/additive 写入当前姿态：非 additive=Replace(lerp current→target)，additive=Add。</summary>
        public static void ApplyAnimationAt(Skeleton skeleton, AnimationData animation, double time, float mix, bool additive)
        {
            MixBlend blend = additive ? MixBlend.Add : MixBlend.Replace;
            System.Collections.Generic.IReadOnlyList<SkeletonTimeline> timelines = animation.Timelines;
            for (int i = 0; i < timelines.Count; i++)
            {
                SkeletonTimeline tl = timelines[i];
                if (tl is EventTimeline) continue;
                if (tl is AttachmentTimeline att) { att.ApplyBlended(skeleton, time, mix, blend); continue; }
                if (tl is InheritTimeline inh) { inh.ApplyBlended(skeleton, time, mix, blend); continue; }
                if (tl is DrawOrderTimeline dorder) { dorder.ApplyBlended(skeleton, time, mix, blend); continue; }
                tl.ApplyBlended(skeleton, time, mix, blend);
            }
        }

        /// <summary>Slider 属性读取：rotate/shearY 用角度（4.3 Slider 数据 offset/scale 与之同单位），x/y=px，scale=长度。</summary>
        private static float ReadBoneProperty(Bone b, int property, bool local)
        {
            if (local)
            {
                return property switch
                {
                    0 => b.Rotation * (180f / MathF.PI),
                    1 => b.X,
                    2 => b.Y,
                    3 => b.ScaleX,
                    4 => b.ScaleY,
                    5 => b.ShearY * (180f / MathF.PI),
                    _ => 0f,
                };
            }
            Affine2D w = b.World;
            switch (property)
            {
                case 0: return MathF.Atan2(w.M12, w.M11) * (180f / MathF.PI);
                case 1: return w.M31;
                case 2: return w.M32;
                case 3: return MathF.Sqrt(w.M11 * w.M11 + w.M12 * w.M12);
                case 4: return MathF.Sqrt(w.M21 * w.M21 + w.M22 * w.M22);
                case 5: return MathF.Atan2(w.M22, w.M21) * (180f / MathF.PI) - MathF.Atan2(w.M12, w.M11) * (180f / MathF.PI) - 90f;
                default: return 0f;
            }
        }
    }
}
