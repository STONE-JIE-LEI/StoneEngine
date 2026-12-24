using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 从运行时姿态构建 CPU 装配输入（纯 CPU、无 GPU 调用；可无头断言）。
    /// <para>
    /// 只读 <see cref="Skeleton"/>：按 <c>Skeleton.DrawOrder</c>（当前 draw order；默认=setup 顺序，drawOrder 时间轴后为新序）遍历 slot 的当前附件
    /// （<c>slot.CurrentAttachment</c> 联合：<see cref="RegionAttachment"/> / <see cref="MeshAttachment"/>）。
    /// - Region：取 <see cref="RegionAttachment.LocalVertices"/>（v1 冻结几何 TL/TR/BR/BL）与图集区域/页（UV 原点左上、v 向下）。
    /// - Mesh（P2-A）：用 runtime <see cref="MeshAttachment.ComputeWorldVertices"/> 填 <b>skeleton 空间</b>世界顶点（已按槽骨/权重骨蒙皮，
    ///   不含 Flip/NodeWorld）；UV 直接用 runtime 页归一化 <c>UVs</c>；索引直接用 <c>Triangles</c>；页由 <c>path</c>→<c>Region.PageIndex</c> 决定。
    /// 两者共用一个按 draw order 的 <see cref="SkeletalDrawItem"/> 列表（Mesh 项 IsMesh=true 并指向 <c>MeshItems</c>），
    /// 颜色=attachment×slot×Tint×Opacity、采样器=组件 Filter→页 filter→引擎默认、页纹理引用写入 item（供段键区分图集/页）。
    /// </para>
    /// </summary>
    public static class SkeletalRenderDataBuilder
    {
        /// <summary>便捷入口：新建输入并填充（无头测试用）。P1 region-only 夹具行为与输出不变。</summary>
        public static SkeletalAssemblyInput BuildAssemblyInput(
            Skeleton? skeleton,
            SkeletonAtlas? atlas,
            Matrix nodeWorld,
            bool flipX,
            bool flipY,
            Color tint,
            float opacity,
            SkeletalFilter filter,
            IReadOnlyList<Texture2D?>? pageTextures = null,
            bool[]? pageAvailable = null,
            Vector2 anchor = default)
        {
            var input = new SkeletalAssemblyInput();
            BuildInto(input, skeleton, atlas, nodeWorld, flipX, flipY, tint, opacity, filter, pageTextures, pageAvailable, anchor);
            return input;
        }

        /// <summary>
        /// 把 <paramref name="skeleton"/> 的当前可绘制项（Region 或 Mesh）写入可复用的 <paramref name="target"/>。
        /// 返回写入的 draw item 数（可能少于槽数：无附件 / 无 atlas region / 页无效 / mesh 无顶点或无三角形）。
        /// </summary>
        public static int BuildInto(
            SkeletalAssemblyInput target,
            Skeleton? skeleton,
            SkeletonAtlas? atlas,
            Matrix nodeWorld,
            bool flipX,
            bool flipY,
            Color tint,
            float opacity,
            SkeletalFilter filter,
            IReadOnlyList<Texture2D?>? pageTextures = null,
            bool[]? pageAvailable = null,
            Vector2 anchor = default)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));

            target.NodeWorld = nodeWorld;
            target.Anchor = anchor;
            target.FlipX = flipX;
            target.FlipY = flipY;
            target.Tint = tint;
            target.Opacity = opacity;
            target.PageCount = pageTextures?.Count ?? 0;
            target.PageAvailable = pageAvailable;
            target.MeshItemCount = 0;
            target.ClipMaskCount = 0;
            target.NestedClipsIgnored = 0;
            target.InvalidClipRanges = 0;

            if (skeleton == null)
            {
                target.DrawItemCount = 0;
                return 0;
            }

            // ---- 骨世界矩阵（Affine2D → MonoGame Matrix：M31/M32 → M41/M42，runtime 已折进 skeleton.x/y）。 ----
            IReadOnlyList<Bone> bones = skeleton.Bones;
            if (target.BoneWorldMatrices == null || target.BoneWorldMatrices.Length < bones.Count)
                target.BoneWorldMatrices = new Matrix[Math.Max(bones.Count, 4)];
            for (int i = 0; i < bones.Count; i++)
                target.BoneWorldMatrices[i] = bones[i].World.ToMatrix();

            SkeletonAtlas? useAtlas = atlas ?? skeleton.Atlas;
            // P2-C1：按当前 draw order（drawOrder 时间轴/默认=setup 顺序）遍历；P1/P2-A 下 DrawOrder == Slots 原序。
            IReadOnlyList<Slot> slots = skeleton.DrawOrder;
            SkeletalDrawItem[] items = target.DrawItems;
            if (items == null || items.Length < slots.Count)
                items = new SkeletalDrawItem[Math.Max(slots.Count, 8)];
            SkeletalMeshItem[] meshItems = target.MeshItems;
            if (meshItems == null || meshItems.Length < slots.Count)
                meshItems = new SkeletalMeshItem[Math.Max(slots.Count, 4)];

            SkeletalClipMaskItem[] clipMasks = target.ClipMasks;
            if (clipMasks == null || clipMasks.Length < slots.Count)
                clipMasks = new SkeletalClipMaskItem[Math.Max(slots.Count, 4)];

            int count = 0;
            int meshCount = 0;
            int clipCount = 0;
            int activeClip = -1;          // 当前活动 clip 下标（-1=未裁剪）
            int activeEnd = int.MaxValue; // 该 draw-order 下标（endSlot）起不再裁剪（排除）

            for (int s = 0; s < slots.Count; s++)
            {
                Slot slot = slots[s];
                // P2-A：当前附件联合。注意 slot.Attachment 仍只表示 Region（P1 兼容）；mesh 时为 null。
                Attachment? current = slot.CurrentAttachment;

                // ==================== P3a-2b：Clipping 计划 ====================
                if (activeClip >= 0 && s >= activeEnd) activeClip = -1; // 到达 endSlot（排除）→ 结束裁剪
                if (current is ClippingAttachment clipAtt)
                {
                    if (activeClip >= 0) { target.NestedClipsIgnored++; continue; } // 嵌套：忽略新 clipping，保持原 clip
                    int end = slots.Count;
                    if (!string.IsNullOrEmpty(clipAtt.EndSlot))
                    {
                        int found = -1;
                        for (int j = s + 1; j < slots.Count; j++)
                            if (string.Equals(slots[j].Name, clipAtt.EndSlot, StringComparison.Ordinal)) { found = j; break; }
                        if (found < 0) { target.InvalidClipRanges++; continue; } // endSlot 在 clipping 前/同 → 无效范围，不裁剪
                        end = found;
                    }
                    if (end <= s + 1) continue; // 有效但空范围（endSlot 紧随）：不裁剪、不生成 mask
                    Vector2[] skelVerts = clipAtt.WorldVertices(slot); // skeleton 空间（骨世界）；assembler 再乘 root
                    int vc = skelVerts.Length;
                    int[] clipTris = vc >= 3 ? SkeletalClipMath.TriangulatePolygon(skelVerts) : Array.Empty<int>();
                    if (vc < 3 || clipTris.Length < 3) { target.InvalidClipRanges++; continue; }
                    if (clipCount >= clipMasks.Length)
                        Array.Resize(ref clipMasks, Math.Max(clipCount + 1, clipMasks.Length * 2));
                    clipMasks[clipCount] = new SkeletalClipMaskItem
                    {
                        WorldVertices = skelVerts,
                        Triangles = clipTris,
                        VertexCount = vc,
                        TriangleCount = clipTris.Length / 3,
                        SlotName = slot.Name,
                        EndSlot = clipAtt.EndSlot,
                    };
                    activeClip = clipCount;
                    clipCount++;
                    activeEnd = end;
                    continue;
                }

                if (current == null) continue;

                // ==================== Mesh 路径（P2-A）====================
                if (current is MeshAttachment mesh)
                {
                    int vertexCount = mesh.VertexCount;
                    if (vertexCount <= 0) continue;

                    AtlasRegion? meshRegion = mesh.Region;
                    if (meshRegion == null && useAtlas != null) useAtlas.TryGetRegion(mesh.Path, out meshRegion);
                    if (meshRegion == null) continue;

                    AtlasPage? meshPage = meshRegion.Page;
                    if (meshPage == null && useAtlas != null && meshRegion.PageIndex >= 0 && meshRegion.PageIndex < useAtlas.Pages.Count)
                        meshPage = useAtlas.Pages[meshRegion.PageIndex];
                    if (meshPage == null || meshPage.Width <= 0 || meshPage.Height <= 0) continue;

                    IReadOnlyList<Vector2> meshUvs = mesh.UVs;
                    if (meshUvs == null || meshUvs.Count < vertexCount) continue;
                    IReadOnlyList<int> meshTris = mesh.Triangles;
                    if (meshTris == null || meshTris.Count < 3) continue; // 0 三角形 = 不画

                    Texture2D? meshPageTex = null;
                    if (pageTextures != null && meshRegion.PageIndex >= 0 && meshRegion.PageIndex < pageTextures.Count)
                        meshPageTex = pageTextures[meshRegion.PageIndex];

                    // runtime 负责蒙皮（unweighted=slot.Bone.World×(x,y)；weighted=Σ w·boneWorld×(x,y)），返回 skeleton 空间。
                    // P4：世界顶点写入 input 的可复用高水位缓冲（稳态 0 分配；WorldVertices.Length 可 ≥ VertexCount，有效数看 VertexCount）。
                    Vector2[][] worldBuffers = target.MeshWorldVertexBuffers;
                    if (worldBuffers == null) { worldBuffers = Array.Empty<Vector2[]>(); target.MeshWorldVertexBuffers = worldBuffers; }
                    if (meshCount >= worldBuffers.Length)
                        Array.Resize(ref worldBuffers, Math.Max(meshCount + 1, Math.Max(worldBuffers.Length * 2, 4)));
                    Vector2[] world = worldBuffers[meshCount] ?? Array.Empty<Vector2>();
                    if (world.Length < vertexCount)
                    {
                        world = new Vector2[vertexCount];
                        worldBuffers[meshCount] = world;
                    }
                    mesh.ComputeWorldVertices(slot, world.AsSpan(0, vertexCount));
                    target.MeshWorldVertexBuffers = worldBuffers;

                    meshItems[meshCount] = new SkeletalMeshItem
                    {
                        RegionName = meshRegion.Name,
                        WorldVertices = world,
                        UVs = meshUvs,
                        Triangles = meshTris,
                        VertexCount = vertexCount,
                        IndexCount = meshTris.Count,
                    };
                    items[count++] = new SkeletalDrawItem
                    {
                        BoneIndex = slot.Bone.Index,
                        RegionName = meshRegion.Name,
                        SlotName = slot.Name,
                        PageIndex = meshRegion.PageIndex,
                        PageTexture = meshPageTex,
                        SlotColor = slot.Color,
                        AttachmentColor = mesh.Color,
                        DarkColor = SkeletalColorMath.ComposeDarkColor(slot.DarkColor, tint),
                        Blend = slot.Blend,
                        Sampler = ResolveSampler(filter, meshPage.Filter),
                        IsMesh = true,
                        MeshItemIndex = meshCount,
                        ClipIndex = activeClip,
                    };
                    meshCount++;
                    continue;
                }

                // ==================== Region 路径（P1，行为不变）====================
                if (current is not RegionAttachment att) continue;

                AtlasRegion? region = att.Region;
                if (region == null && useAtlas != null) useAtlas.TryGetRegion(att.Path, out region);
                if (region == null) continue;

                AtlasPage? page = region.Page;
                if (page == null && useAtlas != null && region.PageIndex >= 0 && region.PageIndex < useAtlas.Pages.Count)
                    page = useAtlas.Pages[region.PageIndex];
                if (page == null || page.Width <= 0 || page.Height <= 0) continue;

                IReadOnlyList<Vector2> lv = att.LocalVertices;
                if (lv == null || lv.Count < 4) continue;

                // UV 原点页左上、+v 向下：u=x/pageW, v=y/pageH（v1 冻结）。
                float invW = 1f / page.Width, invH = 1f / page.Height;
                float u0 = region.X * invW, v0 = region.Y * invH;
                bool rot90 = region.Rotate;
                float u1 = (region.X + (rot90 ? region.Height : region.Width)) * invW;
                float v1 = (region.Y + (rot90 ? region.Width : region.Height)) * invH;

                Texture2D? pageTex = null;
                if (pageTextures != null && region.PageIndex >= 0 && region.PageIndex < pageTextures.Count)
                    pageTex = pageTextures[region.PageIndex];

                items[count++] = new SkeletalDrawItem
                {
                    BoneIndex = slot.Bone.Index,
                    RegionName = region.Name,
                    SlotName = slot.Name,
                    PageIndex = region.PageIndex,
                    PageTexture = pageTex,
                    LocalTopLeft = lv[0],
                    LocalTopRight = lv[1],
                    LocalBottomRight = lv[2],
                    LocalBottomLeft = lv[3],
                    UvTopLeft = rot90 ? new Vector2(u0, v1) : new Vector2(u0, v0),
                    UvTopRight = rot90 ? new Vector2(u0, v0) : new Vector2(u1, v0),
                    UvBottomRight = rot90 ? new Vector2(u1, v0) : new Vector2(u1, v1),
                    UvBottomLeft = rot90 ? new Vector2(u1, v1) : new Vector2(u0, v1),
                    SlotColor = slot.Color,
                    AttachmentColor = att.Color,
                    DarkColor = SkeletalColorMath.ComposeDarkColor(slot.DarkColor, tint),
                    Blend = slot.Blend,
                    Sampler = ResolveSampler(filter, page.Filter),
                    ClipIndex = activeClip,
                };
            }

            target.DrawItems = items;
            target.DrawItemCount = count;
            target.MeshItems = meshItems;
            target.MeshItemCount = meshCount;
            target.ClipMasks = clipMasks;
            target.ClipMaskCount = clipCount;
            return count;
        }

        /// <summary>
        /// 组件 Filter 优先（Point/Linear 强制）；Inherit 时跟随页 filter（Point/Linear）；页也 Inherit → 引擎默认采样器。
        /// 与 25 号方案 §8.3「图集 filter 优先；未指定时跟随引擎默认」一致（组件显式覆盖）。
        /// </summary>
        public static SkeletalSamplerMode ResolveSampler(SkeletalFilter componentFilter, SkeletalFilter pageFilter)
        {
            SkeletalFilter effective = componentFilter != SkeletalFilter.Inherit ? componentFilter : pageFilter;
            return effective switch
            {
                SkeletalFilter.Point => SkeletalSamplerMode.PointClamp,
                SkeletalFilter.Linear => SkeletalSamplerMode.LinearClamp,
                _ => SkeletalSamplerMode.EngineDefault,
            };
        }
    }
}
