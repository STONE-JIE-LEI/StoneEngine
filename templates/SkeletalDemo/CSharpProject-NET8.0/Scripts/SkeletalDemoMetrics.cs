using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using StoneEngine;
using StoneEngine.Nodes;
using StoneEngine.Script.API;
using StoneEngine.Skeletal;

namespace SkeletalDemo.Scripts;

/// <summary>
/// SkeletalDemo 压力场景的运行期采集：300 个 SkeletonRenderer（共享同一 SkeletonData）的
/// 平均 FPS、峰值托管内存、活跃骨架数。
/// 周期输出 SKELETAL_DEMO_WINDOW；测量满 8 秒输出 SKELETAL_DEMO_FINAL（含 PASS/FAIL）。
/// 不主动退出：独立运行用 <c>--smoke=600</c> 或手动关窗口；指标同时写入 STONE_PLAYER_LOG 同目录的
/// <c>skeletal-demo-metrics.log</c>（无该环境变量时写系统临时目录）。
/// </summary>
public sealed class SkeletalDemoMetrics : ScriptBehaviour
{
    public const int ExpectedSkeletons = 300;
    public const double TargetFps = 60.0;
    /// <summary>60Hz 帧限速下允许 1 FPS 的计时容差（平均 FPS ≥ 59 视为达到 60 目标）。</summary>
    public const double FpsPassThreshold = 59.0;
    public const double MemoryBudgetMB = 250.0;
    public const int WarmupFrames = 30;
    public const int WindowFrames = 120;
    public const double FinalSeconds = 8.0;

    private readonly List<SkeletonRenderer> _renderers = new();
    private bool _scanned;
    private int _framesSeen;
    private long _measureStartTicks;
    private long _windowStartTicks;
    private int _measuredFrames;
    private int _windowFrames;
    private long _peakManagedBytes;
    private long _peakWorkingSetBytes;
    private bool _finalWritten;
    private string _metricsPath = string.Empty;

    protected override void OnCreate()
    {
        _metricsPath = ResolveMetricsPath();
        try { File.Delete(_metricsPath); } catch { }
        WriteLine(string.Format(CultureInfo.InvariantCulture,
            "SKELETAL_DEMO_START asset=SkeletalDemo/hero48 expectedSkeletons={0} targetFps={1} fpsPassThreshold={2} memoryBudgetMB={3} warmupFrames={4} windowFrames={5} finalSeconds={6}",
            ExpectedSkeletons, TargetFps, FpsPassThreshold, MemoryBudgetMB, WarmupFrames, WindowFrames, FinalSeconds));
    }

    protected override void OnUpdate(float deltaTime)
    {
        Scene? scene = CurrentScene ?? BoundNode?.OwnerScene;
        if (scene == null) return;
        if (!_scanned)
        {
            Scan(scene, true);
            _scanned = true;
        }
        _framesSeen++;
        if (_framesSeen <= WarmupFrames) return; // 预热：忽略加载/首批绑定/GC 抖动
        if (_framesSeen == WarmupFrames + 1)
        {
            _measureStartTicks = Stopwatch.GetTimestamp();
            _windowStartTicks = _measureStartTicks;
            _measuredFrames = 0;
            _windowFrames = 0;
            _peakManagedBytes = 0;
            _peakWorkingSetBytes = 0;
        }
        _measuredFrames++;
        _windowFrames++;
        if ((_measuredFrames & 7) == 0) SampleMemory();
        if (_windowFrames >= WindowFrames) EmitWindow();
        if (!_finalWritten && ElapsedSeconds(_measureStartTicks) >= FinalSeconds) EmitFinal(scene, "time");
    }

    protected override void OnDestroy()
    {
        if (!_scanned || _finalWritten || _measuredFrames <= 0) return;
        Scene? scene = CurrentScene ?? BoundNode?.OwnerScene;
        if (scene != null) EmitFinal(scene, "destroy");
    }

    private void Scan(Scene scene, bool log)
    {
        _renderers.Clear();
        foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
        {
            SkeletonRenderer? r = node.GetComponent<SkeletonRenderer>();
            if (r != null) _renderers.Add(r);
        }
        int active = 0;
        var dataSet = new HashSet<SkeletonData>();
        foreach (SkeletonRenderer r in _renderers)
        {
            if (r.IsReady) active++;
            if (r.Data != null) dataSet.Add(r.Data);
        }
        if (log)
            WriteLine(string.Format(CultureInfo.InvariantCulture,
                "SKELETAL_DEMO_SCAN renderers={0} activeSkeletons={1} distinctSkeletonData={2} expectedSkeletons={3}",
                _renderers.Count, active, dataSet.Count, ExpectedSkeletons));
    }

