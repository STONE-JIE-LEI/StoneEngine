using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// Path 附件数据（P2-C2）：3N+1 个**骨局部**三次 Bezier 控制点（open: N≥1；closed: N≥2 且末点==首点）。
    /// 无图集区域（Path 默认=key，仅存储，不进 RequiredAtlasRegions）。
    /// </summary>
    public sealed class PathAttachmentData : AttachmentData
    {
        public IReadOnlyList<Vector2> Vertices { get; }
        public int ControlPointCount => Vertices.Count;
        /// <summary>三次 Bezier 段数 N = (ControlPointCount−1)/3。</summary>
        public int SegmentCount => (Vertices.Count - 1) / 3;
        public bool Closed { get; }
        public bool ConstantSpeed { get; }

        internal PathAttachmentData(string key, string path, Vector2[] vertices, bool closed, bool constantSpeed, Color color)
            : base(key, path, color)
        {
            Vertices = vertices; Closed = closed; ConstantSpeed = constantSpeed;
        }
    }
}
