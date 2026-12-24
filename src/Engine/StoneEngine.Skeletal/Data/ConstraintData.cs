using System;
using System.Collections.Generic;

namespace StoneEngine.Skeletal
{
    /// <summary>约束类型（P2-B：ik / transform；P2-C2：path；P3a-2：physics）。</summary>
    public enum ConstraintType
    {
        Ik = 0,
        Transform = 1,
        Path = 2,
        Physics = 3,
        Slider = 4,
    }

    /// <summary>约束数据基类（不可变）：Name 全局唯一；Order 为排序主键（升序，缺省 0）；DataIndex 为文件顺序（稳定 tie-break）。</summary>
    public abstract class ConstraintData
    {
        public string Name { get; }
        public ConstraintType Type { get; }
        /// <summary>求解顺序主键（升序；同 order 按文件序）。</summary>
        public int Order { get; }
        /// <summary>在 constraints[] 中的文件序（0-based；稳定 tie-break）。</summary>
        public int DataIndex { get; }

        protected ConstraintData(string name, ConstraintType type, int order, int dataIndex)
        {
            Name = name; Type = type; Order = order; DataIndex = dataIndex;
        }

        public override string ToString() => Name;
    }

    /// <summary>
    /// IK 约束数据（P2-B）。bones 1..2；2 骨时 bones[1] 必须是 bones[0] 的直接子骨。
    /// 全部为自研语义（见 ConstraintSolver 顶部公式注释）：mix [0,1]；bendPositive 选肘侧；
    /// stretch/compress/uniform 缩放局部 ScaleX(/Y)；softness 衰减近伸直时的旋转修正量。
    /// </summary>
    /// <summary>2026-12-21：Spine 4.3 IK scaleYMode；旧 uniform=true 等价于 Uniform。</summary>
    public enum IkScaleYMode { None = 0, Uniform = 1, Volume = 2 }

    public sealed class IkConstraintData : ConstraintData
    {
        public IReadOnlyList<int> BoneIndices { get; }
        public IReadOnlyList<string> BoneNames { get; }
        public int TargetBoneIndex { get; }
        public string TargetBoneName { get; }
        public float Mix { get; }
        public bool BendPositive { get; }
        public bool Compress { get; }
        public bool Stretch { get; }
        public bool Uniform { get; }
        /// <summary>scaleY 缩放模式：None / Uniform（旧 uniform）/ Volume（4.3 体积保持）。</summary>
        public IkScaleYMode ScaleYMode { get; }
        public float Softness { get; }

        internal IkConstraintData(string name, int order, int dataIndex,
            int[] boneIndices, string[] boneNames, int targetBoneIndex, string targetBoneName,
            float mix, bool bendPositive, bool compress, bool stretch, bool uniform, float softness, IkScaleYMode scaleYMode = IkScaleYMode.None)
            : base(name, ConstraintType.Ik, order, dataIndex)
        {
            BoneIndices = boneIndices; BoneNames = boneNames;
            TargetBoneIndex = targetBoneIndex; TargetBoneName = targetBoneName;
            Mix = mix; BendPositive = bendPositive; Compress = compress; Stretch = stretch; Uniform = uniform; Softness = softness;
            ScaleYMode = scaleYMode != IkScaleYMode.None ? scaleYMode : (uniform ? IkScaleYMode.Uniform : IkScaleYMode.None);
        }
    }

    /// <summary>
    /// Transform 约束数据（P2-B；2026-12-20 六 mix 扩展）：source 骨 → bones[] 目标骨；
    /// 4 个旧 mix（rotate/translate/scale/shear，旧 JSON 兼容）+ 6 个 Spine 4.x 独立 mix（rotate / X / Y / scaleX / scaleY / shearY）；
    /// offsets 6 个（rotation/x/y/scaleX/scaleY/shearY，全部加性；rotation/shearY 弧度）；local/world 与 relative 语义见 ConstraintSolver。
    /// </summary>
    /// <summary>4.3 Transform From 属性：FromType 0=rotate,1=x,2=y,3=scaleX,4=scaleY,5=shearY；Offset 单位随属性：角度/px；To 列表可跨属性。</summary>
    public sealed class TransformFromProperty
    {
        public int FromType { get; }
        public float Offset { get; }
        public IReadOnlyList<TransformToProperty> To { get; }
        internal TransformFromProperty(int fromType, float offset, TransformToProperty[] to) { FromType = fromType; Offset = offset; To = to; }
    }