    private void SampleMemory()
    {
        long managed = GC.GetTotalMemory(false);
        if (managed > _peakManagedBytes) _peakManagedBytes = managed;
        try
        {
            using Process p = Process.GetCurrentProcess();
            long ws = p.WorkingSet64;
            if (ws > _peakWorkingSetBytes) _peakWorkingSetBytes = ws;
        }
        catch { }
    }

    private void EmitWindow()
    {
        double elapsed = Math.Max(ElapsedSeconds(_windowStartTicks), 1e-6);
        double fps = _windowFrames / elapsed;
        int active = 0;
        foreach (SkeletonRenderer r in _renderers) if (r.IsReady) active++;
        WriteLine(string.Format(CultureInfo.InvariantCulture,
            "SKELETAL_DEMO_WINDOW windowFrames={0} windowSeconds={1:F3} avgFps={2:F2} activeSkeletons={3} peakManagedMB={4:F1}",
            _windowFrames, elapsed, fps, active, _peakManagedBytes / 1048576.0));
        _windowStartTicks = Stopwatch.GetTimestamp();
        _windowFrames = 0;
    }

    private void EmitFinal(Scene scene, string reason)
    {
        Scan(scene, false);
        int active = 0;
        int rendererCount = 0;
        var dataSet = new HashSet<SkeletonData>();
        foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
        {
            SkeletonRenderer? r = node.GetComponent<SkeletonRenderer>();
            if (r == null) continue;
            rendererCount++;
            if (r.IsReady) active++;
            if (r.Data != null) dataSet.Add(r.Data);
        }
        SampleMemory();
        double elapsed = Math.Max(ElapsedSeconds(_measureStartTicks), 1e-6);
        double avgFps = _measuredFrames / elapsed;
        double peakManagedMB = _peakManagedBytes / 1048576.0;
        double peakWorkingSetMB = _peakWorkingSetBytes / 1048576.0;
        bool shared = dataSet.Count == 1 && active == rendererCount && rendererCount == ExpectedSkeletons;
        bool fpsPass = avgFps >= FpsPassThreshold;
        bool memoryPass = peakManagedMB < MemoryBudgetMB;
        bool pass = shared && fpsPass && memoryPass;
        WriteLine(string.Format(CultureInfo.InvariantCulture,
            "SKELETAL_DEMO_FINAL reason={0} activeSkeletons={1} renderers={2} expectedSkeletons={3} distinctSkeletonData={4} sharedData={5} measuredFrames={6} seconds={7:F2} avgFps={8:F2} targetFps={9} fpsPassThreshold={10} fpsPass={11} peakManagedMB={12:F1} peakWorkingSetMB={13:F1} memoryBudgetMB={14} memoryPass={15} result={16}",
            reason, active, rendererCount, ExpectedSkeletons, dataSet.Count, shared ? "true" : "false",
            _measuredFrames, elapsed, avgFps, TargetFps, FpsPassThreshold, fpsPass ? "true" : "false",
            peakManagedMB, peakWorkingSetMB, MemoryBudgetMB, memoryPass ? "true" : "false", pass ? "PASS" : "FAIL"));
        _finalWritten = true;
    }

    private static double ElapsedSeconds(long startTicks)
        => (Stopwatch.GetTimestamp() - startTicks) / (double)Stopwatch.Frequency;

    private static string ResolveMetricsPath()
    {
        try
        {
            string? logPath = Environment.GetEnvironmentVariable("STONE_PLAYER_LOG");
            if (!string.IsNullOrWhiteSpace(logPath))
            {
                string? dir = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrWhiteSpace(dir)) return Path.Combine(dir!, "skeletal-demo-metrics.log");
            }
        }
        catch { }
        return Path.Combine(Path.GetTempPath(), "SkeletalDemo-metrics.log");
    }

    private void WriteLine(string line)
    {
        try { ScriptEnvironment.Log.Info(line); } catch { }
        try { File.AppendAllText(_metricsPath, line + Environment.NewLine, new UTF8Encoding(false)); } catch { }
    }
}
