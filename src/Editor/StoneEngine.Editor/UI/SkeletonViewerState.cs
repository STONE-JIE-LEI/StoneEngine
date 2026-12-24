using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StoneEngine.Core;
using StoneEngine.Skeletal;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;

namespace StoneEngine.Editor.UI
{
    /// <summary>骨骼预览加载结果（纯数据；无 ImGui 依赖）。</summary>
    public sealed class SkeletonViewerLoadResult
    {
        public SkeletonData? Data { get; set; }
        public string? Error { get; set; }
        public List<string> Warnings { get; } = new();
        public bool Ok => Data != null && string.IsNullOrEmpty(Error);
    }

    /// <summary>
    /// 只读骨骼预览的资产加载（P4）：文件字节 → 运行时统一的 <see cref="SkeletonDataLoader"/> 构造入口
    /// （内部按 STSK 魔数自动分派 <see cref="SkeletalBinaryCodec"/> 二进制 / <see cref="SkeletonJsonReader"/> JSON；
    /// <c>.skelb</c> 可读，扩展名保持 .skelb 却缺魔数 → BAD_MAGIC）。
    /// 失败（含 BAD_MAGIC/解析错误）→ 返回 <see cref="SkeletonViewerLoadResult.Error"/> 而不抛。
    /// </summary>
    public static class SkeletonViewerLoader
    {
        public static SkeletonViewerLoadResult LoadFromFile(string? uri)
        {
            var result = new SkeletonViewerLoadResult();
            if (string.IsNullOrWhiteSpace(uri)) { result.Error = "骨骼资产路径为空。"; return result; }
            if (!File.Exists(uri)) { result.Error = "找不到骨骼资产：" + uri; return result; }
            try
            {
                byte[] bytes = File.ReadAllBytes(uri!);
                if (bytes.Length == 0) { result.Error = "骨骼资产为空：" + uri; return result; }
                // P4（task-47 已落盘）：统一走 SkeletonDataLoader → STSK 二进制 / JSON 自动分派（.skelb / .skel 同名二进制都可）。
                var ctx = new ResourceContext
                {
                    Uri = uri!,
                    BaseDirectory = Path.GetDirectoryName(Path.GetFullPath(uri!)) ?? string.Empty,
                };
                result.Data = new SkeletonDataLoader().Construct(bytes, ctx);
            }
            catch (SkeletonLoadException ex)
            {
                result.Error = $"骨骼资产解析失败：{ex.Message}";
            }
            catch (Exception ex)
            {
                result.Error = $"骨骼资产解析失败：{ex.GetType().Name}: {ex.Message}";
            }
            return result;
        }

        /// <summary>纯文本入口（无头测试 / 粘贴文本预览）。</summary>
        public static SkeletonViewerLoadResult LoadFromJsonText(string json, string sourceName = "inline.skel", string assetName = "skeleton")
        {
            var result = new SkeletonViewerLoadResult();
            try { result.Data = SkeletonJsonReader.Parse(json, sourceName, assetName); }
            catch (Exception ex) { result.Error = $"骨骼资产解析失败：{ex.GetType().Name}: {ex.Message}"; }
            return result;
        }
    }

    /// <summary>当前动画事件时间轴上的一个标记（时间 + 事件名）。</summary>
    public readonly struct SkeletonViewerEventMarker
    {
        public double Time { get; }
        public string Name { get; }
        public SkeletonViewerEventMarker(double time, string name) { Time = time; Name = name ?? string.Empty; }
    }

    /// <summary>预览播放期间触发过的一条事件日志。</summary>
    public sealed class SkeletonViewerEventLogEntry
    {
        public string Animation { get; init; } = string.Empty;
        public double Time { get; init; }
        public string Name { get; init; } = string.Empty;
    }

