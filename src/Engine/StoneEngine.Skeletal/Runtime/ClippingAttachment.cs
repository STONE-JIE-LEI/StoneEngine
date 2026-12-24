using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// Clipping 附件运行时（P3a-2b）：骨局部简单多边形 → skeleton 空间世界顶点（不参与绘制；由 builder 生成单级 stencil 裁剪计划）。
    /// 顶点不要求 ≥3 在此校验（Reader 已校验）；顶点未乘 Flip/NodeWorld（与 MeshAttachment 一致，由渲染装配再乘 root）。
    /// </summary>
    public sealed class ClippingAttachment : Attachment
    {
        public ClippingAttachmentData Data { get; }
        public override string Name => Data.Key;
        public override string Path => Data.Path;
        public override Color Color => Data.Color;
        /// <summary>结束 slot 名（排除）；null/空 = 裁到 draw order 末尾。</summary>
        public string? EndSlot => Data.EndSlot;
        public IReadOnlyList<Vector2> Vertices => Data.Vertices;
        public int VertexCount => Data.VertexCount;

        internal ClippingAttachment(ClippingAttachmentData data) { Data = data; }

        /// <summary>V 个 skeleton 空间世界顶点（slot.Bone.World × 骨局部）；destination.Length 必须 ≥ VertexCount，否则抛 ArgumentException。</summary>
        public void ComputeWorldVertices(Slot slot, Span<Vector2> destination)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            int v = Data.VertexCount;
            if (destination.Length < v)
                throw new ArgumentException("destination 至少需要 " + v + " 个 Vector2（ClippingAttachment.VertexCount）。", nameof(destination));
            Affine2D world = slot.Bone.World;
            IReadOnlyList<Vector2> verts = Data.Vertices;
            for (int i = 0; i < v; i++)
            {
                Vector2 p = verts[i];
                destination[i] = world.TransformPoint(p.X, p.Y);
            }
        }

        /// <summary>返回 V 个 skeleton 空间世界顶点的新数组（热路径请用 Span 重载）。</summary>
        public Vector2[] WorldVertices(Slot slot)
        {
            var result = new Vector2[Data.VertexCount];
            ComputeWorldVertices(slot, result);
            return result;
        }

        public override string ToString() => Data.Key + " (clipping)";
    }
}
