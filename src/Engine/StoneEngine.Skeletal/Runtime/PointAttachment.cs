using System;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// Point 附件运行时（P2-C1）：无顶点/不参与绘制；提供骨局部点 → 世界位置/世界角。
    /// 世界位置 = slot.Bone.World.TransformPoint(X,Y)；世界角 = slot.Bone.WorldRotation + Rotation（X 轴角 + 局部旋转）。
    /// </summary>
    public sealed class PointAttachment : Attachment
    {
        public PointAttachmentData Data { get; }
        public override string Name => Data.Key;
        public override string Path => Data.Path;
        public override Color Color => Data.Color;
        public float X => Data.X;
        public float Y => Data.Y;
        /// <summary>局部旋转（弧度）。</summary>
        public float Rotation => Data.Rotation;

        internal PointAttachment(PointAttachmentData data) { Data = data; }

        /// <summary>本地点 → 世界点（skeleton 空间；需 UpdateWorldTransform 已刷新）。</summary>
        public Vector2 ToWorld(Slot slot)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            return slot.Bone.World.TransformPoint(Data.X, Data.Y);
        }

        /// <summary>世界角（弧度）= 槽骨世界 X 轴角 + 本地点局部旋转。</summary>
        public float WorldRotation(Slot slot)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            return slot.Bone.WorldRotation + Data.Rotation;
        }

        public override string ToString() => Data.Key + " (point)";
    }
}