    /// <summary>插槽行（只读快照）。</summary>
    public sealed class SkeletonViewerSlotInfo
    {
        public int Index { get; init; }
        public string Name { get; init; } = string.Empty;
        public string BoneName { get; init; } = string.Empty;
        public string AttachmentName { get; init; } = string.Empty;
        public string AttachmentKind { get; init; } = string.Empty;
        public string ColorHex { get; init; } = string.Empty;
        public string DarkColorHex { get; init; } = string.Empty;
        public string Blend { get; init; } = string.Empty;
    }

    /// <summary>骨骼行（只读快照：当前姿态局部变换 + 世界位置/旋转/骨尖）。</summary>
    public sealed class SkeletonViewerBoneInfo
    {
        public int Index { get; init; }
        public string Name { get; init; } = string.Empty;
        public string ParentName { get; init; } = string.Empty;
        public int ParentIndex { get; init; } = -1;
        public int Depth { get; init; }
        public int ChildCount { get; init; }
        public float Length { get; init; }
        public string Inherit { get; init; } = string.Empty;
        public float X { get; init; }
        public float Y { get; init; }
        public float RotationDeg { get; init; }
        public float ScaleX { get; init; }
        public float ScaleY { get; init; }
        public float ShearXDeg { get; init; }
        public float ShearYDeg { get; init; }
        public float WorldX { get; init; }
        public float WorldY { get; init; }
        public float WorldRotationDeg { get; init; }
        public float TipWorldX { get; init; }
        public float TipWorldY { get; init; }
        public bool IsRoot => ParentIndex < 0;
    }

    /// <summary>动画时间轴的一行（只读）。</summary>
    public sealed class SkeletonViewerTimelineInfo
    {
        public string Kind { get; init; } = string.Empty;
        public string Target { get; init; } = string.Empty;
        public int KeyframeCount { get; init; }
    }

    /// <summary>当前/指定动画的只读详情（时长、轨道计数、逐时间轴摘要、事件标记）。</summary>
    public sealed class SkeletonViewerAnimationDetail
    {
        public string Name { get; init; } = string.Empty;
        public double Duration { get; init; }
        public int KeyframeCount { get; init; }
        public int TimelineCount { get; init; }
        public int BoneTimelineCount { get; init; }
        public int AttachmentTimelineCount { get; init; }
        public int SlotColorTimelineCount { get; init; }
        public int InheritTimelineCount { get; init; }
        public int DeformTimelineCount { get; init; }
        public int DrawOrderTimelineCount { get; init; }
        public int ConstraintTimelineCount { get; init; }
        public int EventCount { get; init; }
        public IReadOnlyList<SkeletonViewerTimelineInfo> Timelines { get; init; } = Array.Empty<SkeletonViewerTimelineInfo>();
        public IReadOnlyList<SkeletonViewerEventMarker> Events { get; init; } = Array.Empty<SkeletonViewerEventMarker>();
    }

    /// <summary>约束行（只读）。</summary>
    public sealed class SkeletonViewerConstraintInfo
    {
        public string Name { get; init; } = string.Empty;
        public string Type { get; init; } = string.Empty;
        public int Order { get; init; }
        public int DataIndex { get; init; }
        public string Summary { get; init; } = string.Empty;
    }
    /// <summary>调试叠加用的世界空间包围盒。</summary>
    public readonly struct SkeletonViewerBounds
    {
        public double MinX { get; } public double MinY { get; } public double MaxX { get; } public double MaxY { get; }
        public double Width => MaxX - MinX; public double Height => MaxY - MinY;
        public SkeletonViewerBounds(double minX, double minY, double maxX, double maxY)
        { MinX = minX; MinY = minY; MaxX = maxX; MaxY = maxY; }
    }

