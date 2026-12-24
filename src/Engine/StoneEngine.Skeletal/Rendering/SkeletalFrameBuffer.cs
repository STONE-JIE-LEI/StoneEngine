using System;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 一帧的 CPU 装配结果缓冲（跨帧复用；高水位扩容，稳态不分配）。
    /// 由 <see cref="SkeletalVertexAssembler"/> 追加多个骨架；按 draw order 顺序保存顶点/索引与相邻同键段。
    /// </summary>
    public sealed class SkeletalFrameBuffer
    {
        private SkeletalVertex[] _vertices = new SkeletalVertex[256];
        private short[] _indices = new short[384];
        private SkeletalSegment[] _segments = new SkeletalSegment[8];
        private SkeletalClipMask[] _clipMasks = new SkeletalClipMask[4];

        /// <summary>已写入的顶点数（&lt;= VertexArray.Length）。</summary>
        public int VertexCount { get; private set; }
        /// <summary>已写入的索引数（&lt;= IndexArray.Length）。</summary>
        public int IndexCount { get; private set; }
        /// <summary>段数（&lt;= SegmentArray.Length）。</summary>
        public int SegmentCount { get; private set; }
        /// <summary>三角形数 = IndexCount / 3。</summary>
        public int TriangleCount => IndexCount / 3;
        /// <summary>本帧被跳过的 draw item 数（骨索引越界 / 无页纹理 / 页索引越界 / 单 mesh 顶点超 65535）。</summary>
        public int SkippedItems { get; private set; }
        /// <summary>本帧因「单 mesh 顶点数 &gt; 65535」（P2-A 限制）被跳过的 mesh 项数；渲染器据此一次性告警。</summary>
        public int OversizedMeshItems { get; private set; }
        /// <summary>P3a-2b：本帧 clip mask 数（&lt;= ClipMaskArray.Length；未被段使用的空 clip 也可能在内）。</summary>
        public int ClipCount { get; private set; }
        /// <summary>P3a-2b：嵌套 clipping 被忽略的个数（累计自各骨架 input）。</summary>
        public int NestedClipsIgnored { get; private set; }
        /// <summary>P3a-2b：无效 clip 范围个数（endSlot 在 clip 前/空、退化多边形）；这些 clip 不裁剪。</summary>
        public int InvalidClipRanges { get; private set; }

        /// <summary>顶点底层数组（有效前缀 = VertexArray[0..VertexCount)）。</summary>
        public SkeletalVertex[] VertexArray => _vertices;
        /// <summary>索引底层数组（有效前缀 = IndexArray[0..IndexCount)）。</summary>
        public short[] IndexArray => _indices;
        /// <summary>段底层数组（有效前缀 = SegmentArray[0..SegmentCount)）。</summary>
        public SkeletalSegment[] SegmentArray => _segments;
        /// <summary>clip mask 底层数组（有效前缀 = ClipMaskArray[0..ClipCount)）；世界空间顶点 + 0 基三角形。</summary>
        public SkeletalClipMask[] ClipMaskArray => _clipMasks;
        /// <summary>clip mask 数组别名（= ClipMaskArray）。</summary>
        public SkeletalClipMask[] ClipMasks => _clipMasks;

        /// <summary>清空本帧（保留已分配容量）。</summary>
        public void Clear()
        {
            VertexCount = 0;
            IndexCount = 0;
            SegmentCount = 0;
            SkippedItems = 0;
            OversizedMeshItems = 0;
            ClipCount = 0;
            NestedClipsIgnored = 0;
            InvalidClipRanges = 0;
        }

        internal void MarkSkipped() => SkippedItems++;

        internal void AccumulateClipDiagnostics(int nestedClipsIgnored, int invalidClipRanges)
        {
            NestedClipsIgnored += nestedClipsIgnored;
            InvalidClipRanges += invalidClipRanges;
        }

        internal void MarkOversizedMesh()
        {
            SkippedItems++;
            OversizedMeshItems++;
        }

        internal void AppendVertex(in SkeletalVertex v)
        {
            if (VertexCount >= _vertices.Length)
            {
                int next = _vertices.Length < 1024 ? _vertices.Length * 2 : _vertices.Length + _vertices.Length / 2;
                Array.Resize(ref _vertices, next);
            }
            _vertices[VertexCount++] = v;
        }

        internal void AppendIndex(short index)
        {
            if (IndexCount >= _indices.Length)
            {
                int next = _indices.Length < 1536 ? _indices.Length * 2 : _indices.Length + _indices.Length / 2;
                Array.Resize(ref _indices, next);
            }
            _indices[IndexCount++] = index;
        }

        internal int StartSegment(int pageIndex, Texture2D? pageTexture, SkeletalBlendMode blend, SkeletalSamplerMode sampler, int clipIndex = -1)
        {
            if (SegmentCount >= _segments.Length)
            {
                int next = _segments.Length < 32 ? _segments.Length * 2 : _segments.Length + _segments.Length / 2;
                Array.Resize(ref _segments, next);
            }
            _segments[SegmentCount] = new SkeletalSegment
            {
                PageIndex = pageIndex,
                PageTexture = pageTexture,
                Blend = blend,
                Sampler = sampler,
                VertexStart = VertexCount,
                VertexCount = 0,
                IndexStart = IndexCount,
                IndexCount = 0,
                ClipIndex = clipIndex,
            };
            return SegmentCount++;
        }

        /// <summary>P3a-2b：追加一个 clip mask；返回其下标（= SkeletalSegment.ClipIndex / 追加顺序）。</summary>
        internal int AppendClipMask(in SkeletalClipMask mask)
        {
            if (ClipCount >= _clipMasks.Length)
            {
                int next = _clipMasks.Length < 16 ? _clipMasks.Length * 2 : _clipMasks.Length + _clipMasks.Length / 2;
                Array.Resize(ref _clipMasks, next);
            }
            _clipMasks[ClipCount] = mask;
            return ClipCount++;
        }

        internal void ExtendSegment(int segmentIndex, int addedVertices, int addedIndices)
        {
            ref SkeletalSegment s = ref _segments[segmentIndex];
            s.VertexCount += addedVertices;
            s.IndexCount += addedIndices;
        }
    }
}
