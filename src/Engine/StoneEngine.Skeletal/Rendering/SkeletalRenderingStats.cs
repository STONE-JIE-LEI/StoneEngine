namespace StoneEngine.Skeletal
{
    /// <summary>
    /// P4：SkeletalMeshRenderer 的渲染状态/性能统计快照（值类型；由 <see cref="SkeletalMeshRenderer.Stats"/> 返回，可无头读取）。
    /// <para>
    /// - <c>LastFrame*</c>：最近一次 BatchRender 的计数（与 renderer 既有 LastFrameSkeletons/Vertices/... 属性一致）。
    /// - 无前缀（Frames/Skeletons/Vertices/Triangles/Segments/DrawCalls/RebuiltMeshes/ClipMaskDraws/AllocatedBytes）：
    ///   自构造或 <see cref="SkeletalMeshRenderer.ResetCumulativeStats"/> 起的累计值。
    /// - DynamicBuffer* / Upload* / *Allocations/Reallocations：高水位 DynamicVertexBuffer/DynamicIndexBuffer 的当前容量、
    ///   分配/增长次数与 SetData 字节数（诊断/bench：稳态应只有 BufferUploads 增长、Allocations/Reallocations 不增）。
    /// - <c>LastFrameAllocatedBytes</c>：BatchRender 范围内 <c>GC.GetAllocatedBytesForCurrentThread()</c> 差（含 MonoGame 内部/引擎委托；
    ///   仅诊断，不是 SKELB05 的 0 B 口径；SKELB05 应只测 Skeleton 内核或复用 BuildInto+AppendSkeleton）。
    /// </para>
    /// </summary>
    public struct SkeletalRenderingStats
    {
        // ---- 最近一帧 ----
        public int LastFrameSkeletons;
        public int LastFrameVertices;
        public int LastFrameTriangles;
        public int LastFrameSegments;
        public int LastFrameDrawCalls;
        public int LastFrameRebuiltMeshes;
        public int LastFrameSkippedItems;
        public int LastFrameOversizedMeshItems;
        public int LastFrameClipMaskCount;
        public int LastFrameClippedSegments;
        public int LastFrameClipMaskDraws;
        public bool LastFrameClipFallback;
        public int LastFrameClipFallbackSegments;
        public int LastFrameNestedClipsIgnored;
        public int LastFrameInvalidClipRanges;
        /// <summary>本帧主段是否经 DynamicVertexBuffer/DynamicIndexBuffer 提交。</summary>
        public bool LastFrameUsedDynamicBuffers;
        /// <summary>本帧经 DynamicVertexBuffer 提交的 draw call 数。</summary>
        public int LastFrameDynamicDrawCalls;
        /// <summary>本帧走旧 DrawUserIndexedPrimitives 回退路径的 draw call 数（无 dynamic buffer 时 = DrawCalls）。</summary>
        public int LastFrameDrawUserCalls;
        /// <summary>BatchRender 范围内 GC.GetAllocatedBytesForCurrentThread 差（含引擎 API；仅诊断）。</summary>
        public long LastFrameAllocatedBytes;

        // ---- 累计 ----
        public long Frames;
        public long Skeletons;
        public long Vertices;
        public long Triangles;
        public long Segments;
        public long DrawCalls;
        public long RebuiltMeshes;
        public long ClipMaskDraws;
        public long AllocatedBytes;

        // ---- 动态缓冲当前状态/累计上传 ----
        /// <summary>当前是否持有可用的 DynamicVertexBuffer + DynamicIndexBuffer。</summary>
        public bool DynamicBuffersAvailable;
        /// <summary>DynamicVertexBuffer 容量（顶点数）。</summary>
        public int VertexBufferCapacity;
        /// <summary>DynamicIndexBuffer 容量（索引数，16 位索引）。</summary>
        public int IndexBufferCapacity;
        public int VertexBufferBytes;
        public int IndexBufferBytes;
        /// <summary>DynamicVertexBuffer 创建次数（含首次/设备切换/增长）。</summary>
        public int VertexBufferAllocations;
        public int IndexBufferAllocations;
        /// <summary>因容量不足触发的增长次数（不含首次创建）。</summary>
        public int VertexBufferReallocations;
        public int IndexBufferReallocations;
        /// <summary>SetData 调用总数（VB + IB）。</summary>
        public long BufferUploads;
        public long UploadedVertexBytes;
        public long UploadedIndexBytes;
        public long DynamicDrawCalls;
        public long DrawUserDrawCalls;

        /// <summary>
        /// P4 bench（无 GPU）用：由 CPU 装配结果得到单帧统计（计划口径）。<c>LastFrameDrawCalls = frame.SegmentCount</c>
        /// （每段 = 一次 Draw 提交；真实 BatchRender 后以 renderer 的 DrawCalls 为准）。ClippedSegments 由段 ClipIndex 统计；
        /// ClipMaskDraws/ClipFallback/Dynamic* 等 GPU 专属字段为 0/false。
        /// </summary>
        public static SkeletalRenderingStats FromFrame(SkeletalFrameBuffer frame, int skeletonCount = 0)
        {
            if (frame == null) throw new System.ArgumentNullException(nameof(frame));
            int clipped = 0;
            for (int i = 0; i < frame.SegmentCount; i++)
            {
                int ci = frame.SegmentArray[i].ClipIndex;
                if (ci >= 0 && ci < frame.ClipCount) clipped++;
            }
            return new SkeletalRenderingStats
            {
                LastFrameSkeletons = skeletonCount,
                LastFrameVertices = frame.VertexCount,
                LastFrameTriangles = frame.TriangleCount,
                LastFrameSegments = frame.SegmentCount,
                LastFrameDrawCalls = frame.SegmentCount,
                LastFrameRebuiltMeshes = skeletonCount,
                LastFrameSkippedItems = frame.SkippedItems,
                LastFrameOversizedMeshItems = frame.OversizedMeshItems,
                LastFrameClipMaskCount = frame.ClipCount,
                LastFrameClippedSegments = clipped,
                LastFrameNestedClipsIgnored = frame.NestedClipsIgnored,
                LastFrameInvalidClipRanges = frame.InvalidClipRanges,
                Frames = 1,
                Skeletons = skeletonCount,
                Vertices = frame.VertexCount,
                Triangles = frame.TriangleCount,
                Segments = frame.SegmentCount,
                DrawCalls = frame.SegmentCount,
                RebuiltMeshes = skeletonCount,
            };
        }
    }
}
