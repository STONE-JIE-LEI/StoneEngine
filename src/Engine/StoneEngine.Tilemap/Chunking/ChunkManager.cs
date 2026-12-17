using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Tilemap.Setmx;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace StoneEngine.Tilemap.Chunking
{
    /// <summary>chunk 加载/卸载事件参数。</summary>
    public sealed class ChunkEventArgs : EventArgs
    {
        /// <summary>图层索引。</summary>
        public int LayerIndex { get; }

        /// <summary>块列坐标。</summary>
        public int ChunkX { get; }

        /// <summary>块行坐标。</summary>
        public int ChunkY { get; }

        /// <summary>构造事件参数。</summary>
        public ChunkEventArgs(int layerIndex, int chunkX, int chunkY)
        {
            LayerIndex = layerIndex;
            ChunkX = chunkX;
            ChunkY = chunkY;
        }
    }

    /// <summary>
    /// chunk 生命周期调度器：<see cref="ChunkingMode.Streaming"/> 模式下以相机为中心
    /// 按半径动态加载/卸载分块（分帧预算防卡顿），并管理"存档覆盖块"的读写。
    /// <para>
    /// 职责边界：
    /// <list type="bullet">
    /// <item>块数据本身存放在各图层的 <see cref="ChunkedTileGrid"/>，本类只做调度与持久化；</item>
    /// <item>加载来源优先级：存档覆盖块 &gt; v6 源文件（按 <see cref="TileMapData.LayerChunkOffsets"/>
    ///       偏移读取）&gt; 零填充空块；</item>
    /// <item>卸载规则：脏块先取字节入队落盘再丢弃，干净块直接丢弃（重载可从源还原）；
    ///       覆盖块写盘由单后台写任务串行完成（同块合并），未落盘字节由读取/快照路径优先消费；</item>
    /// <item>单游戏线程调度：加载/卸载调度在 <see cref="Update"/> 内同步分帧执行；
    ///       <see cref="SaveChunkAsync"/> 为真异步（返回写完可等待的 Task），<see cref="Save"/> 等待全部落盘。</item>
    /// </list>
    /// </para>
    /// </summary>
    public sealed class ChunkManager
    {
        private const string OverrideExtension = ".chunk";
        private const string OverrideSearchPattern = "L*_C*_*" + OverrideExtension;

        private TileMap? _map;
        private ChunkingMode _mode;
        private int _loadRadius;
        private int _unloadRadius;
        private int _maxOps;
        private string? _saveDirectory;

        // v6 源文件缓存（流式重载源）：字节 + RLE 标志
        private byte[]? _sourceRaw;
        private bool _sourceRle;

        private readonly Queue<(int LayerIndex, int Cx, int Cy)> _loadQueue = new();
        private readonly Queue<(int LayerIndex, int Cx, int Cy)> _unloadQueue = new();
        private readonly HashSet<(int LayerIndex, int Cx, int Cy)> _loadQueued = new();
        private readonly HashSet<(int LayerIndex, int Cx, int Cy)> _unloadQueued = new();

        // —— 覆盖块异步写队列 ——
        // 目标：卸载脏块/保存单块时主线程只做内存拷贝 + 入队，磁盘写由单个后台任务串行完成；
        // 同块（同 key）在真正写入前再次入队 ⇒ 只保留最新字节（合并写）。
        // 一致性保证：
        //   · 读取（LoadChunkInternal）先查 _pendingWrites（未落盘的新字节优先于磁盘旧文件）；
        //   · 快照（CaptureOverrides）合并 pending（已卸载块的最新修改不丢）；
        //   · 切换目录/显式 Save()/LoadOverrides 前 FlushPendingWrites() 等待清空。
        private sealed class PendingChunkWrite
        {
            public byte[] Bytes = Array.Empty<byte>();
            public string Directory = string.Empty;
            public readonly List<TaskCompletionSource<bool>> Waiters = new();
        }

        private readonly object _writeSync = new();
        private readonly Queue<(int LayerIndex, int Cx, int Cy)> _writeQueue = new();
        private readonly HashSet<(int LayerIndex, int Cx, int Cy)> _writeQueued = new();
        private readonly Dictionary<(int LayerIndex, int Cx, int Cy), PendingChunkWrite> _pendingWrites = new();
        private Task? _writeWorkerTask;

        /// <summary>仍在排队或写入中的覆盖块写任务数（观测用）。</summary>
        public int PendingWriteCount
        {
            get { lock (_writeSync) return _pendingWrites.Count; }
        }

        // 当前帧相机所在的 chunk 中心（去抖校验用）
        private int _centerCx;
        private int _centerCy;

        /// <summary>实际生效的调度模式（v5 整图源 + Streaming 配置会自动降级为 Resident 并告警）。</summary>
        public ChunkingMode Mode => _mode;

        /// <summary>chunk 加载完成事件（功能组件据此局部构建产物）。</summary>
        public event EventHandler<ChunkEventArgs>? ChunkLoaded;

        /// <summary>chunk 卸载完成事件（功能组件据此销毁对应产物）。</summary>
        public event EventHandler<ChunkEventArgs>? ChunkUnloaded;

        /// <summary>当前已装载块总数（跨图层汇总）。</summary>
        public int LoadedChunkCount => SumGrids(static g => g.LoadedChunkCount);

        /// <summary>当前脏块总数（跨图层汇总）。</summary>
        public int DirtyChunkCount => SumGrids(static g => g.DirtyChunkCount);

        /// <summary>待加载队列长度（观测用）。</summary>
        public int PendingLoadCount => _loadQueue.Count;

        /// <summary>上一帧实际执行的加载数（观测用）。</summary>
        public int LastFrameLoads { get; private set; }

        /// <summary>上一帧实际执行的卸载数（观测用）。</summary>
        public int LastFrameUnloads { get; private set; }

        /// <summary>存档目录（null = 未启用存档）。</summary>
        public string? SaveDirectory => _saveDirectory;

        /// <summary>构造调度器（配置取自 <see cref="TileChunkingOptions"/>）。</summary>
        internal ChunkManager(TileChunkingOptions options)
        {
            _mode = options.Mode;
            _loadRadius = Math.Max(0, options.LoadRadiusChunks);
            _unloadRadius = Math.Max(_loadRadius + 1, options.UnloadRadiusChunks);
            _maxOps = Math.Max(1, options.MaxOperationsPerFrame);
        }

        private int SumGrids(Func<ChunkedTileGrid, int> selector)
        {
            if (_map == null) return 0;
            int sum = 0;
            foreach (var layer in _map.Layers)
                if (layer.ChunkedGrid is { } g) sum += selector(g);
            return sum;
        }

        // ============================================================
        //  挂载 / 初始化
        // ============================================================

        /// <summary>挂载到 TileMap（SetData 之后调用；流式模式下缓存 v6 源文件字节）。</summary>
        internal void Attach(TileMap map)
        {
            _map = map ?? throw new ArgumentNullException(nameof(map));
            if (_mode == ChunkingMode.Streaming)
            {
                if (map.Data?.LayerChunkOffsets == null)
                {
                    // v5 整图源无块偏移表，无法按块重读 → 降级常驻
                    _mode = ChunkingMode.Resident;
                    Debug.WriteLine(
                        "[ChunkManager] 整图源（v5/程序化数据）不支持流式加载，已自动降级为 Resident 模式。");
                }
                else
                {
                    CacheSource(map.Data);
                    if (_sourceRaw == null)
                    {
                        _mode = ChunkingMode.Resident;
                        Debug.WriteLine("[ChunkManager] 源文件缓存失败，已降级为 Resident 模式。");
                    }
                }
            }
        }

        /// <summary>缓存 v6 源文件字节供流式重载（压缩格式在内存中的体积远小于解包数据）。</summary>
        private void CacheSource(TileMapData data)
        {
            try
            {
                if (string.IsNullOrEmpty(data.SourceUri)) { _sourceRaw = null; return; }
                _sourceRaw = ResourceHelper.LoadBytes(data.SourceUri, data.SourceBaseDirectory ?? "");
                // Header: Magic(0..3) + Version(4) + Flags(5)
                _sourceRle = _sourceRaw.Length > 6
                    && (_sourceRaw[5] & SetmxFormat.FlagHasCompressedData) != 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChunkManager] 源文件缓存失败：{ex.Message}");
                _sourceRaw = null;
            }
        }

        /// <summary>流式模式初始卸载（SetData 时全图切片后调用，等待首帧按相机半径加载）。</summary>
        internal void UnloadAll()
        {
            if (_map == null) return;
            for (int li = 0; li < _map.Layers.Count; li++)
            {
                if (_map.Layers[li].ChunkedGrid is not { } grid) continue;
                foreach (var (cx, cy) in grid.GetLoadedChunkCoords())
                    UnloadChunkInternal(li, cx, cy);
            }
            _loadQueue.Clear();
            _loadQueued.Clear();
            _unloadQueue.Clear();
            _unloadQueued.Clear();
        }

        // ============================================================
        //  每帧调度
        // ============================================================

        /// <summary>
        /// 每帧调度：相机中心 → 期望加载/卸载集合 → 入队 → 分帧执行。
        /// Resident 模式为空操作。
        /// </summary>
        /// <param name="cam">相机（null 时以地图中心为基准）。</param>
        /// <param name="vpW">视口宽（像素）。</param>
        /// <param name="vpH">视口高（像素）。</param>
        public void Update(ICamera2D? cam, int vpW, int vpH)
        {
            LastFrameLoads = 0;
            LastFrameUnloads = 0;
            if (_map == null || _mode != ChunkingMode.Streaming) return;
            var map = _map;
            var data = map.Data;
            if (data == null || map.Layers.Count == 0) return;

            int chunkSize = Math.Max(1, data.ChunkSize);
            if (cam != null)
            {
                // 渲染视口空间（虚拟分辨率 RT / 设计空间）→ 世界：显式逆相机矩阵。
                // 不用 ScreenToWorld——那是窗口像素（含呈现变换）语义。
                var world = Vector2.Transform(new Vector2(vpW / 2f, vpH / 2f), cam.GetInverseMatrix());
                var (tx, ty) = map.WorldToTile(world, 0);
                _centerCx = tx / chunkSize;
                _centerCy = ty / chunkSize;
            }
            else
            {
                _centerCx = data.Width / 2 / chunkSize;
                _centerCy = data.Height / 2 / chunkSize;
            }

            for (int li = 0; li < map.Layers.Count; li++)
            {
                if (map.Layers[li].ChunkedGrid is not { } grid) continue;

                // 期望加载：相机 ± LoadRadius 内未装载块入队
                int lx0 = Math.Max(0, _centerCx - _loadRadius);
                int lx1 = Math.Min(grid.ChunkCountX - 1, _centerCx + _loadRadius);
                int ly0 = Math.Max(0, _centerCy - _loadRadius);
                int ly1 = Math.Min(grid.ChunkCountY - 1, _centerCy + _loadRadius);
                for (int cy = ly0; cy <= ly1; cy++)
                {
                    for (int cx = lx0; cx <= lx1; cx++)
                    {
                        if (grid.IsChunkLoaded(cx, cy)) continue;
                        var key = (li, cx, cy);
                        if (_loadQueued.Add(key)) _loadQueue.Enqueue(key);
                    }
                }

                // 期望卸载：装载块超出 UnloadRadius 入队
                foreach (var (cx, cy) in grid.GetLoadedChunkCoords())
                {
                    if (Math.Abs(cx - _centerCx) <= _unloadRadius
                        && Math.Abs(cy - _centerCy) <= _unloadRadius) continue;
                    var key = (li, cx, cy);
                    if (_unloadQueued.Add(key)) _unloadQueue.Enqueue(key);
                }
            }

            // 分帧执行：先卸载（释放内存）后加载
            while (LastFrameUnloads < _maxOps && _unloadQueue.Count > 0)
            {
                var (li, cx, cy) = _unloadQueue.Dequeue();
                _unloadQueued.Remove((li, cx, cy));
                if (Math.Abs(cx - _centerCx) > _unloadRadius
                    || Math.Abs(cy - _centerCy) > _unloadRadius)
                {
                    UnloadChunkInternal(li, cx, cy);
                    LastFrameUnloads++;
                }
                // 相机已折返滞回带内 → 放弃卸载（键已出队，下帧按需重判）
            }
            while (LastFrameLoads < _maxOps && _loadQueue.Count > 0)
            {
                var (li, cx, cy) = _loadQueue.Dequeue();
                _loadQueued.Remove((li, cx, cy));
                if (Math.Abs(cx - _centerCx) <= _loadRadius
                    && Math.Abs(cy - _centerCy) <= _loadRadius)
                {
                    LoadChunkInternal(li, cx, cy);
                    LastFrameLoads++;
                }
                // 相机已离开 → 放弃加载
            }
        }

        // ============================================================
        //  单块加载 / 卸载
        // ============================================================

        private ChunkedTileGrid? GetGrid(int layerIndex)
        {
            if (_map == null || (uint)layerIndex >= (uint)_map.Layers.Count) return null;
            return _map.Layers[layerIndex].ChunkedGrid;
        }

        private void LoadChunkInternal(int layerIndex, int cx, int cy)
        {
            var grid = GetGrid(layerIndex);
            if (grid == null || grid.IsChunkLoaded(cx, cy)) return;

            bool loaded = false;

            // 1a) 待落盘的异步覆盖块优先（同一块刚卸载/保存但后台还没写完 → 直接读内存里的最新字节，
            //     避免读回磁盘上的旧内容而丢失最近的修改）
            if (_saveDirectory != null && TryGetPendingOverride(layerIndex, cx, cy, out var pendingData))
            {
                if (pendingData != null)
                    grid.LoadChunkData(cx, cy, pendingData);
                else
                    grid.EnsureChunkLoaded(cx, cy);   // 行为 null 编码的空覆盖
                grid.MarkChunkClean(cx, cy);
                loaded = true;
            }

            // 1b) 存档覆盖块优先（磁盘）
            if (!loaded && _saveDirectory != null)
            {
                var path = GetOverridePath(layerIndex, cx, cy);
                if (File.Exists(path) && TryReadOverride(path, out _, out _, out var overrideData))
                {
                    if (overrideData != null)
                        grid.LoadChunkData(cx, cy, overrideData);
                    else
                        grid.EnsureChunkLoaded(cx, cy);   // 覆盖块标记为"空"
                    grid.MarkChunkClean(cx, cy);          // 内容与存档一致
                    loaded = true;
                }
            }

            // 2) v6 源文件按偏移读取
            if (!loaded && _sourceRaw != null)
            {
                var offsets = _map?.Data?.LayerChunkOffsets;
                if (offsets != null && layerIndex < offsets.Count)
                {
                    int cols = ChunkCols(layerIndex);
                    long off = offsets[layerIndex][cy * cols + cx];
                    if (off >= 0)
                    {
                        try
                        {
                            using var ms = new MemoryStream(_sourceRaw);
                            using var br = new BinaryReader(ms);
                            ms.Position = off;
                            var chunk = SetmxMapLoader.ReadChunkData(br, _sourceRle, out _, out _);
                            if (chunk != null)
                            {
                                grid.LoadChunkData(cx, cy, chunk);
                                grid.MarkChunkClean(cx, cy);   // 基底数据不算"修改"
                                loaded = true;
                            }
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"[ChunkManager] 块 ({cx},{cy}) 源读取失败：{ex.Message}");
                        }
                    }
                }
            }

            // 3) 兜底：零填充空块
            if (!loaded)
                grid.EnsureChunkLoaded(cx, cy);

            ChunkLoaded?.Invoke(this, new ChunkEventArgs(layerIndex, cx, cy));
        }

        private void UnloadChunkInternal(int layerIndex, int cx, int cy)
        {
            var grid = GetGrid(layerIndex);
            if (grid == null || !grid.IsChunkLoaded(cx, cy)) return;
            if (grid.IsChunkDirty(cx, cy))
                SaveChunk(layerIndex, cx, cy);   // 脏块先落盘再丢弃
            grid.UnloadChunk(cx, cy);
            ChunkUnloaded?.Invoke(this, new ChunkEventArgs(layerIndex, cx, cy));
        }

        private int ChunkCols(int layerIndex)
        {
            var data = _map?.Data;
            if (data == null) return 1;
            int chunkSize = Math.Max(1, data.ChunkSize);
            return Math.Max(1, (data.Width + chunkSize - 1) / chunkSize);
        }

        // ============================================================
        //  存档（覆盖块）
        // ============================================================

        /// <summary>设置存档目录（null 关闭存档）。<b>切换目录前会等待旧目录的排队写入落盘</b>，避免写错目录或丢块。</summary>
        public void SetSaveDirectory(string? path)
        {
            string? next = string.IsNullOrWhiteSpace(path) ? null : path;
            if (!string.Equals(next, _saveDirectory, StringComparison.Ordinal))
                FlushPendingWrites();
            _saveDirectory = next;
        }

        /// <summary>把所有已装载脏块写入存档目录并清脏标记；**等待全部排队写入落盘后返回**（显式保存语义）。</summary>
        public void Save()
        {
            if (_map == null) return;
            for (int li = 0; li < _map.Layers.Count; li++)
            {
                if (_map.Layers[li].ChunkedGrid is not { } grid) continue;
                foreach (var (cx, cy) in grid.GetLoadedChunkCoords())
                {
                    if (grid.IsChunkDirty(cx, cy))
                        SaveChunk(li, cx, cy);
                }
            }
            FlushPendingWrites();
        }

        /// <summary>
        /// 等待所有覆盖块异步写入完成（队列为空且无在写任务）。
        /// </summary>
        /// <param name="timeoutMs">超时毫秒；≤0 表示无限等待。</param>
        /// <returns>全部落盘返回 true；超时返回 false（后台写线程仍会继续写完）。</returns>
        public bool FlushPendingWrites(int timeoutMs = 10000)
        {
            var sw = Stopwatch.StartNew();
            lock (_writeSync)
            {
                while (_pendingWrites.Count > 0)
                {
                    if (timeoutMs > 0)
                    {
                        int remaining = timeoutMs - (int)sw.ElapsedMilliseconds;
                        if (remaining <= 0) return false;
                        Monitor.Wait(_writeSync, remaining);
                    }
                    else
                    {
                        Monitor.Wait(_writeSync);
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// 枚举当前<b>已装载且脏</b>的块坐标（内存中尚未落盘的修改）。
        /// </summary>
        /// <returns>（图层, 块列, 块行）序列。</returns>
        public IEnumerable<(int Layer, int Cx, int Cy)> EnumerateDirtyChunks()
        {
            if (_map == null) yield break;
            for (int li = 0; li < _map.Layers.Count; li++)
            {
                if (_map.Layers[li].ChunkedGrid is not { } grid) continue;
                foreach (var (cx, cy) in grid.GetLoadedChunkCoords())
                {
                    if (grid.IsChunkDirty(cx, cy)) yield return (li, cx, cy);
                }
            }
        }

        /// <summary>
        /// 把块的 GID 数据编码为 <c>STCH</c> 覆盖块字节（Magic + 版本 + 宽高 + 数据）。
        /// <para>
        /// 抽出来供存档系统复用：既可写文件，也可直接嵌入 <c>world.sav</c> 的 Tilemap 段。
        /// <paramref name="gids"/> 为 null（或宽高为 0）时编码为"空覆盖"。
        /// </para>
        /// </summary>
        /// <param name="gids">GID 数据（行优先）；null = 空覆盖。</param>
        /// <param name="cw">块宽（格）。</param>
        /// <param name="ch">块高（格）。</param>
        /// <returns>STCH 字节。</returns>
        public static byte[] BuildChunkBytes(ushort[]? gids, int cw, int ch)
        {
            byte[] buffer = new byte[9 + (gids != null ? gids.Length * 2 : 0)];
            buffer[0] = (byte)'S'; buffer[1] = (byte)'T'; buffer[2] = (byte)'C'; buffer[3] = (byte)'H';
            buffer[4] = 1;   // 版本
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)cw), 0, buffer, 5, 2);
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)ch), 0, buffer, 7, 2);
            if (gids != null)
                Buffer.BlockCopy(gids, 0, buffer, 9, gids.Length * 2);
            return buffer;
        }

        /// <summary>
        /// 采集当前<b>全部覆盖块</b>（地图修改增量）：磁盘上已有的历史覆盖 ∪ 内存中的脏块，内存优先。
        /// <para>
        /// 用于把"该时刻的完整地图改动"存进存档（<c>world.sav</c> 的 Tilemap 段），
        /// 使存档自包含 —— 不依赖槽位目录里残留的 <c>.chunk</c> 文件。
        /// </para>
        /// </summary>
        /// <returns>覆盖块列表（按图层/块坐标排序，便于稳定复现）。</returns>
        public IReadOnlyList<ChunkOverride> CaptureOverrides()
        {
            var merged = new Dictionary<(int Layer, int Cx, int Cy), ChunkOverride>();

            // ① 先取异步写队列快照（与后台写线程互斥）。
            //    ★ 顺序必须「先快照、后扫磁盘」：后台线程写完文件后会移除 pending。
            //      若先扫磁盘（旧文件）→ 后台恰好完成并移除 pending → 再取 pending 为空，就会漏掉最新修改。
            //      先取快照则：pending 未完成 → ② 覆盖磁盘旧值；已完成 → 快照仍带同内容或扫到新文件，结果一致。
            List<((int Layer, int Cx, int Cy) Key, byte[] Bytes)>? pendingSnapshot = null;
            lock (_writeSync)
            {
                if (_pendingWrites.Count > 0)
                {
                    pendingSnapshot = new List<((int Layer, int Cx, int Cy) Key, byte[] Bytes)>(_pendingWrites.Count);
                    foreach (var kv in _pendingWrites)
                        pendingSnapshot.Add((kv.Key, kv.Value.Bytes));
                }
            }

            // ② 磁盘上的历史覆盖块
            if (_saveDirectory != null && Directory.Exists(_saveDirectory))
            {
                foreach (string path in Directory.GetFiles(_saveDirectory, OverrideSearchPattern))
                {
                    if (!TryParseOverrideName(Path.GetFileNameWithoutExtension(path), out int li, out int cx, out int cy))
                        continue;
                    var grid = GetGrid(li);
                    if (grid == null || !grid.ContainsChunk(cx, cy)) continue;   // 地图尺寸变化 → 丢弃越界覆盖
                    if (!TryReadOverride(path, out ushort cw, out ushort ch, out ushort[]? gids)) continue;

                    merged[(li, cx, cy)] = new ChunkOverride
                    {
                        LayerIndex = li,
                        ChunkX = cx,
                        ChunkY = cy,
                        Width = cw,
                        Height = ch,
                        Gids = gids
                    };
                }
            }

            // ③ 写队列快照覆盖磁盘（已卸载块的最新内容；内存脏块 ④ 会覆盖同一 key）
            if (pendingSnapshot != null)
            {
                foreach (var (key, bytes) in pendingSnapshot)
                {
                    var grid = GetGrid(key.Layer);
                    if (grid == null || !grid.ContainsChunk(key.Cx, key.Cy)) continue;
                    if (!TryParseOverrideBytes(bytes, out ushort cw, out ushort ch, out ushort[]? gids)) continue;
                    merged[key] = new ChunkOverride
                    {
                        LayerIndex = key.Layer,
                        ChunkX = key.Cx,
                        ChunkY = key.Cy,
                        Width = cw,
                        Height = ch,
                        Gids = gids
                    };
                }
            }

            // ④ 内存中的脏块（更新，覆盖 ② / ③）
            if (_map != null)
            {
                for (int li = 0; li < _map.Layers.Count; li++)
                {
                    if (_map.Layers[li].ChunkedGrid is not { } grid) continue;
                    foreach (var (cx, cy) in grid.GetLoadedChunkCoords())
                    {
                        if (!grid.IsChunkDirty(cx, cy)) continue;
                        merged[(li, cx, cy)] = new ChunkOverride
                        {
                            LayerIndex = li,
                            ChunkX = cx,
                            ChunkY = cy,
                            Width = (ushort)grid.ChunkWidth(cx),
                            Height = (ushort)grid.ChunkHeight(cy),
                            Gids = grid.GetChunkGidCopy(cx, cy)
                        };
                    }
                }
            }

            var list = new List<ChunkOverride>(merged.Values);
            list.Sort(static (a, b) =>
            {
                int c = a.LayerIndex.CompareTo(b.LayerIndex);
                if (c != 0) return c;
                c = a.ChunkY.CompareTo(b.ChunkY);
                return c != 0 ? c : a.ChunkX.CompareTo(b.ChunkX);
            });
            return list;
        }

        /// <summary>
        /// 把覆盖块应用到地图：写入内存网格（内容视为与存档一致）<b>并落盘</b>到当前存档目录。
        /// <para>
        /// 落盘是关键：流式加载（含卸载后重载、以及下次 <c>TetData</c> 时的
        /// <see cref="LoadOverrides"/>）都从存档目录读覆盖块，只有把存档里的数据写回去，
        /// 后续按需加载才会得到与存档一致的结果。
        /// </para>
        /// </summary>
        /// <param name="overrides">覆盖块集合。</param>
        /// <returns>实际应用的块数。</returns>
        public int ApplyOverrides(IEnumerable<ChunkOverride> overrides)
        {
            if (_map == null || overrides == null) return 0;
            int applied = 0;

            foreach (ChunkOverride o in overrides)
            {
                var grid = GetGrid(o.LayerIndex);
                if (grid == null || !grid.ContainsChunk(o.ChunkX, o.ChunkY)) continue;

                int cw = grid.ChunkWidth(o.ChunkX);
                int ch = grid.ChunkHeight(o.ChunkY);
                ushort[]? gids = o.Gids;
                if (gids != null && gids.Length != cw * ch)
                {
                    Debug.WriteLine($"[ChunkManager] 覆盖块 L{o.LayerIndex}_C{o.ChunkX}_{o.ChunkY} " +
                        $"尺寸不符（{gids.Length} ≠ {cw * ch}，地图可能已改尺寸），已跳过。");
                    continue;
                }

                bool wasLoaded = grid.IsChunkLoaded(o.ChunkX, o.ChunkY);

                if (gids != null) grid.LoadChunkData(o.ChunkX, o.ChunkY, gids);
                else grid.EnsureChunkLoaded(o.ChunkX, o.ChunkY);
                grid.MarkChunkClean(o.ChunkX, o.ChunkY);

                if (_saveDirectory != null)
                    WriteOverrideFile(o.LayerIndex, o.ChunkX, o.ChunkY,
                        BuildChunkBytes(gids, gids != null ? cw : 0, gids != null ? ch : 0));

                // 仅在"原本未装载"时通知，避免对已装载块重复构建产物（碰撞体等）
                if (!wasLoaded)
                    ChunkLoaded?.Invoke(this, new ChunkEventArgs(o.LayerIndex, o.ChunkX, o.ChunkY));

                applied++;
            }
            return applied;
        }

        /// <summary>
        /// 保存单个块（脏块卸载前自动调用；文件不存在则创建）。
        /// <para>异步实现：主线程拷贝块字节后入队即返回，磁盘写由后台串行任务完成；
        /// 需要确保落盘请调用 <see cref="FlushPendingWrites"/> 或使用 <see cref="Save"/> / <see cref="SaveChunkAsync"/>。</para>
        /// </summary>
        public void SaveChunk(int layerIndex, int cx, int cy)
        {
            EnqueueChunkSave(layerIndex, cx, cy, out _);
        }

        /// <summary>入队保存单个块；返回 false 表示未启用存档目录/块不存在。</summary>
        private bool EnqueueChunkSave(int layerIndex, int cx, int cy, out Task? completion)
        {
            completion = null;
            if (_saveDirectory == null) return false;
            var grid = GetGrid(layerIndex);
            if (grid == null) return false;

            var data = grid.GetChunkGidCopy(cx, cy);
            int cw = data != null ? grid.ChunkWidth(cx) : 0;
            int ch = data != null ? grid.ChunkHeight(cy) : 0;

            if (!EnqueueOverrideWrite(layerIndex, cx, cy, BuildChunkBytes(data, cw, ch), out completion))
                return false;
            grid.MarkChunkClean(cx, cy);
            return true;
        }

        /// <summary>把字节写到覆盖块文件；失败返回 false（不抛）。</summary>
        /// <remarks>
        /// 原子写：先写同目录 <c>.tmp</c> 再整体替换目标文件，避免写到一半崩溃/断电留下半截覆盖块
        /// （读档时会被 <see cref="LoadOverrides"/> 误当成有效数据）。
        /// </remarks>
        private bool WriteOverrideFile(int layerIndex, int cx, int cy, byte[] bytes)
            => _saveDirectory != null && WriteOverrideFileAt(_saveDirectory, layerIndex, cx, cy, bytes);

        /// <summary>按指定目录原子写覆盖块（同步版本；异步写队列后台线程共用同一实现）。</summary>
        private static bool WriteOverrideFileAt(string directory, int layerIndex, int cx, int cy, byte[] bytes)
        {
            string? tmpPath = null;
            try
            {
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, $"L{layerIndex}_C{cx}_{cy}{OverrideExtension}");
                tmpPath = path + ".tmp";
                File.WriteAllBytes(tmpPath, bytes);
                File.Move(tmpPath, path, overwrite: true);
                tmpPath = null;
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChunkManager] 块 ({cx},{cy}) 存档失败：{ex.Message}");
                if (tmpPath != null)
                {
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                }
                return false;
            }
        }

        /// <summary>
        /// 异步保存单块：入队后返回的任务在后台写入完成时结束（返回值 true=写盘成功）。
        /// 未启用存档目录/块不存在 ⇒ 返回已完成任务。
        /// </summary>
        public Task SaveChunkAsync(int layerIndex, int cx, int cy)
        {
            if (!EnqueueChunkSave(layerIndex, cx, cy, out Task? completion) || completion == null)
                return Task.CompletedTask;
            return completion;
        }

        // ==================== 异步写队列内部 ====================

        /// <summary>入队一次覆盖块写（不抛）。同块合并：真正写入前再次入队只保留最新字节。</summary>
        private bool EnqueueOverrideWrite(int layerIndex, int cx, int cy, byte[] bytes, out Task? completion)
        {
            completion = null;
            string? dir = _saveDirectory;
            if (dir == null) return false;

            var key = (layerIndex, cx, cy);
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            completion = tcs.Task;

            lock (_writeSync)
            {
                if (_pendingWrites.TryGetValue(key, out var pending) && _writeQueued.Contains(key))
                {
                    // 还没被后台线程取走：直接替换为最新字节（合并写），任务挂到同一批次上
                    pending.Bytes = bytes;
                    pending.Directory = dir;
                    pending.Waiters.Add(tcs);
                }
                else
                {
                    // 无待写任务，或旧任务正在写入中（不能改它的 Bytes）⇒ 新建待写项排在后面，旧任务写完后会再写最新字节
                    var next = new PendingChunkWrite { Bytes = bytes, Directory = dir };
                    next.Waiters.Add(tcs);
                    _pendingWrites[key] = next;
                    _writeQueued.Add(key);
                    _writeQueue.Enqueue(key);
                }

                EnsureWriteWorkerLocked();
                Monitor.PulseAll(_writeSync);
            }
            return true;
        }

        private void EnsureWriteWorkerLocked()
        {
            if (_writeWorkerTask != null) return;
            _writeWorkerTask = Task.Factory.StartNew(WriteLoop, CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        /// <summary>后台写线程：串行消费队列；空闲 500ms 自动退出（下次入队重启），不常驻线程。</summary>
        private void WriteLoop()
        {
            while (true)
            {
                (int LayerIndex, int Cx, int Cy) key;
                PendingChunkWrite? pending;
                lock (_writeSync)
                {
                    while (_writeQueue.Count == 0)
                    {
                        if (!Monitor.Wait(_writeSync, 500) && _writeQueue.Count == 0)
                        {
                            _writeWorkerTask = null;
                            Monitor.PulseAll(_writeSync);
                            return;
                        }
                    }
                    key = _writeQueue.Dequeue();
                    _writeQueued.Remove(key);
                    if (!_pendingWrites.TryGetValue(key, out pending)) continue;
                }

                bool ok = WriteOverrideFileAt(pending.Directory, key.LayerIndex, key.Cx, key.Cy, pending.Bytes);

                lock (_writeSync)
                {
                    if (_pendingWrites.TryGetValue(key, out var current) && ReferenceEquals(current, pending))
                        _pendingWrites.Remove(key);
                    foreach (var waiter in pending.Waiters)
                        waiter.TrySetResult(ok);
                    pending.Waiters.Clear();
                    Monitor.PulseAll(_writeSync);
                }
            }
        }

        /// <summary>读取某块尚未落盘的最新覆盖块字节（供 LoadChunkInternal 优先于磁盘旧文件）；无则返回 false。</summary>
        private bool TryGetPendingOverride(int layerIndex, int cx, int cy, out ushort[]? data)
        {
            data = null;
            byte[]? bytes = null;
            lock (_writeSync)
            {
                if (_pendingWrites.TryGetValue((layerIndex, cx, cy), out var pending))
                    bytes = pending.Bytes;
            }
            if (bytes == null) return false;
            return TryParseOverrideBytes(bytes, out _, out _, out data);
        }

        /// <summary>启动时把存档目录中的覆盖块应用到底层网格（覆盖块内容视为已修改）。</summary>
        internal void LoadOverrides()
        {
            if (_map == null || _saveDirectory == null) return;
            FlushPendingWrites();   // 先把待写覆盖块落盘，再按目录扫描（避免漏读最新修改）
            if (!Directory.Exists(_saveDirectory)) return;

            foreach (var path in Directory.GetFiles(_saveDirectory, OverrideSearchPattern))
            {
                if (!TryParseOverrideName(Path.GetFileNameWithoutExtension(path), out int li, out int cx, out int cy))
                    continue;

                var grid = GetGrid(li);
                if (grid == null || !grid.ContainsChunk(cx, cy)) continue;

                try
                {
                    if (!TryReadOverride(path, out _, out _, out var overrideData)) continue;
                    if (overrideData != null)
                        grid.LoadChunkData(cx, cy, overrideData);   // 标脏
                    else
                        grid.EnsureChunkLoaded(cx, cy);             // 空覆盖
                    grid.MarkChunkClean(cx, cy);
                    ChunkLoaded?.Invoke(this, new ChunkEventArgs(li, cx, cy));
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[ChunkManager] 覆盖块 '{Path.GetFileName(path)}' 加载失败：{ex.Message}");
                }
            }
        }

        /// <summary>解析覆盖块文件名 <c>L{layer}_C{cx}_{cy}</c>（不含扩展名）。</summary>
        private static bool TryParseOverrideName(string nameWithoutExtension,
            out int layerIndex, out int cx, out int cy)
        {
            layerIndex = cx = cy = 0;
            var parts = nameWithoutExtension.Split('_');
            if (parts.Length != 3
                || !parts[0].StartsWith("L", StringComparison.Ordinal)
                || !parts[1].StartsWith("C", StringComparison.Ordinal)
                || !int.TryParse(parts[0].AsSpan(1), out layerIndex)
                || !int.TryParse(parts[1].AsSpan(1), out cx)
                || !int.TryParse(parts[2], out cy))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// 读取覆盖块文件（STCH 格式）。
        /// </summary>
        /// <param name="path">文件路径。</param>
        /// <param name="cw">块宽（格）。</param>
        /// <param name="ch">块高（格）。</param>
        /// <param name="data">GID 数据；null 表示"空覆盖"。格式非法时返回 false。</param>
        /// <returns>是否成功解析。</returns>
        private static bool TryReadOverride(string path, out ushort cw, out ushort ch, out ushort[]? data)
        {
            return TryParseOverrideBytes(File.ReadAllBytes(path), out cw, out ch, out data);
        }

        /// <summary>
        /// 解析 STCH 覆盖块字节（文件读取 / 异步待写队列 / 快照合并共用同一实现）。
        /// 宽或高为 0 ⇒ 合法"空覆盖"（<see cref="BuildChunkBytes"/> 对 null 数据的编码，9 字节）。
        /// </summary>
        private static bool TryParseOverrideBytes(byte[] bytes, out ushort cw, out ushort ch, out ushort[]? data)
        {
            cw = ch = 0;
            data = null;
            if (bytes.Length < 9
                || bytes[0] != (byte)'S' || bytes[1] != (byte)'T'
                || bytes[2] != (byte)'C' || bytes[3] != (byte)'H'
                || bytes[4] != 1)
            {
                return false;
            }
            cw = BitConverter.ToUInt16(bytes, 5);
            ch = BitConverter.ToUInt16(bytes, 7);
            if (cw == 0 || ch == 0) return true;   // 空覆盖（用户清空的块）
            int count = cw * ch;
            if (bytes.Length < 9 + count * 2) return false;
            data = new ushort[count];
            Buffer.BlockCopy(bytes, 9, data, 0, count * 2);
            return true;
        }

        private string GetOverridePath(int layerIndex, int cx, int cy) =>
            Path.Combine(_saveDirectory!, $"L{layerIndex}_C{cx}_{cy}{OverrideExtension}");
    }
}