    /// <summary>
    /// 骨骼预览的<b>纯状态层</b>（无 ImGui / 无 GPU / 无文件写入）——可由 ConsoleVerify 无头驱动。
    /// <para>
    /// 只读：只装载资产并推进一份独立的 <see cref="SkeletalAnimationState"/> + <see cref="Skeleton"/> 预览副本；
    /// <b>不保存关键帧、不写回任何资产、不触碰场景里的 SkeletonRenderer</b>。
    /// </para>
    /// <para>
    /// 循环策略：预览面板自己的 <see cref="Loop"/>（默认 true）；与状态机/Animator 的循环互不影响。
    /// </para>
    /// </summary>
    public sealed class SkeletonViewerState
    {
        private const int MaxEventLog = 64;

        private readonly Skeleton _skeleton;
        private readonly SkeletalAnimationState _state;
        private readonly List<SkeletonViewerEventLogEntry> _eventLog = new();
        private List<SkeletonViewerEventMarker> _markers = new();
        private string? _currentAnimation;
        private bool _playing = true;
        private float _speed = 1f;
        private bool _loop = true;

        public SkeletonViewerState(SkeletonData data, string sourcePath = "", IEnumerable<string>? warnings = null, SkeletonAtlas? atlas = null)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            SourcePath = sourcePath ?? string.Empty;
            Warnings = warnings != null ? warnings.ToList() : new List<string>();
            // 2026-12-22 修复：预览必须用 **带 atlas 的 Skeleton** 构造。RegionAttachment 的裁剪(trim)几何在构造时由
            // AtlasRegion.OriginalWidth/Height/Offset 决定；旧实现 new Skeleton(data) 无图集 → 裁剪区域用原图整尺寸
            // 四边形（如 front_right_arm_2: 155×59 而非裁剪后 151×41）→ 贴图被拉大；实际场景 SkeletonRenderer 带图集所以正常。
            _skeleton = new Skeleton(data, atlas);
            _state = new SkeletalAnimationState(data);
            Animations = data.AnimationList.Select(a => a.Name).ToList();
            Skins = data.Skins.Select(s => s.Name).ToList();
            if (Animations.Count > 0) SelectAnimation(Animations[0]);
            else ApplyPose();
            SelectedBoneIndex = _skeleton.Bones.Count > 0 ? 0 : -1;
        }

        public SkeletonData Data { get; }
        public Skeleton Skeleton => _skeleton;
        public SkeletalAnimationState AnimationState => _state;
        public string SourcePath { get; }
        public IReadOnlyList<string> Warnings { get; }
        public IReadOnlyList<string> Animations { get; }
        public IReadOnlyList<string> Skins { get; }
        public string? CurrentAnimation => _currentAnimation;
        public string SkinName => _skeleton.ActiveSkinName;
        public string BoneCountText => $"{Data.Bones.Count} 骨 / {Data.Slots.Count} 槽 / {Data.Skins.Count} 皮 / {Data.Animations.Count} 动画";

        /// <summary>只读预览（永不写回资产）。</summary>
        public bool IsReadOnly => true;

        public bool IsPlaying => _playing;

        /// <summary>预览播放速率（0..8；写入当前 track0 条目 TimeScale）。</summary>
        public float Speed
        {
            get => _speed;
            set
            {
                float v = float.IsFinite(value) ? Math.Clamp(value, 0f, 8f) : 1f;
                _speed = v;
                SkeletonTrackEntry? e = _state.GetCurrent(0);
                if (e != null) e.TimeScale = v;
            }
        }

        /// <summary>预览循环开关（默认 true；切换时保持当前时间重播同一动画）。</summary>
        public bool Loop
        {
            get => _loop;
            set
            {
                if (_loop == value) return;
                _loop = value;
                ReapplyAtCurrentTime();
            }
        }

        /// <summary>当前采样时间（loop 取当前圈；once 夹到 duration）。</summary>
        public double Time
        {
            get
            {
                SkeletonTrackEntry? e = _state.GetCurrent(0);
                return e == null || e.IsEmpty ? 0d : e.LocalTime;
            }
        }