    /// <summary>4.3 Transform To 属性：Offset + (fromValue - from.Offset) * Scale，可选 clamp 到 [offset,max]（角度/px 单位）。</summary>
    public sealed class TransformToProperty
    {
        public int ToType { get; }
        public float Offset { get; }
        public float Max { get; }
        public float Scale { get; }
        internal TransformToProperty(int toType, float offset, float max, float scale) { ToType = toType; Offset = offset; Max = max; Scale = scale; }
    }

    public sealed class TransformConstraintData : ConstraintData
    {
        public int SourceBoneIndex { get; }
        public string SourceBoneName { get; }
        public IReadOnlyList<int> BoneIndices { get; }
        public IReadOnlyList<string> BoneNames { get; }

        /// <summary>rotation 偏移（弧度，加性）。</summary>
        public float Rotation { get; }
        public float X { get; }
        public float Y { get; }
        /// <summary>scaleX 偏移（加性，源 scaleX + ScaleX）。</summary>
        public float ScaleX { get; }
        public float ScaleY { get; }
        /// <summary>shearY 偏移（弧度，加性）。</summary>
        public float ShearY { get; }

        public float RotateMix { get; }
        /// <summary>旧 4-mix 的 shared translate mix（旧 JSON 兼容）。</summary>
        public float TranslateMix { get; }
        /// <summary>旧 4-mix 的 shared scale mix（旧 JSON 兼容）。</summary>
        public float ScaleMix { get; }
        public float ShearMix { get; }
        /// <summary>Spine 4.x 独立 mix：X / Y 位移分别混合。</summary>
        public float MixX { get; }
        public float MixY { get; }
        /// <summary>Spine 4.x 独立 mix：scaleX / scaleY 分别混合。</summary>
        public float MixScaleX { get; }
        public float MixScaleY { get; }
        public bool Local { get; }
        public bool Relative { get; }
        /// <summary>4.3 新模型：null=旧 4.0–4.2 求解；非 null=From/To 通用模型（Local/Relative 字段不用于新模型）。</summary>
        public IReadOnlyList<TransformFromProperty>? FromProperties { get; }
        public bool LocalSource { get; }
        public bool LocalTarget { get; }
        public bool Additive { get; }
        public bool Clamp { get; }
        public bool IsFromTo => FromProperties != null;

        internal TransformConstraintData(string name, int order, int dataIndex,
            int sourceBoneIndex, string sourceBoneName, int[] boneIndices, string[] boneNames,
            float rotation, float x, float y, float scaleX, float scaleY, float shearY,
            float rotateMix, float translateMix, float scaleMix, float shearMix, bool local, bool relative,
            float mixX = float.NaN, float mixY = float.NaN, float mixScaleX = float.NaN, float mixScaleY = float.NaN,
            IReadOnlyList<TransformFromProperty>? fromProperties = null, bool localSource = false, bool localTarget = false, bool additive = false, bool clamp = false)
            : base(name, ConstraintType.Transform, order, dataIndex)
        {
            SourceBoneIndex = sourceBoneIndex; SourceBoneName = sourceBoneName;
            BoneIndices = boneIndices; BoneNames = boneNames;
            Rotation = rotation; X = x; Y = y; ScaleX = scaleX; ScaleY = scaleY; ShearY = shearY;
            RotateMix = rotateMix; TranslateMix = translateMix; ScaleMix = scaleMix; ShearMix = shearMix;
            MixX = float.IsNaN(mixX) ? translateMix : mixX;
            MixY = float.IsNaN(mixY) ? MixX : mixY;
            MixScaleX = float.IsNaN(mixScaleX) ? scaleMix : mixScaleX;
            MixScaleY = float.IsNaN(mixScaleY) ? MixScaleX : mixScaleY;
            Local = local; Relative = relative;
            FromProperties = fromProperties; LocalSource = localSource; LocalTarget = localTarget; Additive = additive; Clamp = clamp;
        }
    }
}
