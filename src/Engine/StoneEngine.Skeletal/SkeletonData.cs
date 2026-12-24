using System;
using System.Collections.Generic;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 骨骼数据资产（.skel v1/P2-A 解析结果，不可变、跨 <see cref="Skeleton"/> 实例共享）。
    /// 只承载 setup 数据 + 不可变时间轴 + 全部皮肤；每实体可变状态在 <see cref="Skeleton"/>。
    /// </summary>
    public sealed class SkeletonData
    {
        /// <summary>资源名（通常为 .skel 文件名去扩展名）。</summary>
        public string Name { get; }
        /// <summary>skeleton.atlas 的原始值（图集资源名，如 Characters/hero.atlas）。</summary>
        public string AtlasName { get; }
        /// <summary>skeleton.x / y：setup 根位置偏移（px；折进根骨世界矩阵平移）。</summary>
        public float X { get; }
        public float Y { get; }
        /// <summary>skeleton.width / height：名义 AABB 尺寸（仅提示，不参与裁剪/命中）。</summary>
        public float Width { get; }
        public float Height { get; }
        public float Fps { get; }
        public string? Hash { get; }

        /// <summary>源 UTF-8 JSON 字节（不含 BOM；由 SkeletonJsonReader 解析时记录）。.skelb 容器 v1 的 payload 即这些字节（P4）。</summary>
        internal byte[]? SourceUtf8 { get; set; }

        public IReadOnlyList<BoneData> Bones { get; }
        public IReadOnlyList<SlotData> Slots { get; }
        /// <summary>全部皮肤（文件声明顺序；P2-A 允许多个，必须含 default）。</summary>
        public IReadOnlyList<SkinData> Skins { get; }
        public IReadOnlyList<EventData> Events { get; }
        /// <summary>动画名 → 动画（Ordinal）。</summary>
        public IReadOnlyDictionary<string, AnimationData> Animations { get; }
        /// <summary>动画声明顺序（与 Animations 同一批实例）。</summary>
        public IReadOnlyList<AnimationData> AnimationList { get; }

        /// <summary>约束（文件声明顺序；P2-B：ik / transform）。</summary>
        public IReadOnlyList<ConstraintData> Constraints { get; }
        /// <summary>约束按 (order 升序, 文件序升序) 稳定排序后的求解顺序（Skeleton.Constraints 与此一致）。</summary>
        public IReadOnlyList<ConstraintData> SortedConstraints { get; }
        /// <summary>约束数量。</summary>
        public int ConstraintCount => Constraints.Count;

        /// <summary>default 皮肤（按名查找，位置任意）；不存在为 null（合规数据必有）。</summary>
        public SkinData? DefaultSkin { get; }

        /// <summary>
        /// 本资产全部皮肤（region + mesh）用到的图集区域名（去重、出现序）。
        /// 绑定阶段应据此校验 SkeletonAtlas 是否缺区域（替代只扫 default skin）。
        /// </summary>
        public IReadOnlyList<string> RequiredAtlasRegions { get; }

        private readonly Dictionary<string, int> _boneIndices;
        private readonly Dictionary<string, int> _slotIndices;
        private readonly Dictionary<string, SkinData> _skinMap;
        private readonly Dictionary<string, AnimationData> _animationMap;
        private readonly Dictionary<string, EventData> _eventMap;
        private readonly Dictionary<string, ConstraintData> _constraintMap;

        internal SkeletonData(string name, string atlasName, float x, float y, float width, float height,
            float fps, string? hash, BoneData[] bones, SlotData[] slots, SkinData[] skins,
            EventData[] events, AnimationData[] animationList, ConstraintData[] constraints)
        {
            Name = string.IsNullOrWhiteSpace(name) ? "skeleton" : name;
            AtlasName = atlasName;
            X = x; Y = y; Width = width; Height = height; Fps = fps; Hash = hash;
            Bones = bones; Slots = slots; Skins = skins; Events = events; AnimationList = animationList;

            _boneIndices = new Dictionary<string, int>(bones.Length, StringComparer.Ordinal);
            for (int i = 0; i < bones.Length; i++) _boneIndices[bones[i].Name] = i;
            _slotIndices = new Dictionary<string, int>(slots.Length, StringComparer.Ordinal);
            for (int i = 0; i < slots.Length; i++) _slotIndices[slots[i].Name] = i;

            _skinMap = new Dictionary<string, SkinData>(skins.Length, StringComparer.Ordinal);
            for (int i = 0; i < skins.Length; i++)
            {
                _skinMap[skins[i].Name] = skins[i];
                if (string.Equals(skins[i].Name, "default", StringComparison.Ordinal)) DefaultSkin = skins[i];
            }

            _animationMap = new Dictionary<string, AnimationData>(animationList.Length, StringComparer.Ordinal);
            for (int i = 0; i < animationList.Length; i++) _animationMap[animationList[i].Name] = animationList[i];
            Animations = _animationMap;

            _eventMap = new Dictionary<string, EventData>(events.Length, StringComparer.Ordinal);
            for (int i = 0; i < events.Length; i++) _eventMap[events[i].Name] = events[i];

            // 约束：文件序 + 稳定求解序 (order, 文件序)。
            Constraints = constraints;
            _constraintMap = new Dictionary<string, ConstraintData>(constraints.Length, StringComparer.Ordinal);
            for (int i = 0; i < constraints.Length; i++) _constraintMap[constraints[i].Name] = constraints[i];
            var sorted = new ConstraintData[constraints.Length];
            Array.Copy(constraints, sorted, constraints.Length);
            Array.Sort(sorted, (a, b) => { int c = a.Order.CompareTo(b.Order); return c != 0 ? c : a.DataIndex.CompareTo(b.DataIndex); });
            SortedConstraints = sorted;

            // 全部皮肤用到的图集区域名（保持出现序去重）。
            var regions = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int si = 0; si < skins.Length; si++)
            {
                foreach (var slotKv in skins[si].Attachments)
                    foreach (var attKv in slotKv.Value)
                    {
                        // 仅 region/mesh 需要图集区域；point/boundingbox 无图集（P2-C1）。
                        AttachmentData ad = attKv.Value;
                        if (ad is RegionAttachmentData || ad is MeshAttachmentData)
                            if (seen.Add(ad.Path)) regions.Add(ad.Path);
                    }
            }
            RequiredAtlasRegions = regions;
        }

        /// <summary>按名查骨索引；不存在返回 -1。</summary>
        public int FindBoneIndex(string name) => _boneIndices.TryGetValue(name, out int i) ? i : -1;
        /// <summary>按名查插槽索引；不存在返回 -1。</summary>
        public int FindSlotIndex(string name) => _slotIndices.TryGetValue(name, out int i) ? i : -1;

        public bool TryGetAnimation(string name, out AnimationData animation)
            => _animationMap.TryGetValue(name, out animation!);

        public AnimationData? GetAnimation(string name)
            => _animationMap.TryGetValue(name, out AnimationData? a) ? a : null;

        public bool TryGetEvent(string name, out EventData evt)
            => _eventMap.TryGetValue(name, out evt!);

        /// <summary>按名查皮肤（Ordinal）。</summary>
        public bool TryGetSkin(string name, out SkinData skin)
        {
            if (name != null && _skinMap.TryGetValue(name, out SkinData? s)) { skin = s; return true; }
            skin = null!;
            return false;
        }

        /// <summary>按名查皮肤；不存在返回 null。</summary>
        public SkinData? GetSkin(string name)
            => name != null && _skinMap.TryGetValue(name, out SkinData? s) ? s : null;

        /// <summary>P1 兼容：在 default 皮肤中按 (slotName, attachmentKey) 查 region 附件数据（mesh 返回 false）。</summary>
        public bool TryGetAttachment(string slotName, string attachmentKey, out RegionAttachmentData data)
        {
            SkinData? skin = DefaultSkin;
            if (skin != null) return skin.TryGetAttachment(slotName, attachmentKey, out data);
            data = null!;
            return false;
        }

        /// <summary>按名查约束（Ordinal）；不存在返回 false。</summary>
        public bool TryGetConstraint(string name, out ConstraintData constraint)
        {
            if (name != null && _constraintMap.TryGetValue(name, out ConstraintData? c)) { constraint = c; return true; }
            constraint = null!;
            return false;
        }

        /// <summary>在 default 皮肤中按 (slotName, attachmentKey) 查任意附件（region / mesh）。</summary>
        public bool TryGetAttachmentData(string slotName, string attachmentKey, out AttachmentData data)
        {
            SkinData? skin = DefaultSkin;
            if (skin != null) return skin.TryGetAttachmentData(slotName, attachmentKey, out data);
            data = null!;
            return false;
        }

        public override string ToString() => Name;
    }
}
