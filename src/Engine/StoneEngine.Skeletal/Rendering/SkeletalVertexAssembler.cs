using System;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 纯 CPU 顶点/索引装配器（无 GPU 依赖，可无头断言）。
    /// <para>
    /// P1：每个 Region 绘制项 → 4 顶点（TL,TR,BR,BL）+ 6 索引（TL,TR,BR / TL,BR,BL）；
    /// 世界 = <c>v_local * boneWorld * Flip * NodeWorld</c>。
    /// P2-A：<c>SkeletalDrawItem.IsMesh</c> 的项从 <see cref="SkeletalAssemblyInput.MeshItems"/> 取可变顶点网格：
    /// 世界顶点已是 skeleton 空间（runtime 已按槽骨/权重骨蒙皮）→ 仅乘 <c>Flip * NodeWorld</c>；
    /// 索引 = triangles + 段内 localBase；UV 直接取页归一化值；与 Region 共用段键/相邻合并/65535 拆段。
    /// 顶点色 = attachment × slot × 组件 Tint × Opacity（直通 alpha；见 <see cref="ComposeColor"/>）。
    /// 段键 = 页纹理对象身份 × Blend × Sampler；只合并**相邻**同键段，且单段顶点数 ≤ 65535。
    /// 段内索引为 0 基局部索引（相对段的 VertexStart，符合 DrawUserIndexedPrimitives 的 vertexOffset 语义）。
    /// </para>
    /// </summary>
    public static class SkeletalVertexAssembler
    {
        /// <summary>每个 Region 的顶点数（TL,TR,BR,BL）。</summary>
        public const int VerticesPerRegion = 4;
        /// <summary>每个 Region 的索引数（2 个三角形）。</summary>
        public const int IndicesPerRegion = 6;
        /// <summary>16 位索引可覆盖的单段最大顶点数。</summary>
        public const int MaxVerticesPerSegment = 65535;

        /// <summary>便捷入口：为单个骨架输入新建一个缓冲并装配（测试用；逐帧路径请复用 SkeletalFrameBuffer）。</summary>
        public static SkeletalFrameBuffer Build(SkeletalAssemblyInput input)
        {
            var buffer = new SkeletalFrameBuffer();
            AppendSkeleton(buffer, input);
            return buffer;
        }

        /// <summary>
        /// 把一个骨架的绘制项追加到帧缓冲（按 draw order；可与前一骨架的末段合并）。
        /// 只读 <paramref name="input"/>；不修改任何姿态。
        /// </summary>
        public static void AppendSkeleton(SkeletalFrameBuffer buffer, SkeletalAssemblyInput input)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            if (input == null) throw new ArgumentNullException(nameof(input));

            Matrix[] bones = input.BoneWorldMatrices ?? Array.Empty<Matrix>();
            SkeletalDrawItem[] items = input.DrawItems ?? Array.Empty<SkeletalDrawItem>();
            int itemCount = input.DrawItemCount < 0 ? items.Length : Math.Min(input.DrawItemCount, items.Length);
            buffer.AccumulateClipDiagnostics(input.NestedClipsIgnored, input.InvalidClipRanges);
            if (itemCount == 0) return;

            bool[]? pageAvailable = input.PageAvailable;
            int pageCount = input.PageCount;
            bool hasPageCount = pageCount > 0;

            // v_world = (v_local * boneWorld − Anchor) * flip * nodeWorld；先把锚点平移、flip 与节点世界矩阵合成 root。
            float fx = input.FlipX ? -1f : 1f;
            float fy = input.FlipY ? -1f : 1f;
            Matrix root = Matrix.CreateTranslation(-input.Anchor.X, -input.Anchor.Y, 0f) * Matrix.CreateScale(fx, fy, 1f) * input.NodeWorld;
            float opacity = float.IsFinite(input.Opacity) ? Math.Clamp(input.Opacity, 0f, 1f) : 0f;
            Color tint = input.Tint;

            // P3a-2b：先把本骨架的 clip mask（skeleton 空间）乘 root → 世界，追加到帧缓冲；index 全局化（clipBase）。
            int clipBase = buffer.ClipCount;
            SkeletalClipMaskItem[] inputMasks = input.ClipMasks ?? Array.Empty<SkeletalClipMaskItem>();
            int clipMaskTotal = input.ClipMaskCount < 0 ? inputMasks.Length : Math.Min(input.ClipMaskCount, inputMasks.Length);
            for (int c = 0; c < clipMaskTotal; c++)
            {
                ref readonly SkeletalClipMaskItem cm = ref inputMasks[c];
                Vector2[]? src = cm.WorldVertices;
                int[]? srcTris = cm.Triangles;
                int vc = cm.VertexCount > 0 ? Math.Min(cm.VertexCount, src?.Length ?? 0) : (src?.Length ?? 0);
                int tc = cm.TriangleCount > 0 ? cm.TriangleCount * 3 : (srcTris?.Length ?? 0);
                tc -= tc % 3;
                var mask = new SkeletalClipMask { SlotName = cm.SlotName, EndSlot = cm.EndSlot, FirstSegment = -1, SegmentCount = 0 };
                if (src != null && srcTris != null && vc >= 3 && tc >= 3)
                {
                    bool trisOk = true;
                    for (int t = 0; t < tc; t++) { int vi = srcTris[t]; if (vi < 0 || vi >= vc) { trisOk = false; break; } }
                    if (trisOk)
                    {
                        var wv = new Vector2[vc];
                        for (int k = 0; k < vc; k++) wv[k] = Vector2.Transform(src[k], root);
                        var tt = new int[tc]; Array.Copy(srcTris, tt, tc);
                        mask.WorldVertices = wv; mask.Triangles = tt; mask.VertexCount = vc; mask.TriangleCount = tc / 3;
                    }
                }
                buffer.AppendClipMask(mask);
            }

            int segStartBefore = buffer.SegmentCount;
            // 跨骨架续排：从缓冲区现有末段开始（同键且不超 65535 则续接，实现「连续骨架同页合并 1 次 draw」）。
            int lastSegment = buffer.SegmentCount > 0 ? buffer.SegmentCount - 1 : -1;

            for (int i = 0; i < itemCount; i++)
            {
                ref readonly SkeletalDrawItem item = ref items[i];
                // 全局 clip 下标（跨骨架 clip 组绝不相连/合并）；-1 = 未裁剪。
                int clipIndex = (item.ClipIndex >= 0 && item.ClipIndex < clipMaskTotal) ? clipBase + item.ClipIndex : -1;

                // ---- 过滤：页索引越界 / 页纹理缺失（null）→ 跳过并计数（Region/Mesh 共用）。 ----
                if (hasPageCount && (item.PageIndex < 0 || item.PageIndex >= pageCount))
                {
                    buffer.MarkSkipped();
                    continue;
                }
                if (pageAvailable != null && (item.PageIndex < 0 || item.PageIndex >= pageAvailable.Length || !pageAvailable[item.PageIndex]))
                {
                    buffer.MarkSkipped();
                    continue;
                }

                // ---- P2-A：Mesh 项（几何在 MeshItems；不走 boneWorld，也不走 region 四角路径）。 ----
                if (item.IsMesh)
                {
                    AppendMeshItem(buffer, input, in item, ref lastSegment, root, tint, opacity, clipIndex);
                    continue;
                }

                // ---- P1 Region 项：骨索引必须有效。 ----
                if (item.BoneIndex < 0 || item.BoneIndex >= bones.Length)
                {
                    buffer.MarkSkipped();
                    continue;
                }

                // ---- 段：仅相邻同键可续；单段顶点数达上限也拆段。 ----
                bool canExtend = lastSegment >= 0
                    && lastSegment == buffer.SegmentCount - 1
                    && SameKey(in buffer.SegmentArray[lastSegment], in item)
                    && buffer.SegmentArray[lastSegment].ClipIndex == clipIndex
                    && buffer.SegmentArray[lastSegment].VertexCount + VerticesPerRegion <= MaxVerticesPerSegment;
                if (!canExtend)
                {
                    lastSegment = buffer.StartSegment(item.PageIndex, item.PageTexture, item.Blend, item.Sampler, clipIndex);
                }

                int vertexStart = buffer.SegmentArray[lastSegment].VertexStart;
                int localBase = buffer.VertexCount - vertexStart; // 段内 0 基局部索引
                if (localBase < 0 || localBase + VerticesPerRegion > MaxVerticesPerSegment)
                {
                    // 防御：不应发生（canExtend 已保证）；退化为新段。
                    lastSegment = buffer.StartSegment(item.PageIndex, item.PageTexture, item.Blend, item.Sampler, clipIndex);
                    vertexStart = buffer.SegmentArray[lastSegment].VertexStart;
                    localBase = buffer.VertexCount - vertexStart;
                }

                // ---- 世界矩阵与顶点色（每 item 一次）。 ----
                Matrix world = bones[item.BoneIndex] * root;
                Color color = ComposeColor(item.AttachmentColor, item.SlotColor, tint, opacity);
                Color dark = SkeletalColorMath.NormalizeVertexDarkColor(item.DarkColor);

                Vector2 p0 = Vector2.Transform(item.LocalTopLeft, world);
                Vector2 p1 = Vector2.Transform(item.LocalTopRight, world);
                Vector2 p2 = Vector2.Transform(item.LocalBottomRight, world);
                Vector2 p3 = Vector2.Transform(item.LocalBottomLeft, world);

                buffer.AppendVertex(new SkeletalVertex(new Vector3(p0, 0f), item.UvTopLeft, color, dark));
                buffer.AppendVertex(new SkeletalVertex(new Vector3(p1, 0f), item.UvTopRight, color, dark));
                buffer.AppendVertex(new SkeletalVertex(new Vector3(p2, 0f), item.UvBottomRight, color, dark));
                buffer.AppendVertex(new SkeletalVertex(new Vector3(p3, 0f), item.UvBottomLeft, color, dark));

                buffer.AppendIndex((short)localBase);
                buffer.AppendIndex((short)(localBase + 1));
                buffer.AppendIndex((short)(localBase + 2));
                buffer.AppendIndex((short)localBase);
                buffer.AppendIndex((short)(localBase + 2));
                buffer.AppendIndex((short)(localBase + 3));

                buffer.ExtendSegment(lastSegment, VerticesPerRegion, IndicesPerRegion);
            }

            // P3a-2b：记录本次追加的段对 clip mask 的引用（FirstSegment/SegmentCount；仅本骨架新增段）。
            for (int si = segStartBefore; si < buffer.SegmentCount; si++)
            {
                int ci = buffer.SegmentArray[si].ClipIndex;
                if (ci < 0 || ci >= buffer.ClipCount) continue;
                ref SkeletalClipMask mk = ref buffer.ClipMaskArray[ci];
                if (mk.FirstSegment < 0) mk.FirstSegment = si;
                mk.SegmentCount++;
            }
        }

        /// <summary>
        /// 追加一个 Mesh 绘制项：skeleton 空间世界顶点 × <c>root</c>（Flip×NodeWorld）→ 顶点；triangles → 段内局部索引。
        /// 整块 mesh 放入当前同键段（放不下则新开一段）；单 mesh V &gt; 65535 时跳过并计 OversizedMeshItems（P2-A 限制）。
        /// </summary>
        private static void AppendMeshItem(SkeletalFrameBuffer buffer, SkeletalAssemblyInput input, in SkeletalDrawItem item,
            ref int lastSegment, in Matrix root, Color tint, float opacity, int clipIndex)
        {
            SkeletalMeshItem[] meshes = input.MeshItems ?? Array.Empty<SkeletalMeshItem>();
            int meshCount = input.MeshItemCount < 0 ? meshes.Length : Math.Min(input.MeshItemCount, meshes.Length);
            int mi = item.MeshItemIndex;
            if (mi < 0 || mi >= meshCount) { buffer.MarkSkipped(); return; }

            ref readonly SkeletalMeshItem m = ref meshes[mi];
            Vector2[]? wv = m.WorldVertices;
            System.Collections.Generic.IReadOnlyList<Vector2>? uvs = m.UVs;
            System.Collections.Generic.IReadOnlyList<int>? tris = m.Triangles;
            if (wv == null || uvs == null || tris == null) { buffer.MarkSkipped(); return; }

            int vCount = m.VertexCount > 0 ? Math.Min(m.VertexCount, wv.Length) : wv.Length;
            int iCount = m.IndexCount > 0 ? Math.Min(m.IndexCount, tris.Count) : tris.Count;
            iCount -= iCount % 3;
            if (vCount <= 0 || iCount <= 0 || uvs.Count < vCount) { buffer.MarkSkipped(); return; }

            // P2-A 限制（lead 决定）：单 mesh 顶点 > 65535 → 跳过并计数（渲染器一次性告警；不做 32 位/拆块）。
            if (vCount > MaxVerticesPerSegment) { buffer.MarkOversizedMesh(); return; }

            // 先整体校验三角形下标（避免追加一半才发现非法）。
            for (int t = 0; t < iCount; t++)
            {
                int vi = tris[t];
                if (vi < 0 || vi >= vCount) { buffer.MarkSkipped(); return; }
            }

            Color color = ComposeColor(item.AttachmentColor, item.SlotColor, tint, opacity);
            Color dark = SkeletalColorMath.NormalizeVertexDarkColor(item.DarkColor);

            // 整块 mesh 追加：可续接当前同键段且不超 65535；否则新开一段。
            bool canExtend = lastSegment >= 0
                && lastSegment == buffer.SegmentCount - 1
                && SameKey(in buffer.SegmentArray[lastSegment], in item)
                && buffer.SegmentArray[lastSegment].ClipIndex == clipIndex
                && buffer.SegmentArray[lastSegment].VertexCount + vCount <= MaxVerticesPerSegment;
            if (!canExtend) lastSegment = buffer.StartSegment(item.PageIndex, item.PageTexture, item.Blend, item.Sampler, clipIndex);

            int localBase = buffer.VertexCount - buffer.SegmentArray[lastSegment].VertexStart;
            if (localBase < 0 || localBase + vCount > MaxVerticesPerSegment)
            {
                // 防御（canExtend 已保证）；退化为新段。
                lastSegment = buffer.StartSegment(item.PageIndex, item.PageTexture, item.Blend, item.Sampler, clipIndex);
                localBase = buffer.VertexCount - buffer.SegmentArray[lastSegment].VertexStart;
            }

            for (int k = 0; k < vCount; k++)
            {
                Vector2 p = Vector2.Transform(wv[k], root);
                buffer.AppendVertex(new SkeletalVertex(new Vector3(p, 0f), uvs[k], color, dark));
            }
            for (int t = 0; t < iCount; t++)
                buffer.AppendIndex((short)(localBase + tris[t]));

            buffer.ExtendSegment(lastSegment, vCount, iCount);
        }

        private static bool SameKey(in SkeletalSegment seg, in SkeletalDrawItem item)
            => seg.PageIndex == item.PageIndex
            && seg.Blend == item.Blend
            && seg.Sampler == item.Sampler
            && ReferenceEquals(seg.PageTexture, item.PageTexture); // 不同图集同页索引不合并

        /// <summary>
        /// 最终顶点色（直通 alpha）：<c>c = attachment × slot × tint</c>，再 <c>c.A = round(c.A × clamp(opacity))</c>。
        /// RGB/Alpha 的 8 位乘法用四舍五入 <c>(a*b + 127) / 255</c>（确定性；便于无头断言）。
        /// 默认 slot/attachment/tint 均为白、opacity=1 → 白色 (255,255,255,255)。
        /// </summary>
        public static Color ComposeColor(Color attachmentColor, Color slotColor, Color tint, float opacity)
        {
            byte r = Mul255(Mul255(attachmentColor.R, slotColor.R), tint.R);
            byte g = Mul255(Mul255(attachmentColor.G, slotColor.G), tint.G);
            byte b = Mul255(Mul255(attachmentColor.B, slotColor.B), tint.B);
            byte a = Mul255(Mul255(attachmentColor.A, slotColor.A), tint.A);
            float op = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 0f;
            int finalA = (int)MathF.Round(a * op, MidpointRounding.AwayFromZero);
            if (finalA < 0) finalA = 0;
            if (finalA > 255) finalA = 255;
            return new Color((int)r, (int)g, (int)b, finalA);
        }

        private static byte Mul255(byte a, byte b) => (byte)((a * b + 127) / 255);
    }
}