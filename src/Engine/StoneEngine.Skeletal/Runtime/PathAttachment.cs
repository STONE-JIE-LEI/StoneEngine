using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// Path 附件运行时（P2-C2）：控制点为 slot 骨局部坐标（世界 = slot.Bone.World×局部）；不参与绘制；
    /// 作为 Path 约束的目标（target slot 的当前附件）。提供控制点世界的 ComputeWorldVertices/WorldVertices。
    /// </summary>
    public sealed class PathAttachment : Attachment
    {
        public PathAttachmentData Data { get; }
        public override string Name => Data.Key;
        public override string Path => Data.Path;
        public override Color Color => Data.Color;
        public bool Closed => Data.Closed;
        public bool ConstantSpeed => Data.ConstantSpeed;
        public IReadOnlyList<Vector2> Vertices => Data.Vertices;
        public int ControlPointCount => Data.ControlPointCount;
        public int SegmentCount => Data.SegmentCount;

        internal PathAttachment(PathAttachmentData data) { Data = data; }

        /// <summary>控制点世界坐标（skeleton 空间）；destination.Length 必须 ≥ ControlPointCount，否则 ArgumentException。</summary>
        public void ComputeWorldVertices(Slot slot, Span<Vector2> destination)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            int n = Data.ControlPointCount;
            if (destination.Length < n)
                throw new ArgumentException("destination 至少需要 " + n + " 个 Vector2（PathAttachment.ControlPointCount）。", nameof(destination));
            Affine2D w = slot.Bone.World;
            for (int i = 0; i < n; i++)
            {
                Vector2 p = Data.Vertices[i];
                destination[i] = w.TransformPoint(p.X, p.Y);
            }
        }

        /// <summary>返回控制点世界坐标新数组；热路径请用 Span 重载。</summary>
        public Vector2[] WorldVertices(Slot slot)
        {
            var r = new Vector2[Data.ControlPointCount];
            ComputeWorldVertices(slot, r);
            return r;
        }

        public override string ToString() => Data.Key + " (path)";
    }
}