        public double Duration
        {
            get
            {
                SkeletonTrackEntry? e = _state.GetCurrent(0);
                return e == null || e.IsEmpty ? 0d : e.Duration;
            }
        }

        public float NormalizedTime
        {
            get
            {
                double d = Duration;
                if (d <= 0d) return 0f;
                double n = Time / d;
                return (float)Math.Clamp(n, 0d, 1d);
            }
        }

        public bool IsAtEnd => !_loop && Duration > 0d && Time >= Duration - 1e-9d;

        /// <summary>当前动画事件时间轴的标记（时间 + 名字）；切换动画时刷新。</summary>
        public IReadOnlyList<SkeletonViewerEventMarker> EventMarkers => _markers;

        /// <summary>预览播放期间触发的事件日志（最多保留最近 64 条；Seek 清空）。</summary>
        public IReadOnlyList<SkeletonViewerEventLogEntry> EventLog => _eventLog;

        // ==================== 调试叠加开关（只影响面板绘制，不改数据） ====================
        /// <summary>是否显示贴图预览（默认开；无图集/纹理时自动回退线框，不影响只读数据）。</summary>
        public bool ShowTexture { get; set; } = true;
        // 2026-12-22 简洁预览默认：只显示贴图本体；骨骼/插槽/骨名/包围盒/事件刻度全部默认关，需要时从工具栏「叠加层」打开。
        public bool ShowBones { get; set; } = false;
        public bool ShowSlots { get; set; } = false;
        public bool ShowBounds { get; set; } = false;
        public bool ShowBoneNames { get; set; } = false;
        public bool ShowEventMarkers { get; set; } = false;
        /// <summary>面板中点选的插槽索引（<0 = 未选；仅高亮）。</summary>
        public int SelectedSlotIndex { get; set; } = -1;

        /// <summary>骨骼树/线框预览中选中的骨骼索引（<0 = 未选；只读详情显示该骨；不改数据）。</summary>
        public int SelectedBoneIndex { get; set; } = -1;

        // ==================== 资产浏览 / 切换 ====================
        public bool SelectAnimation(string name)
        {
            if (string.IsNullOrEmpty(name) || !Data.TryGetAnimation(name, out AnimationData? anim)) return false;
            _currentAnimation = name;
            _state.ClearTracks();
            _state.Events.Clear();
            SkeletonTrackEntry e = _state.SetAnimation(0, name, _loop, 0f);
            e.TimeScale = _speed;
            _state.Seek(0, 0d);
            _eventLog.Clear();
            _markers = anim.EventTimeline == null
                ? new List<SkeletonViewerEventMarker>()
                : anim.EventTimeline.Times.Select((t, i) => new SkeletonViewerEventMarker(t, anim.EventTimeline.Names[i])).ToList();
            ApplyPose();
            return true;
        }

        public bool SelectSkin(string name)
        {
            if (string.IsNullOrEmpty(name) || !_skeleton.SetSkin(name)) return false;
            // 换肤后按当前动画/时间重评姿态（皮肤的 setup 附件由 SetToSetupPose 按活动皮肤解析）。
            ApplyPose();
            return true;
        }

        // ==================== 传输控制 ====================
        public void Play()
        {
            if (_currentAnimation == null)
            {
                if (Animations.Count > 0) SelectAnimation(Animations[0]);
                return;
            }
            if (IsAtEnd) Seek(0d);
            _playing = true;
        }

        public void Pause() => _playing = false;

        public void Replay()
        {
            if (_currentAnimation == null) return;
            Seek(0d);
            _playing = true;
        }

        /// <summary>拖动时间轴：把当前动画定位到 <paramref name="seconds"/>（loop 取模；once clamp）。不改变播放/暂停状态。</summary>
        public void Seek(double seconds)
        {
            if (_currentAnimation == null) return;
            double dur = Duration;
            double t = seconds;
            if (double.IsNaN(t) || double.IsInfinity(t)) t = 0d;
            if (dur > 0d)
            {
                if (_loop) { t %= dur; if (t < 0d) t += dur; }
                else t = Math.Clamp(t, 0d, dur);
            }
            else t = 0d;
            _state.Seek(0, t);
            _state.Events.Clear();
            _eventLog.Clear();
            ApplyPose();
        }

