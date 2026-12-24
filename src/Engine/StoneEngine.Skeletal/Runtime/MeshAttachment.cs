using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 网格附件运行时实例（P2-A，不可变数据 + 每 Skeleton 一份 bone 引用）：
    /// unweighted：world = slot.Bone.World × (x,y)（槽骨局部）；
    /// weighted：world = Σ normalizedWeight × boneWorld_i × (x_i,y_i)（权重加载期已归一化和=1）。
    /// 世界顶点在 skeleton 空间（已含骨架世界/骨世界，不含节点世界/Flip），只读、可随时计算（不写回 bone/slot）。
    /// </summary>
    public sealed class MeshAttachment : Attachment
    {
        private readonly Bone[] _bones;
        private readonly Vector2[] _uvs;
        // P4 0B/frame：缓存的 deform 查找 key（slot 索引稳定；避免每帧拼接字符串）。
        private string? _deformKey;
        private int _deformKeySlotIndex = -1;

        public MeshAttachmentData Data { get; }
        /// <summary>path 对应图集区域（页由它决定）；未传 atlas 时为 null。</summary>
        public AtlasRegion? Region { get; }
        public override string Name => Data.Key;
        public override string Path => Data.Path;
        public override Color Color => Data.Color;
        public override float Width => Data.Width;
        public override float Height => Data.Height;

        /// <summary>是否加权蒙皮（顶点影响 1..8，权重和=1）。</summary>
        public bool Weighted => Data.Weighted;
        public int VertexCount => Data.VertexCount;
        /// <summary>2V 个 float 的页归一化 UV（[0,1]，v 向下）——与 .skel uvs 原始顺序一致。</summary>
        public IReadOnlyList<float> Uvs => Data.Uvs;
        /// <summary>V 个 UV 对（便于与 RegionAttachment.UVs 一致）。</summary>
        public IReadOnlyList<Vector2> UVs => _uvs;
        /// <summary>3T 个顶点索引（0..V-1）。</summary>
        public IReadOnlyList<int> Triangles => Data.Triangles;
        /// <summary>hull 顶点索引（可选；空=未提供）。</summary>
        public IReadOnlyList<int> Hull => Data.Hull;

        internal MeshAttachment(MeshAttachmentData data, AtlasRegion? region, Bone[] bones)
        {
            Data = data;
            Region = region;
            _bones = bones;
            _uvs = new Vector2[data.VertexCount];
            for (int i = 0; i < _uvs.Length; i++) _uvs[i] = data.GetUv(i);
        }

        /// <summary>
        /// 计算 V 个世界顶点到 destination（skeleton 空间）。destination.Length 必须 ≥ VertexCount，否则抛 ArgumentException。
        /// 只读当前 bone.World；不修改任何骨骼/插槽状态。要求调用前 Skeleton.UpdateWorldTransform 已刷新世界矩阵。
        /// </summary>
        public void ComputeWorldVertices(Slot slot, Span<Vector2> destination)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            int v = Data.VertexCount;
            if (destination.Length < v)
                throw new ArgumentException("destination 至少需要 " + v + " 个 Vector2（MeshAttachment.VertexCount）。", nameof(destination));

            IReadOnlyList<MeshInfluenceData[]> influences = Data.Influences;
            // P2-C1 deform：per-skeleton 缓冲按 (slot.Index, Data.Key) 查。
            // 2026-12-21：unweighted 2V（每顶点）；weighted 支持官方 2I（每权重影响）与旧 Stone 2V（每顶点）两种长度。
            // P4：key 在附件实例上缓存；稳态热路径不再拼接字符串（0B/frame）。
            if (_deformKey == null || _deformKeySlotIndex != slot.Index)
            {
                _deformKey = Skeleton.DeformKey(slot.Index, Data.Key);
                _deformKeySlotIndex = slot.Index;
            }
            float[]? deform = slot.Owner.GetDeformOffsetsInternalByKey(_deformKey, 0);
            if (!Data.Weighted)
            {
                if (deform != null && deform.Length != v * 2) deform = null;
                Affine2D slotWorld = slot.Bone.World;
                for (int i = 0; i < v; i++)
                {
                    MeshInfluenceData d = influences[i][0];
                    float dx = deform != null ? deform[i * 2] : 0f;
                    float dy = deform != null ? deform[i * 2 + 1] : 0f;
                    destination[i] = slotWorld.TransformPoint(d.X + dx, d.Y + dy);
                }
                return;
            }

            // 2026-12-21：官方 weighted deform 偏移数组按「权重影响」排列（每影响一对 dx,dy）；旧 Stone 2V 为每顶点。
            bool perInfluence = deform != null && Data.DeformLength != v * 2 && deform.Length == Data.DeformLength;
            if (!perInfluence && deform != null && deform.Length != v * 2) deform = null;
            int influenceBase = 0;
            for (int i = 0; i < v; i++)
            {
                MeshInfluenceData[] wi = influences[i];
                float x = 0f, y = 0f;
                for (int k = 0; k < wi.Length; k++)
                {
                    MeshInfluenceData d = wi[k];
                    float dx = deform != null ? (perInfluence ? deform[(influenceBase + k) * 2] : deform[i * 2]) : 0f;
                    float dy = deform != null ? (perInfluence ? deform[(influenceBase + k) * 2 + 1] : deform[i * 2 + 1]) : 0f;
                    Vector2 p = _bones[d.BoneIndex].World.TransformPoint(d.X + dx, d.Y + dy);
                    x += p.X * d.Weight;
                    y += p.Y * d.Weight;
                }
                influenceBase += wi.Length;
                destination[i] = new Vector2(x, y);
            }
        }

        /// <summary>返回 V 个世界顶点（skeleton 空间）的新数组；便于测试/调试；热路径请用 Span 重载。</summary>
        public Vector2[] WorldVertices(Slot slot)
        {
            var result = new Vector2[Data.VertexCount];
            ComputeWorldVertices(slot, result);
            return result;
        }

        public override string ToString() => Data.Key + (Data.Weighted ? " (weighted mesh)" : " (mesh)");
    }
}
