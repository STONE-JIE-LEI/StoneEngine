using System;

namespace StoneEngine.Skeletal
{
    /// <summary>2026-12-21：Spine 4.3 Slider 约束（scrub 一段动画）。</summary>
    public sealed class SliderConstraintData : ConstraintData
    {
        public string AnimationName { get; }
        public bool Loop { get; }
        public bool Additive { get; }
        public float Time { get; }
        public float Mix { get; }
        public float Max { get; }
        public bool HasProperty { get; }
        public bool Local { get; }
        public int BoneIndex { get; }
        public string BoneName { get; }
        /// <summary>0=rotate,1=x,2=y,3=scaleX,4=scaleY,5=shearY；无 property 时 -1。</summary>
        public int Property { get; }
        public float PropertyOffset { get; }
        public float Offset { get; }
        public float Scale { get; }

        internal SliderConstraintData(string name, int order, int dataIndex, string animationName, bool loop, bool additive, float time, float mix, float max,
            bool hasProperty, bool local, int boneIndex, string boneName, int property, float propertyOffset, float offset, float scale)
            : base(name, ConstraintType.Slider, order, dataIndex)
        {
            AnimationName = animationName; Loop = loop; Additive = additive; Time = time; Mix = mix; Max = max;
            HasProperty = hasProperty; Local = local; BoneIndex = boneIndex; BoneName = boneName; Property = property; PropertyOffset = propertyOffset; Offset = offset; Scale = scale;
        }
    }
}
