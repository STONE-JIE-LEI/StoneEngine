using System;
using System.Collections.Generic;

namespace StoneEngine.Skeletal
{
    /// <summary>约束运行时实例基类（P2-B）。Data 为共享不可变数据；实例持有解析好的 Bone 引用。</summary>
    public abstract class ConstraintInstance
    {
        public ConstraintData Data { get; }
        public string Name => Data.Name;
        public int Order => Data.Order;
        public int DataIndex => Data.DataIndex;

        // P3a-2b：per-frame 约束 mix 时间轴覆盖（null=使用 Data 声明值；所有 mix 默认 1）。
        private readonly float?[] _mixOverrides = new float?[9];
        private readonly float?[] _propertyOverrides = new float?[15];

        /// <summary>该约束当前有效 mix（时间轴覆盖优先，否则 Data 声明值）。
        /// 旧 4-mix 通道为兼容层：若只覆盖了旧 TranslateMix/ScaleMix，新的独立 MixX/MixY/MixScaleX/MixScaleY 继承它。</summary>
        public float GetEffectiveMix(ConstraintMixChannel channel)
        {
            float? direct = _mixOverrides[(int)channel];
            if (direct.HasValue) return direct.Value;
            if (channel == ConstraintMixChannel.MixX || channel == ConstraintMixChannel.MixY)
            {
                float? legacy = _mixOverrides[(int)ConstraintMixChannel.TranslateMix];
                if (legacy.HasValue) return legacy.Value;
            }
            else if (channel == ConstraintMixChannel.MixScaleX || channel == ConstraintMixChannel.MixScaleY)
            {
                float? legacy = _mixOverrides[(int)ConstraintMixChannel.ScaleMix];
                if (legacy.HasValue) return legacy.Value;
            }
            return ConstraintMixTimeline.DataMix(Data, channel);
        }

        /// <summary>当前覆盖值；无覆盖返回 null（便于测试/调试）。</summary>
        public float? GetMixOverride(ConstraintMixChannel channel) => _mixOverrides[(int)channel];

        internal void SetMixOverride(ConstraintMixChannel channel, float value)
        {
            // 负 mix（如 transform translateMix=-1 反向混合）从 2026-12-20 起支持；统一 clamp [-1,1]。
            if (float.IsNaN(value) || value < -1f) value = -1f; else if (value > 1f) value = 1f;
            _mixOverrides[(int)channel] = value;
        }

        /// <summary>非 mix 约束属性当前有效值（时间轴覆盖优先，否则 Data 声明默认）。bool 以 1/0 表示。</summary>
        public float GetEffectiveProperty(ConstraintPropertyChannel channel)
            => _propertyOverrides[(int)channel] ?? ConstraintPropertyTimeline.DataValue(Data, channel);

        /// <summary>当前属性覆盖值；无覆盖返回 null（便于测试/调试）。</summary>
        public float? GetPropertyOverride(ConstraintPropertyChannel channel) => _propertyOverrides[(int)channel];

        internal void SetPropertyOverride(ConstraintPropertyChannel channel, float value)
        {
            if (float.IsNaN(value)) value = ConstraintPropertyTimeline.DataValue(Data, channel);
            if (ConstraintPropertyTimeline.IsDiscrete(channel)) value = value > 0.5f ? 1f : 0f;
            else if (channel == ConstraintPropertyChannel.Softness && value < 0f) value = 0f;
            _propertyOverrides[(int)channel] = value;
        }

        internal void ResetRuntimeOverrides()
        {
            for (int i = 0; i < _mixOverrides.Length; i++) _mixOverrides[i] = null;
            for (int i = 0; i < _propertyOverrides.Length; i++) _propertyOverrides[i] = null;
        }

        internal ConstraintInstance(ConstraintData data) { Data = data; }
        public abstract void Solve(Skeleton skeleton);
        public override string ToString() => Name;
    }

