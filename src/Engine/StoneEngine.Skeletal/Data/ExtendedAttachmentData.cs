using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>Point 附件数据（P2-C1）：骨局部锚点 (X,Y) 与局部旋转（弧度）；无图集区域（Path 默认=key，仅存储）。</summary>
    public sealed class PointAttachmentData : AttachmentData
    {
        public float X { get; }
        public float Y { get; }
        /// <summary>局部旋转（弧度；.skel 中的度已转换）。</summary>
        public float Rotation { get; }

        internal PointAttachmentData(string key, string path, float x, float y, float rotation, Color color)
            : base(key, path, color)
        {
            X = x; Y = y; Rotation = rotation;
        }
    }

    /// <summary>BoundingBox 附件数据（P2-C1）：骨局部顶点（≥3）；无图集区域（Path 默认=key，仅存储）。</summary>
    public sealed class BoundingBoxAttachmentData : AttachmentData
    {
        public IReadOnlyList<Vector2> Vertices { get; }
        public int VertexCount => Vertices.Count;

        internal BoundingBoxAttachmentData(string key, string path, Vector2[] vertices, Color color)
            : base(key, path, color)
        {
            Vertices = vertices;
        }
    }
}