        /// <summary>按帧步进（默认 30fps）：暂停播放并 Seek 到 Time + frames/fps（负值后退）。</summary>
        public void StepFrames(int frames, double fps = 30d)
        {
            if (_currentAnimation == null || fps <= 0d) return;
            _playing = false;
            Seek(Time + frames / fps);
        }

        /// <summary>推进预览（<paramref name="dtSeconds"/> 为真实秒；速率由 <see cref="Speed"/> 写入 track0 TimeScale）。</summary>
        public void Advance(double dtSeconds)
        {
            if (!_playing || _currentAnimation == null) return;
            if (!double.IsFinite(dtSeconds) || dtSeconds <= 0d) return;
            _state.Update(dtSeconds);
            SkeletonTrackEntry? e = _state.GetCurrent(0);
            if (e == null || e.IsEmpty) return;
            _state.Apply(_skeleton);
            double simDt = dtSeconds * Math.Max(0d, _speed);
            _skeleton.AdvancePhysics(simDt);
            _skeleton.UpdateWorldTransform();
            DrainEvents();
            if (!_loop && e.IsComplete) _playing = false;
        }

        private void DrainEvents()
        {
            SkeletonEventQueue q = _state.Events;
            if (q.Count == 0) return;
            for (int i = 0; i < q.Count; i++)
            {
                SkeletonEvent evt = q[i];
                if (_eventLog.Count >= MaxEventLog) _eventLog.RemoveAt(0);
                _eventLog.Add(new SkeletonViewerEventLogEntry { Animation = _currentAnimation ?? string.Empty, Time = evt.Time, Name = evt.Name });
            }
            q.Clear();
        }

        private void ReapplyAtCurrentTime()
        {
            if (_currentAnimation == null) return;
            double t = Time;
            _state.ClearTracks();
            _state.Events.Clear();
            SkeletonTrackEntry e = _state.SetAnimation(0, _currentAnimation, _loop, 0f);
            e.TimeScale = _speed;
            double dur = e.Duration;
            if (dur > 0d) { if (_loop) { t %= dur; if (t < 0d) t += dur; } else t = Math.Clamp(t, 0d, dur); }
            else t = 0d;
            _state.Seek(0, t);
            ApplyPose();
        }

        private void ApplyPose()
        {
            _state.Apply(_skeleton);
            _skeleton.UpdateWorldTransform();
        }

        // ==================== 只读快照（供面板显示 / 测试） ====================
        public IReadOnlyList<SkeletonViewerSlotInfo> GetSlots()
        {
            var list = new List<SkeletonViewerSlotInfo>(_skeleton.Slots.Count);
            for (int i = 0; i < _skeleton.Slots.Count; i++)
            {
                Slot slot = _skeleton.Slots[i];
                Attachment? att = slot.CurrentAttachment;
                list.Add(new SkeletonViewerSlotInfo
                {
                    Index = i,
                    Name = slot.Name,
                    BoneName = slot.Bone.Data.Name,
                    AttachmentName = slot.AttachmentName ?? string.Empty,
                    AttachmentKind = KindOf(att),
                    ColorHex = Hex(slot.Color),
                    DarkColorHex = Hex(slot.DarkColor),
                    Blend = slot.Blend.ToString(),
                });
            }
            return list;
        }

        // ==================== 详情快照（只读；供右侧「骨骼 / 动画 / 约束 / 概览」页与无头测试） ====================

