using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// BoundingBox 附件运行时（P2-C1）：骨局部顶点（≥3）→ 世界（slot.Bone.World×局部）；不参与绘制（仅调试/命中）。
    /// 不支持 deform（P2-C1：deform 仅 mesh）。
    /// </summary>
    public sealed class BoundingBoxAttachment : Attachment
    {
        public BoundingBoxAttachmentData Data { get; }
        public override string Name => Data.Key;
        public override string Path => Data.Path;
        public override Color Color => Data.Color;
        public IReadOnlyList<Vector2> Vertices => Data.Vertices;
        public int VertexCount => Data.VertexCount;

        internal BoundingBoxAttachment(BoundingBoxAttachmentData data) { Data = data; }

        /// <summary>V 个世界顶点（skeleton 空间）；destination.Length 必须 ≥ VertexCount，否则抛 ArgumentException。</summary>
        public void ComputeWorldVertices(Slot slot, Span<Vector2> destination)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            int v = Data.VertexCount;
            if (destination.Length < v)
                throw new ArgumentException("destination 至少需要 " + v + " 个 Vector2（BoundingBoxAttachment.VertexCount）。", nameof(destination));
            Affine2D world = slot.Bone.World;
            IReadOnlyList<Vector2> verts = Data.Vertices;
            for (int i = 0; i < v; i++)
            {
                Vector2 p = verts[i];
                destination[i] = world.TransformPoint(p.X, p.Y);
            }
        }

        /// <summary>返回 V 个世界顶点（skeleton 空间）的新数组；热路径请用 Span 重载。</summary>
        public Vector2[] WorldVertices(Slot slot)
        {
            var result = new Vector2[Data.VertexCount];
            ComputeWorldVertices(slot, result);
            return result;
        }

        public override string ToString() => Data.Key + " (boundingbox)";
    }
}
