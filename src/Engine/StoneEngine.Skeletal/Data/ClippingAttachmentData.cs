using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// Clipping 附件数据（P3a-2b，单级 stencil 裁剪）：骨局部简单多边形 + 可选结束 slot（排除）。
    /// 无图集区域（path 只存储、不进 RequiredAtlasRegions）。
    /// </summary>
    public sealed class ClippingAttachmentData : AttachmentData
    {
        /// <summary>结束 slot 名（该 slot 起不再裁剪；排除）；null/空 = 裁到本骨架 draw order 末尾。</summary>
        public string? EndSlot { get; }
        public IReadOnlyList<Vector2> Vertices { get; }
        public int VertexCount => Vertices.Count;

        internal ClippingAttachmentData(string key, string path, string? endSlot, Vector2[] vertices, Color color)
            : base(key, path, color)
        {
            EndSlot = endSlot;
            Vertices = vertices;
        }
    }
}
