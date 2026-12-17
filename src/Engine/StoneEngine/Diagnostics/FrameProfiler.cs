using System;
using System.Diagnostics;

namespace StoneEngine.Diagnostics
{
    /// <summary>一帧的性能采样（纯数据，可在控制台回归中直接构造）。</summary>
    public readonly struct FrameSample
    {
        /// <summary>相邻两次 Ticking 的真实间隔（毫秒，墙钟）。</summary>
        public float FrameMs { get; init; }

        /// <summary>本帧 <c>EngineGame.Update</c> 总耗时（毫秒，含固定步循环）。</summary>
        public float UpdateMs { get; init; }

        /// <summary>本帧全部 <c>FixedTick</c> 合计耗时（毫秒）。</summary>
        public float FixedMs { get; init; }

        /// <summary>本帧全部 <c>Rendering</c>（Draw）事件合计耗时（毫秒）。</summary>
        public float DrawMs { get; init; }

        /// <summary>本帧执行的固定步数。</summary>
        public int FixedSteps { get; init; }

        /// <summary>本帧主线程托管分配字节数（GC.GetAllocatedBytesForCurrentThread 差值）。</summary>
        public long AllocBytes { get; init; }

        /// <summary>本帧 Gen0 回收次数增量。</summary>
        public int Gen0Delta { get; init; }

        /// <summary>采样时托管堆大小（字节，GC.GetTotalMemory(false)）。</summary>
        public long ManagedHeapBytes { get; init; }

        /// <summary>采样时进程工作集（字节）。</summary>
        public long WorkingSetBytes { get; init; }
    }

    /// <summary>滚动窗口汇总后的性能快照（供性能面板/日志/诊断使用）。</summary>
    public readonly struct FrameProfileSnapshot
    {
        /// <summary>参与统计的样本数（≤ 窗口容量）。</summary>
        public int SampleCount { get; init; }
        /// <summary>窗口累计采样帧数（含已被覆盖的）。</summary>
        public long TotalFrames { get; init; }
        /// <summary>最新一帧原始采样。</summary>
        public FrameSample Last { get; init; }
        /// <summary>窗口平均 FPS（= 1000 / 平均帧间隔毫秒；帧间隔为 0 时为 0）。</summary>
        public float FpsAvg { get; init; }
        public float FrameMsAvg { get; init; }
        public float FrameMsMin { get; init; }
        public float FrameMsMax { get; init; }
        /// <summary>窗口帧间隔 P99（毫秒）。</summary>
        public float FrameMsP99 { get; init; }
        public float UpdateMsAvg { get; init; }
        public float FixedMsAvg { get; init; }
        public float DrawMsAvg { get; init; }
        public float FixedStepsAvg { get; init; }
        public float AllocKbPerFrameAvg { get; init; }
        public float Gen0PerFrameAvg { get; init; }
        public float ManagedHeapMb { get; init; }
        public float WorkingSetMb { get; init; }
    }

    /// <summary>
    /// 纯统计滚动窗口（无引擎依赖，便于无窗口断言）：环形保存最近 <see cref="Capacity"/> 帧样本并计算汇总。
    /// </summary>
    public sealed class FrameStatsWindow
    {
        private readonly FrameSample[] _samples;
        private int _head;
        private int _count;

        /// <summary>构造窗口。</summary>
        /// <param name="capacity">保留的最近帧数（≤0 ⇒ 120）。</param>
        public FrameStatsWindow(int capacity = 120)
        {
            if (capacity < 1) capacity = 120;
            _samples = new FrameSample[capacity];
        }

        public int Capacity => _samples.Length;
        public int Count => _count;
        public long TotalFrames { get; private set; }

        /// <summary>清空窗口与累计帧数。</summary>
        public void Clear()
        {
            _head = 0;
            _count = 0;
            TotalFrames = 0;
        }

        /// <summary>追加一帧样本（写满后覆盖最旧样本）。</summary>
        public void Add(in FrameSample sample)
        {
            _samples[_head] = sample;
            _head = (_head + 1) % _samples.Length;
            if (_count < _samples.Length) _count++;
            TotalFrames++;
        }

        /// <summary>计算窗口汇总；无样本时返回全零快照（TotalFrames 保留累计值）。</summary>
        public FrameProfileSnapshot Snapshot()
        {
            if (_count == 0)
                return new FrameProfileSnapshot { TotalFrames = TotalFrames };

            int n = _count;
            int len = _samples.Length;
            FrameSample last = _samples[(_head - 1 + len) % len];

            double frameSum = 0, updateSum = 0, fixedSum = 0, drawSum = 0, stepsSum = 0, allocSum = 0, gen0Sum = 0;
            float min = float.MaxValue, max = 0f;
            var frameTimes = new float[n];
            for (int i = 0; i < n; i++)
            {
                // count < capacity 时有效样本位于 [0, count)；写满后全部槽位都有效（顺序不影响汇总）。
                FrameSample s = _samples[i];
                frameTimes[i] = s.FrameMs;
                frameSum += s.FrameMs;
                updateSum += s.UpdateMs;
                fixedSum += s.FixedMs;
                drawSum += s.DrawMs;
                stepsSum += s.FixedSteps;
                allocSum += s.AllocBytes;
                gen0Sum += s.Gen0Delta;
                if (s.FrameMs < min) min = s.FrameMs;
                if (s.FrameMs > max) max = s.FrameMs;
            }

            float frameAvg = (float)(frameSum / n);
            Array.Sort(frameTimes);
            int p99Index = Math.Clamp((int)Math.Ceiling(0.99 * n) - 1, 0, n - 1);

            return new FrameProfileSnapshot
            {
                SampleCount = n,
                TotalFrames = TotalFrames,
                Last = last,
                FpsAvg = frameAvg > 0.0001f ? 1000f / frameAvg : 0f,
                FrameMsAvg = frameAvg,
                FrameMsMin = min,
                FrameMsMax = max,
                FrameMsP99 = frameTimes[p99Index],
                UpdateMsAvg = (float)(updateSum / n),
                FixedMsAvg = (float)(fixedSum / n),
                DrawMsAvg = (float)(drawSum / n),
                FixedStepsAvg = (float)(stepsSum / n),
                AllocKbPerFrameAvg = (float)(allocSum / n) / 1024f,
                Gen0PerFrameAvg = (float)(gen0Sum / n),
                ManagedHeapMb = last.ManagedHeapBytes / (1024f * 1024f),
                WorkingSetMb = last.WorkingSetBytes / (1024f * 1024f),
            };
        }
    }

