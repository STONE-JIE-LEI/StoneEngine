using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Resources;

namespace StoneEngine.Skeletal.Save
{
    /// <summary>
    /// <see cref="SkeletonRenderer"/> 存档参与者（无状态单例；P3a-1）。
    /// <para>
    /// <b>持久化策略</b>：只保存运行时覆盖态，不保存资源内容：
    /// <list type="bullet">
    /// <item><c>SkeletonAsset</c> 资源名、<c>SkinName</c>；</item>
    /// <item>轨道 0..15 中<b>非空 current</b> 的：动画名、TrackTime、Loop、TimeScale；
    ///   <b>不保存</b> Next 队列、MixingFrom/MixTime/MixDuration、Alpha、Blend、四阈值（读档落到目标时间；不保留交叉淡化中间态）；</item>
    /// <item>插槽覆盖：与 setup（<see cref="SlotData"/>）逐项比较，仅保存差异 —— 附件名（含清空）、Color、DarkColor。</item>
    /// </list>
    /// 不保存 SkeletonData / Atlas / 纹理（资源按名重新装载）；不保存 Layer/Order/Depth/Visible（场景属性）。
    /// </para>
    /// <para>
    /// <b>SaveOrder=170</b>：位于 Animation 模块（160–163）之后、Triggers（170/171）附近；读取时
    /// 先恢复轨道，再 ApplyPose()，最后套用插槽覆盖（ApplyPose 会把姿态重置到 setup 再按动画求值，
    /// 故覆盖必须在 ApplyPose 之后写，写后不再 ApplyPose）。
    /// </para>
    /// <para>
    /// <b>未绑定/无 Data</b>：保存时只写资产名/皮肤名 + 空轨道/空覆盖（不抛）；读档时若未绑定，
    /// 先尝试经 <see cref="IResourceManager"/> 按存档资产名 <see cref="SkeletonRenderer.Rebind"/>；
    /// 无法获取资源管理器或换绑失败时记 <see cref="SaveContext.Warn"/> 并安全跳过（不抛、不清空已有绑定）。
    /// </para>
    /// </summary>
    public sealed class SkeletonRendererSaveParticipant : SaveParticipantBase
    {
        /// <summary>类型键（稳定；示例 <c>Skeletal.SkeletonRenderer</c>）。</summary>
        public const string Key = "Skeletal.SkeletonRenderer";

        private const byte LocalVersion = 1;
        private const byte FlagAttachment = 1;
        private const byte FlagColor = 2;
        private const byte FlagDark = 4;

        private readonly struct SavedTrack
        {
            public readonly int TrackIndex;
            public readonly string AnimationName;
            public readonly double TrackTime;
            public readonly bool Loop;
            public readonly float TimeScale;
            public SavedTrack(int trackIndex, string animationName, double trackTime, bool loop, float timeScale)
            { TrackIndex = trackIndex; AnimationName = animationName; TrackTime = trackTime; Loop = loop; TimeScale = timeScale; }
        }

        private readonly struct SavedSlotOverride
        {
            public readonly string SlotName;
            public readonly byte Flags;
            public readonly string AttachmentName;
            public readonly Color Color;
            public readonly Color DarkColor;
            public SavedSlotOverride(string slotName, byte flags, string attachmentName, Color color, Color darkColor)
            { SlotName = slotName; Flags = flags; AttachmentName = attachmentName; Color = color; DarkColor = darkColor; }
        }

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 170;

        /// <inheritdoc />
        public override Type TargetType => typeof(SkeletonRenderer);

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            if (target is not SkeletonRenderer renderer)
            {
                context.Warn("[Save] SkeletonRendererSaveParticipant 收到非 SkeletonRenderer 目标，已跳过。");
                return;
            }

            writer.Write(LocalVersion);
            writer.Write(renderer.SkeletonAsset ?? string.Empty);
            writer.Write(renderer.SkinName ?? string.Empty);

            // ---- 轨道：只存非空 current（0..15，升序）----
            var tracks = new List<SavedTrack>(4);
            SkeletalAnimationState? state = renderer.AnimationState;
            if (state != null)
            {
                for (int ti = 0; ti < SkeletalAnimationState.MaxTracks; ti++)
                {
                    SkeletonTrackEntry? e = state.GetCurrent(ti);
                    if (e == null || e.IsEmpty) continue;
                    tracks.Add(new SavedTrack(ti, e.AnimationName, e.TrackTime, e.Loop, e.TimeScale));
                }
            }
            writer.Write(tracks.Count);
            for (int i = 0; i < tracks.Count; i++)
            {
                SavedTrack t = tracks[i];
                writer.Write(t.TrackIndex);
                writer.Write(t.AnimationName);
                writer.Write(t.TrackTime);
                writer.Write(t.Loop);
                writer.Write(t.TimeScale);
            }

