using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 区域附件运行时实例（不可变几何）：局部四角 + 图集 UV。
    /// 冻结几何：局部四角 (±w/2, ±h/2) → 缩放 (scaleX,scaleY) → 旋转 (rotation) → 加 (x,y) → 骨世界。
    /// 顺序固定为 TL, TR, BR, BL（Y 向下）。UV 原点左上，+u 右、+v 下。
    /// P2-A：继承 <see cref="Attachment"/>；本类 API 与 P1 完全一致。
    /// </summary>
    public sealed class RegionAttachment : Attachment
    {
        private readonly Vector2[] _localVertices = new Vector2[4];
        private readonly Vector2[] _uvs = new Vector2[4];

        public RegionAttachmentData Data { get; }
        /// <summary>解析到的图集区域；未传 atlas 时为 null（UV 全 0）。</summary>
        public AtlasRegion? Region { get; }
        public override string Name => Data.Key;
        public override string Path => Data.Path;
        public float X => Data.X;
        public float Y => Data.Y;
        /// <summary>绕四边形中心旋转（弧度）。</summary>
        public float Rotation => Data.Rotation;
        public float ScaleX => Data.ScaleX;
        public float ScaleY => Data.ScaleY;
        public override float Width => Data.Width;
        public override float Height => Data.Height;
        public override Color Color => Data.Color;

        /// <summary>4 个局部顶点：TL(-w/2,-h/2), TR(w/2,-h/2), BR(w/2,h/2), BL(-w/2,h/2)，已应用 scale/rotation/中心偏移（相对骨原点）。</summary>
        public IReadOnlyList<Vector2> LocalVertices => _localVertices;
        /// <summary>4 个 UV（顺序同 LocalVertices）。</summary>
        public IReadOnlyList<Vector2> UVs => _uvs;

        internal RegionAttachment(RegionAttachmentData data, AtlasRegion? region)
        {
            Data = data;
            Region = region;

            float hw = data.Width * 0.5f, hh = data.Height * 0.5f;
            float lx = -hw, ty = -hh, rx2 = hw, by2 = hh;
            // 2026-12-21：裁剪区域（orig > size 或 offset != 0）→ 将裁剪后的内容矩形放回原图尺寸的局部四边形内。
            if (region != null && region.OriginalWidth > 0 && region.OriginalHeight > 0
                && (region.OriginalWidth != region.Width || region.OriginalHeight != region.Height || region.OffsetX != 0f || region.OffsetY != 0f))
            {
                float sxs = data.Width / region.OriginalWidth, sys = data.Height / region.OriginalHeight;
                float leftTrim = region.OffsetX * sxs;
                float topTrim = (region.OriginalHeight - region.OffsetY - region.Height) * sys; // Spine offsets: left,bottom,origW,origH (y-up)
                lx = -hw + leftTrim; ty = -hh + topTrim;
                rx2 = lx + region.Width * sxs; by2 = ty + region.Height * sys;
            }
            Affine2D local = Affine2D.FromLocal(data.X, data.Y, data.Rotation, data.ScaleX, data.ScaleY, 0f, 0f);
            _localVertices[0] = local.TransformPoint(lx, ty); // TL
            _localVertices[1] = local.TransformPoint(rx2, ty);  // TR
            _localVertices[2] = local.TransformPoint(rx2, by2);   // BR
            _localVertices[3] = local.TransformPoint(lx, by2);  // BL

            if (region != null && region.Page != null)
            {
                float invW = 1f / region.Page.Width;
                float invH = 1f / region.Page.Height;
                if (region.Rotate)
                {
                    // 2026-12-21：rotate 90 的页 UV（Spine 语义：bounds w/h 为未旋转尺寸，页内占位为 h×w）。
                    float u0 = region.X * invW, v0 = region.Y * invH;
                    float u1 = (region.X + region.Height) * invW, v1 = (region.Y + region.Width) * invH;
                    _uvs[0] = new Vector2(u0, v1); // TL
                    _uvs[1] = new Vector2(u0, v0); // TR
                    _uvs[2] = new Vector2(u1, v0); // BR
                    _uvs[3] = new Vector2(u1, v1); // BL
                }
                else
                {
                    float x0 = region.X, y0 = region.Y, x1 = region.X + region.Width, y1 = region.Y + region.Height;
                    _uvs[0] = new Vector2(x0 * invW, y0 * invH); // TL
                    _uvs[1] = new Vector2(x1 * invW, y0 * invH); // TR
                    _uvs[2] = new Vector2(x1 * invW, y1 * invH); // BR
                    _uvs[3] = new Vector2(x0 * invW, y1 * invH); // BL
                }
            }
        }

        /// <summary>把 4 个局部顶点经 bone.World 变到世界空间（destination 长度 ≥ 4）。</summary>
        public void ComputeWorldVertices(Bone bone, Span<Vector2> destination)
        {
            if (destination.Length < 4) throw new ArgumentException("destination 至少需要 4 个 Vector2。", nameof(destination));
            Affine2D w = bone.World;
            for (int i = 0; i < 4; i++) destination[i] = w.TransformPoint(_localVertices[i]);
        }

        /// <summary>把 4 个 UV 拷到 destination（长度 ≥ 4）。</summary>
        public void CopyUVs(Span<Vector2> destination)
        {
            if (destination.Length < 4) throw new ArgumentException("destination 至少需要 4 个 Vector2。", nameof(destination));
            for (int i = 0; i < 4; i++) destination[i] = _uvs[i];
        }
    }
}