    /// <summary>
    /// 极简帧性能采样器：订阅 <see cref="EngineGame"/> 的 <c>Ticking / FixedTicking / Rendering</c> 事件，
    /// 逐帧累计并写入 <see cref="Window"/>。**不挂载即零开销**（游戏默认不创建；编辑器性能面板首次打开时懒创建）。
    /// <para>
    /// 只做采样与统计，不参与任何渲染/更新逻辑；<see cref="Dispose"/> 取消订阅。
    /// </para>
    /// </summary>
    public sealed class FrameProfiler : IDisposable
    {
        private readonly EngineGame _game;
        private readonly FrameStatsWindow _window;
        private double _fixedMsAcc;
        private int _fixedStepsAcc;
        private double _drawMsAcc;
        private long _prevTickTimestamp;
        private long _prevAllocBytes = -1;
        private int _prevGen0 = -1;
        private bool _disposed;

        /// <summary>滚动统计窗口（可读取/清空）。</summary>
        public FrameStatsWindow Window => _window;

        /// <summary>自开始采样以来收到的 Draw（Rendering）事件次数（失焦重绘也会计入）。</summary>
        public long DrawFrameEvents { get; private set; }

        /// <summary>在指定宿主上挂载帧采样。</summary>
        /// <param name="game">游戏宿主（非空）。</param>
        /// <param name="capacity">滚动窗口容量（帧，默认 120）。</param>
        public FrameProfiler(EngineGame game, int capacity = 120)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _window = new FrameStatsWindow(capacity);
            _game.FixedTicking += OnFixedTicking;
            _game.Rendering += OnRendering;
            _game.Ticking += OnTicking;
        }

        /// <summary>取得当前滚动窗口汇总快照。</summary>
        public FrameProfileSnapshot Snapshot() => _window.Snapshot();

        /// <summary>重置统计窗口与帧内累计器（不清除总订阅）。</summary>
        public void Reset()
        {
            _window.Clear();
            _fixedMsAcc = 0;
            _fixedStepsAcc = 0;
            _drawMsAcc = 0;
            _prevTickTimestamp = 0;
            _prevAllocBytes = -1;
            _prevGen0 = -1;
            DrawFrameEvents = 0;
        }

        private void OnFixedTicking(object? sender, GameLifecycleEventArgs e)
        {
            if (_disposed) return;
            _fixedMsAcc += e.Duration?.TotalMilliseconds ?? 0;
            _fixedStepsAcc++;
        }

        private void OnRendering(object? sender, GameLifecycleEventArgs e)
        {
            if (_disposed) return;
            _drawMsAcc += e.Duration?.TotalMilliseconds ?? 0;
            DrawFrameEvents++;
        }

        private void OnTicking(object? sender, GameLifecycleEventArgs e)
        {
            if (_disposed) return;

            long now = Stopwatch.GetTimestamp();
            long alloc = GC.GetAllocatedBytesForCurrentThread();
            int gen0 = GC.CollectionCount(0);
            if (_prevTickTimestamp == 0)
            {
                // 第一帧只建立基线（没有"上一帧"可算间隔），不计入样本，避免 min=0 与首帧均值失真。
                _prevTickTimestamp = now;
                _prevAllocBytes = alloc;
                _prevGen0 = gen0;
                _fixedMsAcc = 0;
                _fixedStepsAcc = 0;
                _drawMsAcc = 0;
                return;
            }
            double frameMs = (now - _prevTickTimestamp) * 1000.0 / Stopwatch.Frequency;
            _prevTickTimestamp = now;

            long allocDelta = Math.Max(0, alloc - _prevAllocBytes);
            _prevAllocBytes = alloc;

            int gen0Delta = Math.Max(0, gen0 - _prevGen0);
            _prevGen0 = gen0;

            var sample = new FrameSample
            {
                FrameMs = (float)frameMs,
                UpdateMs = (float)(e.Duration?.TotalMilliseconds ?? 0),
                FixedMs = (float)_fixedMsAcc,
                DrawMs = (float)_drawMsAcc,
                FixedSteps = _fixedStepsAcc,
                AllocBytes = allocDelta,
                Gen0Delta = gen0Delta,
                ManagedHeapBytes = GC.GetTotalMemory(false),
                WorkingSetBytes = e.MemoryUsage ?? 0,
            };
            _window.Add(sample);

            _fixedMsAcc = 0;
            _fixedStepsAcc = 0;
            _drawMsAcc = 0;
        }

        /// <summary>取消订阅（幂等）。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _game.FixedTicking -= OnFixedTicking;
            _game.Rendering -= OnRendering;
            _game.Ticking -= OnTicking;
        }
    }
}
