using System;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>插槽运行时实例：当前附件（region/mesh）、RGBA tint、所属骨。P1 仅 normal 混合。</summary>
    public sealed class Slot
    {
        private readonly Skeleton _skeleton;
        private Attachment? _current;

        public SlotData Data { get; }
        public int Index => Data.Index;
        public string Name => Data.Name;
        public Bone Bone { get; }

        /// <summary>
        /// P1 兼容视图：当前附件若是 <see cref="RegionAttachment"/> 则返回它；当前为 mesh 或空时返回 null。
        /// P2-A 起判断当前附件请用 <see cref="CurrentAttachment"/>（或 <see cref="Mesh"/>）。
        /// </summary>
        public RegionAttachment? Attachment => _current as RegionAttachment;
        /// <summary>当前附件（region / mesh / null）。</summary>
        public Attachment? CurrentAttachment => _current;
        /// <summary>当前附件为 MeshAttachment 时的快捷视图；否则 null。</summary>
        public MeshAttachment? Mesh => _current as MeshAttachment;
        /// <summary>当前附件为 PointAttachment 时的快捷视图；否则 null（P2-C1）。</summary>
        public PointAttachment? Point => _current as PointAttachment;
        /// <summary>当前附件为 BoundingBoxAttachment 时的快捷视图；否则 null（P2-C1）。</summary>
        public BoundingBoxAttachment? BoundingBox => _current as BoundingBoxAttachment;
        /// <summary>当前附件为 PathAttachment 时的快捷视图；否则 null（P2-C2）。</summary>
        public PathAttachment? Path => _current as PathAttachment;
        /// <summary>当前附件为 ClippingAttachment 时的快捷视图；否则 null（P3a-2b）。</summary>
        public ClippingAttachment? Clipping => _current as ClippingAttachment;
        /// <summary>所属 Skeleton（deform 查询/内部用）。</summary>
        public Skeleton Owner => _skeleton;
        /// <summary>当前附件名（由 SetAttachment / 动画附件时间轴设置；null=无附件）。与 setup 的 <see cref="SlotData.AttachmentName"/> 区分。</summary>
        public string? AttachmentName { get; private set; }

        /// <summary>当前 RGBA tint（0..255；默认来自 SlotData.Color；SetSkin 不改变它）。</summary>
        public Color Color { get; set; }
        /// <summary>当前双色染色暗色（P3a；默认来自 SlotData.DarkColor，白色=关闭双色；SetSkin 不改变它）。</summary>
        public Color DarkColor { get; set; }
        public SkeletalBlendMode Blend => Data.Blend;

        internal Slot(SlotData data, Bone bone, Skeleton skeleton)
        {
            Data = data; Bone = bone; _skeleton = skeleton;
            Color = data.Color;
            DarkColor = data.DarkColor;
            SetAttachment(data.AttachmentName);
        }

        /// <summary>
        /// 设置当前附件（按 活动皮肤 → default 查找 region/mesh）。记录 <see cref="AttachmentName"/>；
        /// 找不到则 CurrentAttachment=null 但保留名字（切回含该附件的皮肤后可恢复）；null/空 = 清空并置名 null。
        /// </summary>
        public void SetAttachment(string? attachmentName)
        {
            if (string.IsNullOrEmpty(attachmentName))
            {
                AttachmentName = null;
                _current = null;
                return;
            }
            AttachmentName = attachmentName;
            _current = _skeleton.ResolveAttachment(Data.Name, attachmentName!);
        }

        /// <summary>回到 setup：setup 附件名（按当前皮肤解析）与 setup 颜色。</summary>
        public void SetToSetupPose()
        {
            Color = Data.Color;
            DarkColor = Data.DarkColor;
            SetAttachment(Data.AttachmentName);
        }

        public override string ToString() => Data.Name;
    }
}
