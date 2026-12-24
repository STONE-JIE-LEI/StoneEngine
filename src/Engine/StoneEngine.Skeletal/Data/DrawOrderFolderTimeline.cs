using System;
using System.Collections.Generic;

namespace StoneEngine.Skeletal
{
    /// <summary>2026-12-21：4.3 drawOrderFolder 时间轴：仅在 folderSlots 当前占据的位置内重排这些 slot（保留其他 slot 位置）。null/空 order = folder 的 setup 顺序（slot index 升序）。</summary>
    public sealed class DrawOrderFolderTimeline : SkeletonTimeline
    {
        public double[] Times { get; }
        public int[] FolderSlots { get; }
        /// <summary>每 key 的全局 slot 顺序（长度 = FolderSlots.Length）；null = setup 顺序。</summary>
        public int[]?[] Orders { get; }
        public override int KeyframeCount => Times.Length;
        internal DrawOrderFolderTimeline(double[] times, int[] folderSlots, int[]?[] orders) { Times = times; FolderSlots = folderSlots; Orders = orders; }
        public int[]? EvaluateOrder(double time)
        {
            if (Times.Length == 0 || time < Times[0]) return null;
            int lo = 0, hi = Times.Length - 1;
            while (lo < hi) { int mid = (lo + hi + 1) >> 1; if (Times[mid] <= time) lo = mid; else hi = mid - 1; }
            int[]? o = Orders[lo]; return (o != null && o.Length == FolderSlots.Length) ? o : null;
        }
        public override void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue? events)
        {
            if (Times.Length == 0) return;
            skeleton.ApplyDrawOrderFolder(FolderSlots, EvaluateOrder(time));
        }
        public override void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)
        {
            if (Times.Length == 0) return;
            skeleton.ApplyDrawOrderFolder(FolderSlots, EvaluateOrder(time));
        }
    }
}
