using System;
using StoneEngine.Core;
using StoneEngine.Diagnostics;
using StoneEngine.Rendering;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 最小性能面板（视图 → 性能，默认关闭）：展示 <see cref="FrameProfiler"/> 滚动窗口统计
    /// （FPS / 帧耗时 / Update / Fixed / Draw / 固定步数 / 托管分配 / GC / 内存）与渲染管理器诊断。
    /// <para>
    /// 首次打开时才对 <see cref="EditorApp"/> 挂载 <see cref="FrameProfiler"/>；不打开时无任何采样开销。
    /// </para>
    /// </summary>
    public sealed class ProfilerPanel
    {
        private readonly EditorApp _app;
        private FrameProfiler? _profiler;

        public ProfilerPanel(EditorApp app)
        {
            _app = app;
        }

        /// <summary>当前是否挂着采样器（自检/诊断用）。</summary>
        public bool Attached => _profiler != null;

        /// <summary>最近一次快照（未挂载时返回默认值）。</summary>
        public FrameProfileSnapshot LastSnapshot { get; private set; }

        public void Draw()
        {
            bool open = _app.Flags.ShowProfiler;
            ImGuiNET.ImGui.SetNextWindowSize(new System.Numerics.Vector2(460f, 360f), ImGuiNET.ImGuiCond.FirstUseEver);
            if (!ImGuiNET.ImGui.Begin("性能", ref open))
            {
                if (!open) _app.Flags.ShowProfiler = false;
                ImGuiNET.ImGui.End();
                return;
            }
            try
            {
                if (!open) _app.Flags.ShowProfiler = false;

                _profiler ??= new FrameProfiler(_app);
                FrameProfileSnapshot s = _profiler.Snapshot();
                LastSnapshot = s;

                if (s.SampleCount == 0)
                {
                    ImGuiNET.ImGui.TextDisabled("正在采样…（至少需要 2 帧）");
                }
                else
                {
                    // 每行保持较短，避免窗口较窄时右侧被裁切（面板可自由拖宽）。
                    ImGuiNET.ImGui.Text($"FPS(均值): {s.FpsAvg:0.0}    帧间隔: {s.FrameMsAvg:0.00} ms");
                    ImGuiNET.ImGui.Text($"最小 {s.FrameMsMin:0.00} / P99 {s.FrameMsP99:0.00} / 最大 {s.FrameMsMax:0.00} ms");
                    ImGuiNET.ImGui.Text($"Update: {s.UpdateMsAvg:0.00} ms    固定步: {s.FixedMsAvg:0.00} ms（{s.FixedStepsAvg:0.00} 步/帧）");
                    ImGuiNET.ImGui.Text($"Draw(事件): {s.DrawMsAvg:0.00} ms    托管分配: {s.AllocKbPerFrameAvg:0.0} KB/帧");
                    ImGuiNET.ImGui.Text($"Gen0: {s.Gen0PerFrameAvg:0.00} 次/帧    托管堆: {s.ManagedHeapMb:0.0} MB");
                    ImGuiNET.ImGui.Text($"工作集: {s.WorkingSetMb:0.0} MB    样本: {s.SampleCount}/{s.TotalFrames}");

                    FrameSample last = s.Last;
                    ImGuiNET.ImGui.TextDisabled($"最新: {last.FrameMs:0.00} ms | Upd {last.UpdateMs:0.00} | Fixed {last.FixedMs:0.00}×{last.FixedSteps} | Draw {last.DrawMs:0.00} | {last.AllocBytes / 1024.0:0.0} KB");
                }

                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.Text($"固定步超限丢弃: {_app.DroppedFixedStepCount}");
                if (_app.RenderManager is RenderManager rm)
                {
                    ImGuiNET.ImGui.Text($"渲染: LastDraw {rm.LastDrawMs:0.00} ms    收集通道 {rm.CollectPassCount}    栈相机 {rm.LastStackCameraCount}");
                }
                else
                {
                    ImGuiNET.ImGui.TextDisabled("渲染管理器未就绪");
                }

                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.Button("重置统计"))
                {
                    _profiler.Reset();
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("写入控制台") && s.SampleCount > 0)
                {
                    DebugLog.Info(
                        $"[性能] FPS={s.FpsAvg:0.0} 帧={s.FrameMsAvg:0.00}ms(p99={s.FrameMsP99:0.00},max={s.FrameMsMax:0.00}) " +
                        $"Update={s.UpdateMsAvg:0.00}ms Fixed={s.FixedMsAvg:0.00}ms({s.FixedStepsAvg:0.00}步/帧) Draw={s.DrawMsAvg:0.00}ms " +
                        $"Alloc={s.AllocKbPerFrameAvg:0.0}KB/帧 Gen0={s.Gen0PerFrameAvg:0.00}/帧 托管堆={s.ManagedHeapMb:0.0}MB 工作集={s.WorkingSetMb:0.0}MB");
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("复制摘要") && s.SampleCount > 0)
                {
                    ImGuiNET.ImGui.SetClipboardText(
                        $"FPS={s.FpsAvg:0.0} frame={s.FrameMsAvg:0.00}ms p99={s.FrameMsP99:0.00} " +
                        $"update={s.UpdateMsAvg:0.00} fixed={s.FixedMsAvg:0.00}({s.FixedStepsAvg:0.00}/f) draw={s.DrawMsAvg:0.00} " +
                        $"alloc={s.AllocKbPerFrameAvg:0.0}KB/f gen0={s.Gen0PerFrameAvg:0.00}/f heap={s.ManagedHeapMb:0.0}MB ws={s.WorkingSetMb:0.0}MB");
                }
            }
            finally
            {
                ImGuiNET.ImGui.End();
            }
        }
    }
}