            // ---- 插槽覆盖：与 setup 比较，仅存差异 ----
            var overrides = new List<SavedSlotOverride>(4);
            Skeleton? skeleton = renderer.Skeleton;
            if (skeleton != null)
            {
                IReadOnlyList<Slot> slots = skeleton.Slots;
                for (int si = 0; si < slots.Count; si++)
                {
                    Slot slot = slots[si];
                    string? curAtt = slot.AttachmentName;
                    string? setupAtt = slot.Data.AttachmentName;
                    bool attDiff = !string.Equals(curAtt ?? string.Empty, setupAtt ?? string.Empty, StringComparison.Ordinal);
                    bool colDiff = slot.Color != slot.Data.Color;
                    bool darkDiff = slot.DarkColor != slot.Data.DarkColor;
                    if (!attDiff && !colDiff && !darkDiff) continue;
                    byte flags = 0;
                    if (attDiff) flags |= FlagAttachment;
                    if (colDiff) flags |= FlagColor;
                    if (darkDiff) flags |= FlagDark;
                    overrides.Add(new SavedSlotOverride(slot.Name, flags, curAtt ?? string.Empty, slot.Color, slot.DarkColor));
                }
            }
            writer.Write(overrides.Count);
            for (int i = 0; i < overrides.Count; i++)
            {
                SavedSlotOverride o = overrides[i];
                writer.Write(o.SlotName);
                writer.Write(o.Flags);
                if ((o.Flags & FlagAttachment) != 0) writer.Write(o.AttachmentName);
                if ((o.Flags & FlagColor) != 0) writer.WriteColor(o.Color);
                if ((o.Flags & FlagDark) != 0) writer.WriteColor(o.DarkColor);
            }
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            if (target is not SkeletonRenderer renderer)
            {
                context.Warn("[Save] SkeletonRendererSaveParticipant 收到非 SkeletonRenderer 目标，已跳过。");
                return;
            }

            // 1) 先完整读出负载（失败则不产生半套状态）。
            byte version = reader.ReadByte();
            if (version > LocalVersion)
            {
                context.Warn($"[Save] SkeletonRenderer 存档版本 {version} 高于当前支持版本 {LocalVersion}，已跳过恢复。");
                return;
            }
            string savedAsset = (reader.ReadString() ?? string.Empty).Trim();
            string savedSkin = (reader.ReadString() ?? string.Empty).Trim();

            int trackCount = reader.ReadInt32();
            if (trackCount < 0 || trackCount > SkeletalAnimationState.MaxTracks)
            {
                context.Warn($"[Save] SkeletonRenderer 轨道数非法（{trackCount}），已跳过恢复。");
                return;
            }
            var tracks = new List<SavedTrack>(trackCount);
            for (int i = 0; i < trackCount; i++)
            {
                int ti = reader.ReadInt32();
                string animName = reader.ReadString() ?? string.Empty;
                double trackTime = reader.ReadDouble();
                bool loop = reader.ReadBool();
                float timeScale = reader.ReadFloat();
                tracks.Add(new SavedTrack(ti, animName, trackTime, loop, timeScale));
            }

            int overrideCount = reader.ReadInt32();
            if (overrideCount < 0 || overrideCount > 4096)
            {
                context.Warn($"[Save] SkeletonRenderer 插槽覆盖数非法（{overrideCount}），已跳过恢复。");
                return;
            }
            var overrides = new List<SavedSlotOverride>(overrideCount);
            for (int i = 0; i < overrideCount; i++)
            {
                string slotName = reader.ReadString() ?? string.Empty;
                byte flags = reader.ReadByte();
                string attName = (flags & FlagAttachment) != 0 ? (reader.ReadString() ?? string.Empty) : string.Empty;
                Color color = (flags & FlagColor) != 0 ? reader.ReadColor() : default;
                Color dark = (flags & FlagDark) != 0 ? reader.ReadColor() : default;
                overrides.Add(new SavedSlotOverride(slotName, flags, attName, color, dark));
            }

