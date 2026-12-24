using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using StoneEngine.Core;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 骨架运行时实例（每实体一份）：Bone[] / Slot[] / 世界矩阵 / poseVersion / 活动皮肤。
    /// 数据来自共享不可变 <see cref="SkeletonData"/>；附件运行时（region/mesh）在构造时按**全部皮肤**预解析，
    /// 活动皮肤优先、default 兜底（P2-A）。skeleton.x/y 折进根骨世界矩阵平移。
    /// </summary>
    public sealed class Skeleton
    {
        private readonly Bone[] _bones;
        private readonly Slot[] _slots;
        // P4 0B/frame：skinName → slotName → attachmentKey → 运行时附件（嵌套字典，解析不再拼接字符串）。
        private readonly Dictionary<string, Dictionary<string, Dictionary<string, Attachment>>> _attachments
            = new(StringComparer.Ordinal);
        private readonly Affine2D[] _setupWorld;
        private readonly ConstraintInstance[] _constraints;
        private readonly Dictionary<string, ConstraintInstance> _constraintMap = new(StringComparer.Ordinal);
        private readonly Slot[] _drawOrder;
        private readonly Dictionary<string, float[]> _deformOffsets = new(StringComparer.Ordinal);
        private PhysicsConstraintInstance[] _physicsConstraints = Array.Empty<PhysicsConstraintInstance>();
        private double _physicsAccumulator;
        private int _physicsStepCount;
        private int _physicsDroppedStepCount;

        public SkeletonData Data { get; }
        public SkeletonAtlas? Atlas { get; }

        /// <summary>骨骼实例（按索引 = 拓扑序：父索引小于子索引）。</summary>
        public IReadOnlyList<Bone> Bones => _bones;
        /// <summary>插槽实例（永远按索引/setup 顺序；索引=Slot.Index）。</summary>
        public IReadOnlyList<Slot> Slots => _slots;
        /// <summary>当前 draw order（P2-C1：Slot 实例序列，默认/setup=Slots 索引序；由 drawOrder 时间轴经 ApplyDrawOrderOffsets 更新；SetToSetupPose 复位）。</summary>
        public IReadOnlyList<Slot> DrawOrder => _drawOrder;

        /// <summary>当前 per-skeleton deform 条目数（(slotIndex,attachmentKey) 条目；SetToSetupPose 清 0）。</summary>
        public int ActiveDeformCount => _deformOffsets.Count;

        /// <summary>约束运行时实例（P2-B）；顺序 = (order 升序, 文件序) 求解序，与 SkeletonData.SortedConstraints 一致。</summary>
        public IReadOnlyList<ConstraintInstance> Constraints => _constraints;

        /// <summary>姿态代次：每次 UpdateWorldTransform 成功后自增（P1 每帧一次；缓存失效用）。</summary>
        public int PoseVersion { get; private set; }

        /// <summary>累计执行的 Physics 固定子步数（h=1/120s；P3a-2）。</summary>
        public int PhysicsStepCount => _physicsStepCount;
        /// <summary>因单次 AdvancePhysics 超过 MaxStepsPerAdvance 而丢弃的子步数（防死亡螺旋；P3a-2）。</summary>
        public int PhysicsDroppedStepCount => _physicsDroppedStepCount;
        /// <summary>Physics 固定步累加器余量（秒，&lt; h）。</summary>
        public double PhysicsAccumulator => _physicsAccumulator;
        /// <summary>P4：Physics 渲染插值开关（默认 false → 与 P3a-2 完全一致）。开启后 SolvePose 写 base+lerp(prev,cur,alpha)×mix。</summary>
        public bool PhysicsInterpolationEnabled { get; set; }
        /// <summary>P4：渲染插值 alpha（0..1；默认 1=当前步）；仅 PhysicsInterpolationEnabled=true 时生效。</summary>
        public float PhysicsInterpolationAlpha { get; set; } = 1f;
        /// <summary>固定步累加器占比 alpha = accumulator / h（[0,1)；可作渲染插值 alpha）。</summary>
        public float PhysicsAccumulatorFraction
        {
            get
            {
                if (_physicsConstraints.Length == 0) return 0f;
                double f = _physicsAccumulator / PhysicsSolver.FixedStep;
                if (f < 0d) return 0f; if (f > 1d) return 1f;
                return (float)f;
            }
        }

        /// <summary>当前活动皮肤（P2-A）；构造时为 default；未知皮肤不会改变它。</summary>
        public SkinData? ActiveSkin { get; private set; }
        /// <summary>当前活动皮肤名（无则空串）。</summary>
        public string ActiveSkinName => ActiveSkin?.Name ?? string.Empty;
        /// <summary>当前活动皮肤名（别名）。</summary>
        public string SkinName => ActiveSkin?.Name ?? string.Empty;

        public Skeleton(SkeletonData data, SkeletonAtlas? atlas = null)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            Atlas = atlas;

            _bones = new Bone[data.Bones.Count];
            for (int i = 0; i < _bones.Length; i++)
            {
                var d = data.Bones[i];
                _bones[i] = new Bone(d);
                if (d.ParentIndex >= 0) _bones[i].Parent = _bones[d.ParentIndex];
            }

            _slots = new Slot[data.Slots.Count];
            for (int i = 0; i < _slots.Length; i++)
            {
                var sd = data.Slots[i];
                _slots[i] = new Slot(sd, _bones[sd.BoneIndex], this);
            }

            _drawOrder = new Slot[_slots.Length];
            Array.Copy(_slots, _drawOrder, _slots.Length);

            // setup 世界矩阵（纯 setup 局部；无约束）：Transform world/relative 的基准（数据不可变，构造一次）。
            _setupWorld = new Affine2D[_bones.Length];
            for (int i = 0; i < _bones.Length; i++)
            {
                Bone b = _bones[i];
                Affine2D local = Affine2D.FromLocal(b.Data.X, b.Data.Y, b.Data.Rotation, b.Data.ScaleX, b.Data.ScaleY, b.Data.ShearX, b.Data.ShearY);
                if (b.Parent == null)
                {
                    local.M31 += data.X;
                    local.M32 += data.Y;
                    _setupWorld[i] = local;
                }
                else
                {
                    _setupWorld[i] = BoneInheritance.Compose(local, _setupWorld[b.Data.ParentIndex], b.Data.Inherit, b.Data.Rotation);
                }
            }

            // 约束实例（P2-B）：按 (order, 文件序) 求解序构建（SkeletonData.SortedConstraints）。
            _constraints = new ConstraintInstance[data.SortedConstraints.Count];
            for (int i = 0; i < _constraints.Length; i++)
            {
                ConstraintData cd = data.SortedConstraints[i];
                if (cd is IkConstraintData ik) _constraints[i] = new IkConstraintInstance(ik, this);
                else if (cd is TransformConstraintData xf) _constraints[i] = new TransformConstraintInstance(xf, this);
                else if (cd is PathConstraintData pc) _constraints[i] = new PathConstraintInstance(pc, this);
                else if (cd is PhysicsConstraintData ph) _constraints[i] = new PhysicsConstraintInstance(ph, this);
                else if (cd is SliderConstraintData sl) _constraints[i] = new SliderConstraintInstance(sl, this);
                else throw new InvalidOperationException("未知约束类型：" + cd.GetType().Name);
                _constraintMap[cd.Name] = _constraints[i];
            }

            // Physics 约束实例（按求解序收集；AdvancePhysics 只推进这些实例的 u/ω）。
            var physicsList = new List<PhysicsConstraintInstance>();
            for (int i = 0; i < _constraints.Length; i++)
                if (_constraints[i] is PhysicsConstraintInstance pi) physicsList.Add(pi);
            _physicsConstraints = physicsList.ToArray();

            // 预解析全部皮肤的附件（region/mesh）；找不到 atlas region 时 Region=null，由绑定校验报错。
            for (int si = 0; si < data.Skins.Count; si++)
            {
                SkinData skin = data.Skins[si];
                foreach (var slotKv in skin.Attachments)
                {
                    foreach (var attKv in slotKv.Value)
                    {
                        AttachmentData ad = attKv.Value;
                        AtlasRegion? region = null;
                        if (atlas != null && (ad is RegionAttachmentData || ad is MeshAttachmentData)) atlas.TryGetRegion(ad.Path, out region);
                        Attachment runtime;
                        if (ad is MeshAttachmentData md) runtime = new MeshAttachment(md, region, _bones);
                        else if (ad is PointAttachmentData pd) runtime = new PointAttachment(pd);
                        else if (ad is BoundingBoxAttachmentData bd) runtime = new BoundingBoxAttachment(bd);
                        else if (ad is PathAttachmentData pathD) runtime = new PathAttachment(pathD);
                        else if (ad is ClippingAttachmentData clipD) runtime = new ClippingAttachment(clipD);
                        else runtime = new RegionAttachment((RegionAttachmentData)ad, region);
                        if (!_attachments.TryGetValue(skin.Name, out Dictionary<string, Dictionary<string, Attachment>>? skinMap))
                            _attachments[skin.Name] = skinMap = new Dictionary<string, Dictionary<string, Attachment>>(StringComparer.Ordinal);
                        if (!skinMap.TryGetValue(slotKv.Key, out Dictionary<string, Attachment>? slotMap))
                            skinMap[slotKv.Key] = slotMap = new Dictionary<string, Attachment>(StringComparer.Ordinal);
                        slotMap[attKv.Key] = runtime;
                    }
                }
            }

            ActiveSkin = data.DefaultSkin;
            SetToSetupPose();
            UpdateWorldTransform();
        }

        /// <summary>
        /// 解析附件（活动皮肤优先，再 default 兜底）。不存在返回 null。
        /// 注意：P2-A 起返回类型为 <see cref="Attachment"/>（region 或 mesh）。
        /// </summary>
        public Attachment? ResolveAttachment(string slotName, string attachmentName)
        {
            if (string.IsNullOrEmpty(slotName) || string.IsNullOrEmpty(attachmentName)) return null;
            string active = ActiveSkin?.Name ?? "default";
            if (_attachments.TryGetValue(active, out Dictionary<string, Dictionary<string, Attachment>>? skinMap)
                && skinMap.TryGetValue(slotName, out Dictionary<string, Attachment>? slotMap)
                && slotMap.TryGetValue(attachmentName, out Attachment? a)) return a;
            if (active != "default" && _attachments.TryGetValue("default", out skinMap)
                && skinMap.TryGetValue(slotName, out slotMap)
                && slotMap.TryGetValue(attachmentName, out a)) return a;
            return null;
        }

        /// <summary>
        /// 切换活动皮肤（null/空 = default）。未知皮肤：DebugLog.Warn 并返回 false，活动皮肤保持原状。
        /// 成功后按各插槽**当前 AttachmentName** 用新皮肤重新解析（活动皮肤→default；找不到则 CurrentAttachment=null 但保留名字）。
        /// 不改变 Slot.Color、不改变 draw order。
        /// </summary>
        public bool SetSkin(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) name = "default";
            if (!Data.TryGetSkin(name!, out SkinData skin))
            {
                DebugLog.Warn("[Skeletal] 未知皮肤：" + name + "（保持当前皮肤 " + (ActiveSkin?.Name ?? "<none>") + "）。");
                return false;
            }

            ActiveSkin = skin;
            for (int i = 0; i < _slots.Length; i++)
            {
                Slot slot = _slots[i];
                slot.SetAttachment(slot.AttachmentName);
            }
            return true;
        }

        /// <summary>回到 setup：全部骨（含 Inherit=Data.Inherit）+ 全部插槽（颜色/附件名按当前皮肤）+ DrawOrder 回 setup 序 + 清空 deform 缓冲。</summary>
        public void SetToSetupPose()
        {
            SetBonesToSetupPose();
            SetSlotsToSetupPose();
            ResetDrawOrder();
            _deformOffsets.Clear();
            // 约束 mix 时间轴覆盖：清回 Data 声明值（默认 1）；状态机 Apply 的 timelines 随后重写。
            for (int i = 0; i < _constraints.Length; i++) _constraints[i].ResetRuntimeOverrides();
            // Physics：本姿态代次重新捕获 base（不清 u/ω —— 每帧 state.Apply 都会调本方法，不能因此重置物理积分）。
            for (int i = 0; i < _physicsConstraints.Length; i++) PhysicsSolver.ResetCapture(_physicsConstraints[i]);
        }

        /// <summary>
        /// 推进 Physics 约束固定子步（P3a-2）：h=1/120s，单次最多 8 步，多余丢弃并计数；
        /// 先刷新世界矩阵（父骨惯性采样），再按固定步积分 u/ω；不写姿态（随后 UpdateWorldTransform 才应用 base+u）。
        /// 应在每帧 state.Apply 之后、UpdateWorldTransform 之前调用；dt≤0/NaN/∞ 不推进。
        /// </summary>
        public void AdvancePhysics(double deltaSeconds)
        {
            if (_physicsConstraints.Length == 0) return;
            if (!(deltaSeconds > 0d) || double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds)) return;
            // 用当前局部姿态刷新 World（含此前已应用的 physics 偏移）供父骨世界加速度采样；
            // 本方法不求解约束、不改 PoseVersion；之后的 UpdateWorldTransform 会重新全量计算并应用 base+u。
            ComputeAllWorldTransforms();
            for (int i = 0; i < _physicsConstraints.Length; i++)
                PhysicsSolver.PrepareInertia(this, _physicsConstraints[i], deltaSeconds);
            // P4 插值：先令 previous=current（0 步时保持）；每步前把当前值拷为 previous → 循环后 previous=最后一步之前的状态。
            for (int i = 0; i < _physicsConstraints.Length; i++)
                Array.Copy(_physicsConstraints[i].Offsets, _physicsConstraints[i].PreviousOffsets, 5);

            const double eps = 1e-12;
            _physicsAccumulator += deltaSeconds;
            int steps = 0;
            while (_physicsAccumulator + eps >= PhysicsSolver.FixedStep && steps < PhysicsSolver.MaxStepsPerAdvance)
            {
                for (int i = 0; i < _physicsConstraints.Length; i++)
                    Array.Copy(_physicsConstraints[i].Offsets, _physicsConstraints[i].PreviousOffsets, 5);
                for (int i = 0; i < _physicsConstraints.Length; i++)
                    PhysicsSolver.Step(this, _physicsConstraints[i], PhysicsSolver.FixedStep);
                _physicsAccumulator -= PhysicsSolver.FixedStep;
                if (_physicsAccumulator < 0d) _physicsAccumulator = 0d;
                steps++;
            }
            if (_physicsAccumulator + eps >= PhysicsSolver.FixedStep)
            {
                int drop = (int)((_physicsAccumulator + eps) / PhysicsSolver.FixedStep);
                _physicsDroppedStepCount += drop;
                _physicsAccumulator -= drop * PhysicsSolver.FixedStep;
                if (_physicsAccumulator < 0d) _physicsAccumulator = 0d;
            }
            _physicsStepCount += steps;
        }

        /// <summary>清空全部 Physics 约束状态（u/ω/惯性采样/累加器/计数）；base 捕获保留，下次 Update 得 base+0。</summary>
        public void ResetPhysicsState()
        {
            for (int i = 0; i < _physicsConstraints.Length; i++) _physicsConstraints[i].ResetState();
            _physicsAccumulator = 0d;
            _physicsStepCount = 0;
            _physicsDroppedStepCount = 0;
        }

        /// <summary>DrawOrder 恢复 setup 顺序（Slots 索引序）。</summary>
        public void ResetDrawOrder()
        {
            for (int i = 0; i < _drawOrder.Length; i++) _drawOrder[i] = _slots[i];
        }

        /// <summary>
        /// 应用 drawOrder 时间轴的一个 key（2026-12-22 对齐官方 DrawOrderTimeline 语义）：
        /// offsets 的 offset 是相对**原始 setup 槽索引**的目标位移（target = slotIndex + offset），不是当前动态下标；
        /// 按 slotIndex 升序将显式变化的槽放到目标位，未移动槽按原顺序回填。offsets null/空 → 恢复 setup 顺序。
        /// </summary>
        public void ApplyDrawOrderOffsets(IReadOnlyList<DrawOrderOffset>? offsets)
        {
            ResetDrawOrder();
            if (offsets == null || offsets.Count == 0) return;
            int n = _drawOrder.Length;
            if (n == 0 || offsets.Count > n) return;
            // 官方导出按 slotIndex 升序；这里排序保证输入的 offsets 顺序不影响结果。
            var ordered = new List<DrawOrderOffset>(offsets);
            ordered.Sort((a, b) => a.SlotIndex.CompareTo(b.SlotIndex));
            var drawOrder = new int[n];
            for (int i = 0; i < n; i++) drawOrder[i] = -1;
            var unchanged = new int[n - ordered.Count];
            int originalIndex = 0, unchangedIndex = 0;
            for (int k = 0; k < ordered.Count; k++)
            {
                DrawOrderOffset o = ordered[k];
                if (o.SlotIndex < originalIndex || o.SlotIndex >= n) { ResetDrawOrder(); return; }
                while (originalIndex != o.SlotIndex) unchanged[unchangedIndex++] = originalIndex++;
                int target = originalIndex + o.Offset;
                if (target < 0 || target >= n) { ResetDrawOrder(); return; }
                if (drawOrder[target] != -1) { ResetDrawOrder(); return; }
                drawOrder[target] = originalIndex++;
            }
            while (originalIndex < n) unchanged[unchangedIndex++] = originalIndex++;
            for (int i = n - 1; i >= 0; i--)
            {
                if (drawOrder[i] == -1)
                {
                    if (unchangedIndex <= 0) { ResetDrawOrder(); return; }
                    drawOrder[i] = unchanged[--unchangedIndex];
                }
            }
            for (int i = 0; i < n; i++) _drawOrder[i] = _slots[drawOrder[i]];
        }

        /// <summary>2026-12-21：drawOrderFolder 应用：在当前 DrawOrder 中找出 folderSlots 占据的位置，仅在这些位置按 order 重排（null=slot index 升序/setup 序）。</summary>
        public void ApplyDrawOrderFolder(int[] folderSlots, int[]? order)
        {
            if (folderSlots == null || folderSlots.Length == 0) return;
            int n = _drawOrder.Length;
            var inFolder = new HashSet<int>();
            for (int k = 0; k < folderSlots.Length; k++) inFolder.Add(folderSlots[k]);
            var pos = new List<int>(folderSlots.Length);
            for (int i = 0; i < n; i++) if (inFolder.Contains(_drawOrder[i].Index)) pos.Add(i);
            if (pos.Count != folderSlots.Length) return;
            int[] use = order != null && order.Length == folderSlots.Length ? order : (int[])folderSlots.Clone();
            for (int k = 0; k < use.Length; k++) if (use[k] < 0 || use[k] >= n) return;
            for (int k = 0; k < pos.Count; k++) _drawOrder[pos[k]] = _slots[use[k]];
        }

        internal static string DeformKey(int slotIndex, string attachmentKey)
            => slotIndex.ToString(CultureInfo.InvariantCulture) + '\u0003' + attachmentKey;

        /// <summary>当前 deform 偏移（长度：unweighted 2V / weighted 2I；无则 null）；返回副本，修改不影响骨架。key=(slotIndex, attachmentKey)。</summary>
        public float[]? GetDeformOffsets(int slotIndex, string attachmentKey)
        {
            if (attachmentKey == null) return null;
            return _deformOffsets.TryGetValue(DeformKey(slotIndex, attachmentKey), out float[]? arr) ? (float[])arr.Clone() : null;
        }

        /// <summary>内部：供 MeshAttachment 读取（要求长度 == 2×vertexCount，否则视为不适用）。</summary>
        internal float[]? GetDeformOffsetsInternal(int slotIndex, string attachmentKey, int deformLength)
        {
            if (attachmentKey == null) return null;
            if (_deformOffsets.TryGetValue(DeformKey(slotIndex, attachmentKey), out float[]? arr) && arr.Length == deformLength) return arr;
            return null;
        }

        /// <summary>P4：供 MeshAttachment 用已缓存 key 读取（0 分配）。</summary>
        internal float[]? GetDeformOffsetsInternalByKey(string deformKey, int deformLength)
        {
            if (!_deformOffsets.TryGetValue(deformKey, out float[]? arr)) return null;
            if (deformLength > 0 && arr.Length != deformLength) return null;
            return arr;
            return null;
        }

        internal void SetDeformOffsets(int slotIndex, string attachmentKey, float[] offsets)
        {
            _deformOffsets[DeformKey(slotIndex, attachmentKey)] = offsets;
        }

        internal void RemoveDeformOffsets(int slotIndex, string attachmentKey)
        {
            _deformOffsets.Remove(DeformKey(slotIndex, attachmentKey));
        }

        /// <summary>清空全部 deform 偏移（DrawOrder/颜色/Inherit 不变）。</summary>
        public void ClearDeformOffsets() => _deformOffsets.Clear();

        public void SetBonesToSetupPose()
        {
            for (int i = 0; i < _bones.Length; i++) _bones[i].SetToSetupPose();
        }

        public void SetSlotsToSetupPose()
        {
            for (int i = 0; i < _slots.Length; i++) _slots[i].SetToSetupPose();
        }

        /// <summary>按 setup 数据计算的世界矩阵（无约束、无动画）；供 Transform world/relative 基准。只读。</summary>
        public Affine2D GetSetupWorld(int boneIndex)
        {
            if ((uint)boneIndex >= (uint)_setupWorld.Length) throw new ArgumentOutOfRangeException(nameof(boneIndex));
            return _setupWorld[boneIndex];
        }

        /// <summary>按 DataIndex（constraints[] 文件序）查约束实例；不存在返回 null（约束 mix 时间轴链混合用）。</summary>
        internal ConstraintInstance? GetConstraintByDataIndex(int dataIndex)
        {
            for (int i = 0; i < _constraints.Length; i++) if (_constraints[i].DataIndex == dataIndex) return _constraints[i];
            return null;
        }

        /// <summary>按名查约束实例；不存在返回 false。</summary>
        public bool TryGetConstraint(string name, out ConstraintInstance constraint)
        {
            if (name != null && _constraintMap.TryGetValue(name, out ConstraintInstance? c)) { constraint = c; return true; }
            constraint = null!;
            return false;
        }

        /// <summary>内部：Path 约束在平移/旋转写回途中按需全量重算世界（不递增 PoseVersion，不调用约束）。</summary>
        /// <summary>2026-12-21：physics reset 时间点触发。dataIndex=-1 重置全部 Physics；否则匹配 ConstraintData.DataIndex。</summary>
        internal void ResetPhysicsForAnimation(int dataIndex)
        {
            for (int i = 0; i < _physicsConstraints.Length; i++)
            {
                PhysicsConstraintInstance pc = _physicsConstraints[i];
                if (dataIndex >= 0 && pc.Data.DataIndex != dataIndex) continue;
                pc.ResetState();
                PhysicsSolver.ResetCapture(pc);
            }
        }

        internal void RecomputeWorldTransformsNow() => ComputeAllWorldTransforms();

        private void ComputeAllWorldTransforms()
        {
            for (int i = 0; i < _bones.Length; i++)
            {
                Bone b = _bones[i];
                if (b.Parent == null) b.UpdateWorldTransform(default, false, Data.X, Data.Y);
                else b.UpdateWorldTransform(b.Parent.World, true, Data.X, Data.Y);
            }
        }

        /// <summary>
        /// 计算世界矩阵并求解约束（P2-B）：先全量正序算 world；再按 SortedConstraints 的 (order, 文件序) 顺序逐个求解，
        /// 每个约束后全量重算 world；最后 PoseVersion++（每次调用只 +1）。
        /// 无约束时与 P1/P2-A 完全等价（一次全量 world + PoseVersion++）。
        /// </summary>
        public void UpdateWorldTransform()
        {
            ComputeAllWorldTransforms();
            for (int i = 0; i < _constraints.Length; i++)
            {
                _constraints[i].Solve(this);
                ComputeAllWorldTransforms();
            }
            PoseVersion++;
        }

        public Bone? FindBone(string name)
        {
            int i = Data.FindBoneIndex(name);
            return i >= 0 ? _bones[i] : null;
        }

        public Slot? FindSlot(string name)
        {
            int i = Data.FindSlotIndex(name);
            return i >= 0 ? _slots[i] : null;
        }

        /// <summary>
        /// 把指定插槽当前附件的世界顶点写入 destination（skeleton 空间）。
        /// region 需 destination.Length ≥ 4；mesh 需 ≥ VertexCount（不足抛 ArgumentException）；无附件返回 false 且不写。
        /// </summary>
        public bool ComputeWorldVertices(int slotIndex, Span<Vector2> destination)
        {
            if ((uint)slotIndex >= (uint)_slots.Length) throw new ArgumentOutOfRangeException(nameof(slotIndex));
            Slot slot = _slots[slotIndex];
            Attachment? att = slot.CurrentAttachment;
            if (att == null) return false;
            if (att is RegionAttachment region)
            {
                region.ComputeWorldVertices(slot.Bone, destination);
                return true;
            }
            if (att is MeshAttachment mesh)
            {
                mesh.ComputeWorldVertices(slot, destination);
                return true;
            }
            if (att is BoundingBoxAttachment bbox)
            {
                bbox.ComputeWorldVertices(slot, destination);
                return true;
            }
            if (att is PathAttachment pathAtt)
            {
                pathAtt.ComputeWorldVertices(slot, destination);
                return true;
            }
            if (att is ClippingAttachment clipAtt)
            {
                clipAtt.ComputeWorldVertices(slot, destination);
                return true;
            }
            return false;
        }
    }
}