    /// <summary>IK 约束运行时实例。</summary>
    public sealed class IkConstraintInstance : ConstraintInstance
    {
        /// <summary>IK 数据（隐藏基类 Data 以便直接访问 IkConstraintData 字段）。</summary>
        public new IkConstraintData Data { get; }
        /// <summary>受约束骨（1..2 根，按数据顺序；2 骨时 [0] 父、[1] 直接子骨）。</summary>
        public IReadOnlyList<Bone> Bones { get; }
        /// <summary>目标骨（取其世界原点为目标点）。</summary>
        public Bone Target { get; }

        // 2026-12-21：IK 非 mix 属性的 per-frame 有效值（时间轴覆盖优先，否则 Data 声明值）。
        public float EffectiveSoftness => GetEffectiveProperty(ConstraintPropertyChannel.Softness);
        public bool EffectiveBendPositive => GetEffectiveProperty(ConstraintPropertyChannel.BendPositive) > 0.5f;
        public bool EffectiveCompress => GetEffectiveProperty(ConstraintPropertyChannel.Compress) > 0.5f;
        public bool EffectiveStretch => GetEffectiveProperty(ConstraintPropertyChannel.Stretch) > 0.5f;
        public bool EffectiveUniform => GetEffectiveProperty(ConstraintPropertyChannel.Uniform) > 0.5f;
        /// <summary>2026-12-21：4.3 scaleYMode（静态 Data 值；旧 uniform 映射为 Uniform）。</summary>
        public IkScaleYMode EffectiveScaleYMode => Data.ScaleYMode;

        internal IkConstraintInstance(IkConstraintData data, Skeleton skeleton) : base(data)
        {
            Data = data;
            var bones = new Bone[data.BoneIndices.Count];
            for (int i = 0; i < bones.Length; i++) bones[i] = skeleton.Bones[data.BoneIndices[i]];
            Bones = bones;
            Target = skeleton.Bones[data.TargetBoneIndex];
        }

        public override void Solve(Skeleton skeleton) => ConstraintSolver.SolveIk(skeleton, this);
    }

    /// <summary>Transform 约束运行时实例。</summary>
    public sealed class TransformConstraintInstance : ConstraintInstance
    {
        /// <summary>Transform 数据（隐藏基类 Data）。</summary>
        public new TransformConstraintData Data { get; }
        public Bone Source { get; }
        public IReadOnlyList<Bone> Bones { get; }

        internal TransformConstraintInstance(TransformConstraintData data, Skeleton skeleton) : base(data)
        {
            Data = data;
            Source = skeleton.Bones[data.SourceBoneIndex];
            var bones = new Bone[data.BoneIndices.Count];
            for (int i = 0; i < bones.Length; i++) bones[i] = skeleton.Bones[data.BoneIndices[i]];
            Bones = bones;
        }

        public override void Solve(Skeleton skeleton) => ConstraintSolver.SolveTransform(skeleton, this);
    }

    /// <summary>Path 约束运行时实例（P2-C2）：目标为目标 slot（当前 PathAttachment）。</summary>
    public sealed class PathConstraintInstance : ConstraintInstance
    {
        /// <summary>Path 数据（隐藏基类 Data）。</summary>
        public new PathConstraintData Data { get; }
        public IReadOnlyList<Bone> Bones { get; }
        public Slot Target { get; }

        // 2026-12-21：Path position/spacing 的 per-frame 有效值（时间轴覆盖优先，否则 Data 声明值）。
        public float EffectivePosition => GetEffectiveProperty(ConstraintPropertyChannel.Position);
        public float EffectiveSpacing => GetEffectiveProperty(ConstraintPropertyChannel.Spacing);

        internal PathConstraintInstance(PathConstraintData data, Skeleton skeleton) : base(data)
        {
            Data = data;
            var bones = new Bone[data.BoneIndices.Count];
            for (int i = 0; i < bones.Length; i++) bones[i] = skeleton.Bones[data.BoneIndices[i]];
            Bones = bones;
            Target = skeleton.Slots[data.TargetSlotIndex];
        }

        public override void Solve(Skeleton skeleton) => PathSolver.Solve(skeleton, this);
    }
}
