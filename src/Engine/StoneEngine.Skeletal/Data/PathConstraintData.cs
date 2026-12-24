using System;
using System.Collections.Generic;

namespace StoneEngine.Skeletal
{
    public enum PathPositionMode { Fixed = 0, Percent = 1 }
    public enum PathSpacingMode { Length = 0, Fixed = 1, Percent = 2, Proportional = 3 }
    public enum PathRotateMode { Tangent = 0, Chain = 1, ChainScale = 2 }

    /// <summary>
    /// Path 约束数据（P2-C2）。bones 1..512（按序）；target 为目标 slot（其 setup/default 附件须为 PathAttachment）。
    /// positionMode 默认 Percent；spacingMode 默认 Length；rotateMode 默认 Tangent；
    /// Rotation（弧度，世界角偏移）、Position、Spacing 默认 0；RotateMix/TranslateMix [0,1] 默认 1。
    /// </summary>
    public sealed class PathConstraintData : ConstraintData
    {
        public IReadOnlyList<int> BoneIndices { get; }
        public IReadOnlyList<string> BoneNames { get; }
        public int TargetSlotIndex { get; }
        public string TargetSlotName { get; }
        public PathPositionMode PositionMode { get; }
        public PathSpacingMode SpacingMode { get; }
        public PathRotateMode RotateMode { get; }
        /// <summary>世界角偏移（弧度，加性；.skel 中的度已转换）。</summary>
        public float Rotation { get; }
        public float Position { get; }
        public float Spacing { get; }
        public float RotateMix { get; }
        public float TranslateMix { get; }

        internal PathConstraintData(string name, int order, int dataIndex,
            int[] boneIndices, string[] boneNames, int targetSlotIndex, string targetSlotName,
            PathPositionMode positionMode, PathSpacingMode spacingMode, PathRotateMode rotateMode,
            float rotation, float position, float spacing, float rotateMix, float translateMix)
            : base(name, ConstraintType.Path, order, dataIndex)
        {
            BoneIndices = boneIndices; BoneNames = boneNames;
            TargetSlotIndex = targetSlotIndex; TargetSlotName = targetSlotName;
            PositionMode = positionMode; SpacingMode = spacingMode; RotateMode = rotateMode;
            Rotation = rotation; Position = position; Spacing = spacing; RotateMix = rotateMix; TranslateMix = translateMix;
        }
    }
}
