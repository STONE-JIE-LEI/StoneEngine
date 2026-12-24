using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Skeletal
{
    // 注：SkeletalBlendMode 由 runtime-core 在 Data/SkeletalDataTypes.cs 定义（Normal/Additive/Multiply/Screen）；
    // 本文件直接复用，不重复声明（同一命名空间）。P1 只会产出 Normal。

    /// <summary>
    /// 采样器选择（段键的一部分）。<see cref="EngineDefault"/> = 跟随引擎当前默认采样器
    /// （<c>SpriteRenderConfiguration.DefaultSamplerState</c>，默认 PointClamp）；其余为显式钳位采样。
    /// </summary>
    public enum SkeletalSamplerMode
    {
        EngineDefault = 0,
        PointClamp = 1,
        LinearClamp = 2,
    }

    /// <summary>
    /// CPU 装配的一条可绘制记录：一个 slot 当前 Region 附件的**骨局部四角** + **页归一化 UV** + 页/混合/采样键。
    /// <para>
    /// 由 <see cref="SkeletalRenderDataBuilder"/> 从运行时 <c>Skeleton</c> 姿态只读生成（纯 CPU）；
    /// 也可由测试直接构造。<see cref="LocalTopLeft"/> 等已经是 v1 冻结几何（中心偏移 → scale → rotation → +x,y，
    /// TL/TR/BR/BL 顺序）在骨局部空间的结果；UV 原点在页左上、+v 向下。
    /// 本类型不带 GPU 资源：<see cref="PageIndex"/> 指向页，纹理由渲染器按 <c>PageTextures</c> 绑定。
    /// </para>
    /// </summary>
    public struct SkeletalDrawItem
    {
        /// <summary>所属骨索引（指向 <see cref="SkeletalAssemblyInput.BoneWorldMatrices"/>）。</summary>
        public int BoneIndex;
        /// <summary>调试名（atlas 区域名；不参与计算）。</summary>
        public string? RegionName;
        /// <summary>调试名（slot 名；drawOrder 后 item 顺序以它标识；不参与计算）。</summary>
        public string? SlotName;
        /// <summary>图集页索引（0 起，按 <c>SkeletonAtlas.Pages</c> 顺序）。</summary>
        public int PageIndex;
        /// <summary>页纹理引用（渲染器绑定；仅用于段键的纹理身份，纯 CPU 测试可 null）。</summary>
        public Texture2D? PageTexture;
        /// <summary>骨局部四边形四角（TL, TR, BR, BL；v1 冻结的 region 几何）。</summary>
        public Vector2 LocalTopLeft, LocalTopRight, LocalBottomRight, LocalBottomLeft;
        /// <summary>四角对应的页归一化 UV（TL, TR, BR, BL；原点页左上、v 向下）。</summary>
        public Vector2 UvTopLeft, UvTopRight, UvBottomRight, UvBottomLeft;
        /// <summary>插槽当前 RGBA tint（v1 的 slot.color，默认白）。</summary>
        public Color SlotColor;
        /// <summary>附件 RGBA tint（region.color，默认白）。</summary>
        public Color AttachmentColor;
        /// <summary>
        /// 双色染色暗色（P3a-1；= slot.DarkColor × 组件 Tint；RGB 白=双色关闭/旧路径）。
        /// 默认构造设为白；数组零初始化得到的全 0 值由 assembler 视为「未设置」→ 白（见 SkeletalColorMath.NormalizeVertexDarkColor）。
        /// </summary>
        public Color DarkColor;
        /// <summary>混合模式（P1 恒 Normal；P3a-1 起 Normal/Additive/Multiply/Screen，段键之一）。</summary>
        public SkeletalBlendMode Blend;
        /// <summary>默认构造：DarkColor = 白（双色关闭），其余字段为 default。对象初始化器 `new SkeletalDrawItem { ... }` 会走这里。</summary>
        public SkeletalDrawItem() { DarkColor = Color.White; ClipIndex = -1; }
        /// <summary>采样器选择（段键；由组件 Filter 与页 filter 解析得到）。</summary>
        public SkeletalSamplerMode Sampler;
        /// <summary>
        /// false（默认）= Region 项：用 Local*/Uv* 四角路径（P1 行为不变）；
        /// true = Mesh 项：几何在 <see cref="SkeletalAssemblyInput.MeshItems"/>[<see cref="MeshItemIndex"/>]（可变顶点/索引）。
        /// </summary>
        public bool IsMesh;
        /// <summary>IsMesh=true 时指向 <see cref="SkeletalAssemblyInput.MeshItems"/> 的下标（P1 region 项忽略）。</summary>
        public int MeshItemIndex;
        /// <summary>P3a-2b：所属 clip mask 下标（指向 <see cref="SkeletalAssemblyInput.ClipMasks"/>）；-1 = 未裁剪。段键之一（跨 clip 边界必断段）。</summary>
        public int ClipIndex;
    }

    /// <summary>
    /// 一个 Mesh 附件的 CPU 装配几何（P2-A）：**skeleton 空间世界顶点**（runtime 已按槽骨/权重骨完成蒙皮，
    /// 尚未乘 Flip/NodeWorld）、页归一化 UV（[0,1]、v 向下）与三角形索引（0 基顶点下标，3 的倍数）。
    /// 仅承载几何；页/颜色/混合/采样器取对应的 <see cref="SkeletalDrawItem"/>。
    /// </summary>
    public struct SkeletalMeshItem
    {
        /// <summary>调试名（atlas 区域名）。</summary>
        public string? RegionName;
        /// <summary>skeleton 空间世界顶点（已蒙皮）。数组可大于有效数；有效数见 <see cref="VertexCount"/>。</summary>
        public Vector2[]? WorldVertices;
        /// <summary>页归一化 UV（[0,1]、原点左上、v 向下），与 WorldVertices 同下标（可直接引用 runtime MeshAttachment.UVs）。</summary>
        public IReadOnlyList<Vector2>? UVs;
        /// <summary>三角形索引（0 基顶点下标；长度须为 3 的倍数；可直接引用 runtime MeshAttachment.Triangles）。</summary>
        public IReadOnlyList<int>? Triangles;
        /// <summary>有效顶点数；0 = 使用 WorldVertices.Length。</summary>
        public int VertexCount;
        /// <summary>有效索引数；0 = 使用 Triangles.Length（使用前向下取 3 的倍数）。</summary>
        public int IndexCount;
    }

    /// <summary>
    /// 一个连续同键绘制段：<see cref="PageIndex"/> × <see cref="Blend"/> × <see cref="Sampler"/>。
    /// 只合并**相邻**同键段；段内索引是相对 <see cref="VertexStart"/> 的 0 基局部索引
    /// （MonoGame DrawUserIndexedPrimitives 规定 16 位索引相对 vertexOffset）。
    /// </summary>
    public struct SkeletalSegment
    {
        public int PageIndex;
        /// <summary>该段绑定的页纹理（段键含纹理引用身份：不同图集同页索引不合并）。</summary>
        public Texture2D? PageTexture;
        public SkeletalBlendMode Blend;
        public SkeletalSamplerMode Sampler;
        /// <summary>在帧顶点数组中的起始下标（即 DrawUserIndexedPrimitives 的 vertexOffset）。</summary>
        public int VertexStart;
        public int VertexCount;
        /// <summary>在帧索引数组中的起始下标（即 indexOffset）。</summary>
        public int IndexStart;
        public int IndexCount;
        /// <summary>三角形数 = IndexCount / 3。</summary>
        public int TriangleCount => IndexCount / 3;
        /// <summary>P3a-2b：所属 clip mask 下标（-1 = 未裁剪）；段键 = Page×Blend×Sampler×ClipIndex（仅相邻同键合并）。</summary>
        public int ClipIndex;
    }

    /// <summary>
    /// P3a-2b：builder 产出的 clip mask（skeleton 空间世界顶点；已含 slot.Bone.World，尚未乘 Flip/NodeWorld）。
    /// 与 <see cref="SkeletalDrawItem.ClipIndex"/> / <see cref="SkeletalAssemblyInput.ClipMasks"/> 对应。
    /// </summary>
    public struct SkeletalClipMaskItem
    {
        /// <summary>skeleton 空间多边形世界顶点（clipping.WorldVertices(slot)）；长度 = VertexCount。</summary>
        public Vector2[]? WorldVertices;
        /// <summary>0 基三角形下标（长度 = 3*TriangleCount）。</summary>
        public int[]? Triangles;
        public int VertexCount;
        public int TriangleCount;
        /// <summary>定义该 clip 的 clipping 附件所在 slot 名（调试）。</summary>
        public string? SlotName;
        /// <summary>endSlot（排除）；null = 到 draw order 末尾。</summary>
        public string? EndSlot;
    }

    /// <summary>
    /// P3a-2b：装配后的 clip mask（世界空间顶点：已乘 Flip×NodeWorld；三角形局部 0 基下标）。
    /// 位于 <see cref="SkeletalFrameBuffer.ClipMasks"/>；渲染器按 <see cref="SkeletalSegment.ClipIndex"/> 取用。
    /// </summary>
    public struct SkeletalClipMask
    {
        /// <summary>世界空间多边形顶点（已乘 root）；长度 = VertexCount。</summary>
        public Vector2[]? WorldVertices;
        /// <summary>0 基三角形下标（局部顶点下标，长度 = 3*TriangleCount）。</summary>
        public int[]? Triangles;
        public int VertexCount;
        public int TriangleCount;
        public string? SlotName;
        public string? EndSlot;
        /// <summary>首段下标（-1 = 未被任何段使用/空 clip）。</summary>
        public int FirstSegment;
        /// <summary>使用该 clip 的段数（连续段）。</summary>
        public int SegmentCount;
    }

    /// <summary>
    /// 一个骨架实例的 CPU 装配输入（纯数据，无 GPU 依赖，可无头构造/断言）。
    /// <para>
    /// 世界变换（v1 冻结，lead 已确认）：<c>v_world = v_skeleton * Flip * NodeWorld</c>；其中
    /// <c>Flip = Scale(FlipX ? -1 : 1, FlipY ? -1 : 1, 1)</c>（绕节点原点镜像），
    /// <c>v_skeleton = v_local * BoneWorldMatrices[boneIndex]</c>（runtime 已把 skeleton.x/y 折进 root bone world）。
    /// </para>
    /// </summary>
    public sealed class SkeletalAssemblyInput
    {
        /// <summary>按骨索引排列的骨世界矩阵（<c>Affine2D.ToMatrix()</c> 的 MonoGame 形式：平移在 M41/M42）。</summary>
        public Matrix[] BoneWorldMatrices = System.Array.Empty<Matrix>();
        /// <summary>按当前 draw order 排列的绘制项（数组可大于有效数；有效数见 <see cref="DrawItemCount"/>）。</summary>
        public SkeletalDrawItem[] DrawItems = System.Array.Empty<SkeletalDrawItem>();
        /// <summary>DrawItems 的有效条数；-1 = 使用整个 DrawItems 数组（便于测试直接赋数组）。</summary>
        public int DrawItemCount = -1;
        /// <summary>P2-A：DrawItems 中 IsMesh=true 的项引用的 Mesh 几何数组（P1 region-only 时为空数组）。</summary>
        public SkeletalMeshItem[] MeshItems = System.Array.Empty<SkeletalMeshItem>();
        /// <summary>MeshItems 的有效条数；-1 = 使用整个 MeshItems 数组。</summary>
        public int MeshItemCount = -1;
        /// <summary>
        /// P4：mesh 世界顶点可复用缓冲（按 mesh item 下标各一个数组；builder 高水位复用 → 稳态不再每帧 new Vector2[V]）。
        /// 仅供 builder 复用写入；SkeletalMeshItem.WorldVertices 指向其中（数组长度可 ≥ VertexCount；有效数看 VertexCount）。
        /// </summary>
        public Vector2[][] MeshWorldVertexBuffers = System.Array.Empty<Vector2[]>();
        /// <summary>P3a-2b：clip mask 数组（skeleton 空间；由 builder 生成；下标 = SkeletalDrawItem.ClipIndex）。</summary>
        public SkeletalClipMaskItem[] ClipMasks = System.Array.Empty<SkeletalClipMaskItem>();
        /// <summary>ClipMasks 的有效条数；-1 = 使用整个 ClipMasks 数组。</summary>
        public int ClipMaskCount = -1;
        /// <summary>P3a-2b：嵌套 clipping（活动 clip 未结束时又遇 clipping）被忽略的个数（诊断；renderer WarnOnce）。</summary>
        public int NestedClipsIgnored;
        /// <summary>P3a-2b：无效 clip 范围个数（endSlot 不在 clipping slot 之后、或退化多边形无法三角化）；这些 clip 不裁剪。</summary>
        public int InvalidClipRanges;
        /// <summary>节点世界矩阵（<c>Transform.GetWorldMatrix()</c>）。</summary>
        public Matrix NodeWorld = Matrix.Identity;
        /// <summary>锚点（skeleton 局部坐标）；世界 = <c>(v_skeleton − Anchor) × Flip × NodeWorld</c>；默认 (0,0)=原行为。</summary>
        public Vector2 Anchor;
        /// <summary>水平翻转（绕节点原点镜像）。</summary>
        public bool FlipX;
        /// <summary>垂直翻转（绕节点原点镜像）。</summary>
        public bool FlipY;
        /// <summary>组件 Tint（默认白）。</summary>
        public Color Tint = Color.White;
        /// <summary>组件 Opacity（0..1；只乘最终 alpha；越界将被夹紧）。</summary>
        public float Opacity = 1f;
        /// <summary>页数量（用于页索引范围校验；0 = 不校验）。</summary>
        public int PageCount;
        /// <summary>页是否已加载（长度 ≥ PageCount；null = 全部可用；false 的页对应的 draw item 跳过）。</summary>
        public bool[]? PageAvailable;
    }
}