        /// <summary>当前姿态的全部骨骼（保序；含层级深度/父子/局部变换/世界位置旋转/骨尖）。</summary>
        public IReadOnlyList<SkeletonViewerBoneInfo> GetBones()
        {
            IReadOnlyList<Bone> bones = _skeleton.Bones;
            int n = bones.Count;
            var childCounts = new int[n];
            for (int i = 0; i < n; i++)
            {
                int p = bones[i].Data.ParentIndex;
                if (p >= 0 && p < n) childCounts[p]++;
            }
            var list = new List<SkeletonViewerBoneInfo>(n);
            for (int i = 0; i < n; i++)
            {
                Bone bone = bones[i];
                BoneData d = bone.Data;
                int depth = 0;
                for (Bone? p = bone.Parent; p != null; p = p.Parent) depth++;
                list.Add(new SkeletonViewerBoneInfo
                {
                    Index = i,
                    Name = d.Name,
                    ParentName = bone.Parent?.Data.Name ?? string.Empty,
                    ParentIndex = d.ParentIndex,
                    Depth = depth,
                    ChildCount = childCounts[i],
                    Length = d.Length,
                    Inherit = d.Inherit.ToString(),
                    X = bone.X,
                    Y = bone.Y,
                    RotationDeg = (float)(bone.Rotation * 180.0 / Math.PI),
                    ScaleX = bone.ScaleX,
                    ScaleY = bone.ScaleY,
                    ShearXDeg = (float)(bone.ShearX * 180.0 / Math.PI),
                    ShearYDeg = (float)(bone.ShearY * 180.0 / Math.PI),
                    WorldX = bone.WorldX,
                    WorldY = bone.WorldY,
                    WorldRotationDeg = (float)(Math.Atan2(bone.World.M12, bone.World.M11) * 180.0 / Math.PI),
                    TipWorldX = bone.WorldX + bone.World.M11 * d.Length,
                    TipWorldY = bone.WorldY + bone.World.M12 * d.Length,
                });
            }
            return list;
        }

        /// <summary>指定（默认当前）动画的只读详情：分类计数 + 逐时间轴摘要 + 事件标记；找不到返回 null。</summary>
        public SkeletonViewerAnimationDetail? GetAnimationDetail(string? name = null)
        {
            string key = name ?? _currentAnimation ?? string.Empty;
            if (key.Length == 0 || !Data.TryGetAnimation(key, out AnimationData? anim)) return null;
            var timelines = new List<SkeletonViewerTimelineInfo>(anim.Timelines.Count);
            for (int i = 0; i < anim.Timelines.Count; i++) timelines.Add(DescribeTimeline(anim.Timelines[i]));
            var events = new List<SkeletonViewerEventMarker>();
            if (anim.EventTimeline != null)
                for (int i = 0; i < anim.EventTimeline.Times.Count; i++) events.Add(new SkeletonViewerEventMarker(anim.EventTimeline.Times[i], anim.EventTimeline.Names[i]));
            return new SkeletonViewerAnimationDetail
            {
                Name = anim.Name,
                Duration = anim.Duration,
                KeyframeCount = anim.KeyframeCount,
                TimelineCount = anim.Timelines.Count,
                BoneTimelineCount = anim.BoneTimelineCount,
                AttachmentTimelineCount = anim.AttachmentTimelineCount,
                SlotColorTimelineCount = anim.SlotColorTimelineCount,
                InheritTimelineCount = anim.InheritTimelineCount,
                DeformTimelineCount = anim.DeformTimelineCount,
                DrawOrderTimelineCount = anim.DrawOrderTimelineCount,
                ConstraintTimelineCount = anim.ConstraintTimelineCount,
                EventCount = anim.EventTimeline?.KeyframeCount ?? 0,
                Timelines = timelines,
                Events = events,
            };
        }