            // 2) 资产绑定：未绑定/资产不同 → 尝试按存档资产名经 IResourceManager 重绑。
            if (renderer.Skeleton == null || renderer.Data == null || renderer.AnimationState == null || !renderer.IsBound)
            {
                if (savedAsset.Length > 0)
                {
                    IResourceManager? rm = ResolveResourceManager(renderer);
                    if (rm != null)
                    {
                        var rebindWarnings = new List<string>();
                        bool rebound = false;
                        try { rebound = renderer.Rebind(rm, savedAsset, rebindWarnings); }
                        catch (Exception ex) { rebindWarnings.Add("[Save] SkeletonRenderer 重绑异常：" + ex.GetType().Name + ": " + ex.Message); }
                        for (int i = 0; i < rebindWarnings.Count; i++) context.Warn(rebindWarnings[i]);
                        if (!rebound || !renderer.IsBound)
                        {
                            context.Warn($"[Save] SkeletonRenderer 未绑定且无法按存档资产《{savedAsset}》重绑，跳过全部恢复（节点 '{renderer.MountNode?.Name ?? "<unmounted>"}'）。");
                            return;
                        }
                    }
                    else
                    {
                        context.Warn($"[Save] SkeletonRenderer 未绑定且无可用 IResourceManager（存档资产《{savedAsset}》），跳过全部恢复。");
                        return;
                    }
                }
                else
                {
                    context.Warn("[Save] SkeletonRenderer 未绑定骨骼数据（存档 SkeletonAsset 为空），跳过全部恢复。");
                    return;
                }
            }
            else if (savedAsset.Length > 0 && !string.Equals((renderer.SkeletonAsset ?? string.Empty).Trim(), savedAsset, StringComparison.Ordinal))
            {
                // 已绑定但资产名不同：仅当能取到资源管理器时换绑；否则按当前绑定继续恢复（告警）。
                IResourceManager? rm = ResolveResourceManager(renderer);
                if (rm != null)
                {
                    var rebindWarnings = new List<string>();
                    bool rebound = false;
                    try { rebound = renderer.Rebind(rm, savedAsset, rebindWarnings); }
                    catch (Exception ex) { rebindWarnings.Add("[Save] SkeletonRenderer 重绑异常：" + ex.GetType().Name + ": " + ex.Message); }
                    for (int i = 0; i < rebindWarnings.Count; i++) context.Warn(rebindWarnings[i]);
                    if (!rebound || !renderer.IsBound)
                    {
                        context.Warn($"[Save] SkeletonRenderer 无法按存档资产《{savedAsset}》换绑（当前《{renderer.SkeletonAsset}》），跳过全部恢复。");
                        return;
                    }
                }
                else
                {
                    context.Warn($"[Save] SkeletonRenderer 存档资产《{savedAsset}》与当前绑定《{renderer.SkeletonAsset}》不同且无 IResourceManager，按当前绑定继续恢复。");
                }
            }

            if (renderer.Data == null || renderer.Skeleton == null || renderer.AnimationState == null)
            {
                context.Warn("[Save] SkeletonRenderer 绑定不可用，跳过全部恢复。");
                return;
            }

            // 3) 皮肤（未知皮肤：告警并保持当前皮肤；继续恢复轨道/覆盖）。
            string skin = savedSkin.Length == 0 ? "default" : savedSkin;
            bool skinOk = false;
            try { skinOk = renderer.SetSkin(skin); }
            catch (Exception ex) { context.Warn("[Save] SkeletonRenderer 设置皮肤异常：" + ex.GetType().Name + ": " + ex.Message); }
            if (!skinOk) context.Warn($"[Save] SkeletonRenderer 皮肤《{skin}》不存在，保持当前皮肤《{renderer.SkinName}》。");

            // 4) 轨道：清空全部轨（含 Next 队列/交叉淡化链/Events），再按存档恢复 current 并 Seek 到目标时间。
            SkeletalAnimationState state = renderer.AnimationState;
            SkeletonData data = renderer.Data;
            state.ClearTracks();
            for (int i = 0; i < tracks.Count; i++)
            {
                SavedTrack t = tracks[i];
                if (t.TrackIndex < 0 || t.TrackIndex >= SkeletalAnimationState.MaxTracks)
                {
                    context.Warn($"[Save] SkeletonRenderer 存档轨道索引 {t.TrackIndex} 非法，已跳过。");
                    continue;
                }
                if (string.IsNullOrEmpty(t.AnimationName) || !data.TryGetAnimation(t.AnimationName, out _))
                {
                    context.Warn($"[Save] SkeletonRenderer 轨道 {t.TrackIndex} 的动画《{t.AnimationName}》不存在（资产《{data.Name}》），已跳过该轨。");
                    continue;
                }
                SkeletonTrackEntry entry = state.SetAnimation(t.TrackIndex, t.AnimationName, t.Loop, 0f);
                float ts = t.TimeScale;
                if (float.IsNaN(ts) || float.IsInfinity(ts)) ts = 1f;
                entry.TimeScale = ts;
                state.Seek(t.TrackIndex, t.TrackTime);
            }
            renderer.ApplyPose();

            // 5) 插槽覆盖：必须在 ApplyPose 之后写（ApplyPose 会 SetToSetupPose + 动画求值重置槽位）。
            Skeleton skeleton = renderer.Skeleton;
            for (int i = 0; i < overrides.Count; i++)
            {
                SavedSlotOverride o = overrides[i];
                Slot? slot = skeleton.FindSlot(o.SlotName);
                if (slot == null)
                {
                    context.Warn($"[Save] SkeletonRenderer 插槽《{o.SlotName}》不存在（皮肤/资产变化？），已跳过该覆盖。");
                    continue;
                }
                if ((o.Flags & FlagAttachment) != 0)
                    slot.SetAttachment(o.AttachmentName.Length == 0 ? null : o.AttachmentName);
                if ((o.Flags & FlagColor) != 0) slot.Color = o.Color;
                if ((o.Flags & FlagDark) != 0) slot.DarkColor = o.DarkColor;
            }
        }

        private static IResourceManager? ResolveResourceManager(SkeletonRenderer renderer)
        {
            try { return renderer.MountNode?.OwnerScene?.Game?.GetService<IResourceManager>(); }
            catch { return null; }
        }
    }
}
