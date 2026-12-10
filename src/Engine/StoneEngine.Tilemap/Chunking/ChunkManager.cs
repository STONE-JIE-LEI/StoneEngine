using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Tilemap.Setmx;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
    /// <item>卸载规则：脏块先写存档覆盖再丢弃，干净块直接丢弃（重载可从源还原）；</item>
    /// <item>单游戏线程设计：所有调度在 <see cref="Update"/> 内同步分帧执行，
    ///       <see cref="SaveChunkAsync"/> 签名预留异步、本期同步实现。</item>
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

            // 1) 存档覆盖块优先
            if (_saveDirectory != null)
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

        /// <summary>设置存档目录（null 关闭存档）。</summary>
        public void SetSaveDirectory(string? path)
        {
            _saveDirectory = string.IsNullOrWhiteSpace(path) ? null : path;
        }

        /// <summary>把所有已装载脏块写入存档目录并清脏标记。</summary>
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

            // ① 磁盘上的历史覆盖块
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

            // ② 内存中的脏块（更新，覆盖 ①）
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

        /// <summary>保存单个块（脏块卸载前自动调用；文件不存在则创建）。</summary>
        public void SaveChunk(int layerIndex, int cx, int cy)
        {
            if (_saveDirectory == null) return;
            var grid = GetGrid(layerIndex);
            if (grid == null) return;

            var data = grid.GetChunkGidCopy(cx, cy);
            int cw = data != null ? grid.ChunkWidth(cx) : 0;
            int ch = data != null ? grid.ChunkHeight(cy) : 0;

            if (!WriteOverrideFile(layerIndex, cx, cy, BuildChunkBytes(data, cw, ch)))
                return;
            grid.MarkChunkClean(cx, cy);
        }

        /// <summary>把字节写到覆盖块文件；失败返回 false（不抛）。</summary>
        private bool WriteOverrideFile(int layerIndex, int cx, int cy, byte[] bytes)
        {
            if (_saveDirectory == null) return false;
            try
            {
                Directory.CreateDirectory(_saveDirectory);
                File.WriteAllBytes(GetOverridePath(layerIndex, cx, cy), bytes);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChunkManager] 块 ({cx},{cy}) 存档失败：{ex.Message}");
                return false;
            }
        }

        /// <summary>异步保存单块（本期同步实现，签名预留）。</summary>
        public Task SaveChunkAsync(int layerIndex, int cx, int cy)
        {
            SaveChunk(layerIndex, cx, cy);
            return Task.CompletedTask;
        }

        /// <summary>启动时把存档目录中的覆盖块应用到底层网格（覆盖块内容视为已修改）。</summary>
        internal void LoadOverrides()
        {
            if (_map == null || _saveDirectory == null || !Directory.Exists(_saveDirectory)) return;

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
            cw = ch = 0;
            data = null;
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length < 13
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