        private SkeletonViewerTimelineInfo DescribeTimeline(SkeletonTimeline t)
        {
            switch (t)
            {
                case BoneTimeline bt:
                    return new SkeletonViewerTimelineInfo { Kind = "骨骼", Target = BoneName(bt.BoneIndex) + " · " + bt.Channel, KeyframeCount = t.KeyframeCount };
                case AttachmentTimeline at:
                    return new SkeletonViewerTimelineInfo { Kind = "附件", Target = SlotName(at.SlotIndex), KeyframeCount = t.KeyframeCount };
                case SlotColorTimeline ct:
                    return new SkeletonViewerTimelineInfo { Kind = "槽颜色", Target = SlotName(ct.SlotIndex) + " · " + ct.Kind, KeyframeCount = t.KeyframeCount };
                case InheritTimeline it:
                    return new SkeletonViewerTimelineInfo { Kind = "继承", Target = BoneName(it.BoneIndex), KeyframeCount = t.KeyframeCount };
                case DeformTimeline dt:
                    return new SkeletonViewerTimelineInfo { Kind = "deform", Target = dt.SlotName + " / " + dt.AttachmentKey, KeyframeCount = t.KeyframeCount };
                case DrawOrderTimeline:
                    return new SkeletonViewerTimelineInfo { Kind = "绘制顺序", Target = "drawOrder", KeyframeCount = t.KeyframeCount };
                case ConstraintMixTimeline cm:
                    return new SkeletonViewerTimelineInfo { Kind = "约束", Target = cm.ConstraintName + " · " + cm.Channel, KeyframeCount = t.KeyframeCount };
                default:
                    return new SkeletonViewerTimelineInfo { Kind = t.GetType().Name, Target = string.Empty, KeyframeCount = t.KeyframeCount };
            }
        }

        private string BoneName(int index) => index >= 0 && index < Data.Bones.Count ? Data.Bones[index].Name : "#" + index;
        private string SlotName(int index) => index >= 0 && index < Data.Slots.Count ? Data.Slots[index].Name : "#" + index;

        /// <summary>约束只读快照（文件顺序；摘要列出骨/目标/关键参数；预览不执行编辑）。</summary>
        public IReadOnlyList<SkeletonViewerConstraintInfo> GetConstraints()
        {
            var list = new List<SkeletonViewerConstraintInfo>(Data.Constraints.Count);
            for (int i = 0; i < Data.Constraints.Count; i++)
            {
                ConstraintData c = Data.Constraints[i];
                list.Add(new SkeletonViewerConstraintInfo
                {
                    Name = c.Name,
                    Type = c.Type.ToString(),
                    Order = c.Order,
                    DataIndex = c.DataIndex,
                    Summary = DescribeConstraint(c),
                });
            }
            return list;
        }

        private static string DescribeConstraint(ConstraintData c)
        {
            switch (c)
            {
                case IkConstraintData ik:
                    return $"骨: {string.Join(", ", ik.BoneNames)} → 目标: {ik.TargetBoneName}；mix={ik.Mix:0.###}；bendPositive={ik.BendPositive}；compress={ik.Compress}；stretch={ik.Stretch}；uniform={ik.Uniform}；softness={ik.Softness:0.###}";
                case TransformConstraintData tf:
                    return $"源骨: {tf.SourceBoneName} → 骨: {string.Join(", ", tf.BoneNames)}；rotateMix={tf.RotateMix:0.###}；translateMix={tf.TranslateMix:0.###}；scaleMix={tf.ScaleMix:0.###}；shearMix={tf.ShearMix:0.###}；local={tf.Local}；relative={tf.Relative}";
                case PathConstraintData pc:
                    return $"骨: {string.Join(", ", pc.BoneNames)} → 槽: {pc.TargetSlotName}；positionMode={pc.PositionMode}；spacingMode={pc.SpacingMode}；rotateMode={pc.RotateMode}；rotateMix={pc.RotateMix:0.###}；translateMix={pc.TranslateMix:0.###}";
                case PhysicsConstraintData ph:
                    return $"骨: {ph.BoneName}；x={ph.X}；y={ph.Y}；rotate={ph.Rotate}；scaleX={ph.ScaleX}；shearX={ph.ShearX}；strength={ph.Strength:0.###}；damping={ph.Damping:0.###}；inertia={ph.Inertia:0.###}；mass={ph.Mass:0.###}；mix={ph.Mix:0.###}";
                default:
                    return c.Type.ToString();
            }
        }
        private static string KindOf(Attachment? a) => a switch
        {
            null => "（无）",
            RegionAttachment => "region",
            MeshAttachment => "mesh",
            PointAttachment => "point",
            BoundingBoxAttachment => "bbox",
            PathAttachment => "path",
            ClippingAttachment => "clip",
            _ => a.GetType().Name,
        };

        private static string Hex(Microsoft.Xna.Framework.Color c) => $"{c.R:X2}{c.G:X2}{c.B:X2}{c.A:X2}";

        /// <summary>
        /// 调试叠加/自适应视图用的**当前姿态内容包围盒**：遍历当前绘制的 region/mesh 顶点取 AABB（与贴图/线框同源）。
        /// 无可见附件时退回骨骼起点+骨尖；不再把 `skeleton.width/height` 名义 AABB 混进来（Sombrero 的名义值 500×950 与真实内容不符，会把框画歪）。
        /// </summary>
        public SkeletonViewerBounds GetBounds()
        {
            bool any = false;
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            void Add(double x, double y)
            {
                if (!double.IsFinite(x) || !double.IsFinite(y)) return;
                any = true;
                if (x < minX) minX = x; if (y < minY) minY = y; if (x > maxX) maxX = x; if (y > maxY) maxY = y;
            }

            // 1) 当前姿态实际绘制的 region / mesh 顶点（skeleton 空间；不依赖 atlas 是否加载：LocalVertices 在解析时已生成）。
            IReadOnlyList<Slot> order = _skeleton.DrawOrder;
            Span<XnaVector2> quad = stackalloc XnaVector2[4];
            for (int si = 0; si < order.Count; si++)
            {
                Slot slot = order[si];
                Attachment? att = slot.CurrentAttachment;
                if (att is RegionAttachment reg)
                {
                    reg.ComputeWorldVertices(slot.Bone, quad);
                    for (int k = 0; k < 4; k++) { double x = quad[k].X, y = quad[k].Y; Add(x, y); }
                }
                else if (att is MeshAttachment mesh)
                {
                    int vc = mesh.VertexCount;
                    if (vc <= 0) continue;
                    var verts = new XnaVector2[vc];
                    mesh.ComputeWorldVertices(slot, verts);
                    for (int k = 0; k < vc; k++) Add(verts[k].X, verts[k].Y);
                }
            }

            // 2) 无可见附件：退回骨骼起点 + 骨尖。
            if (!any)
            {
                for (int i = 0; i < _skeleton.Bones.Count; i++)
                {
                    Bone b = _skeleton.Bones[i];
                    double wx = b.WorldX, wy = b.WorldY;
                    Add(wx, wy);
                    double sx = b.World.M11, sy = b.World.M12;
                    double len = b.Data.Length;
                    double l = Math.Sqrt(sx * sx + sy * sy);
                    if (l > 1e-6d && len > 0d) Add(wx + sx / l * len * l, wy + sy / l * len * l);
                    else if (len > 0d) Add(wx + Math.Cos(b.WorldRotation) * len, wy + Math.Sin(b.WorldRotation) * len);
                }
            }
            if (!any) return new SkeletonViewerBounds(0d, 0d, 1d, 1d);
            if (maxX - minX < 1e-3d) { minX -= 0.5d; maxX += 0.5d; }
            if (maxY - minY < 1e-3d) { minY -= 0.5d; maxY += 0.5d; }
            return new SkeletonViewerBounds(minX, minY, maxX, maxY);
        }
    }
}