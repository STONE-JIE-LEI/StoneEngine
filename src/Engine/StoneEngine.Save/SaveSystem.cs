using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Save.Serialization;
using StoneEngine.Save.Snapshot;
using StoneEngine.Save.Slots;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace StoneEngine.Save
{
    /// <summary>
    /// 存档系统实现：编排「采集快照 → 写出文件 → 原子替换 → 加载回填」，
    /// 并管理多槽位与版本迁移。
    /// <para>
    /// <b>线程模型（三阶段）</b>：
    /// <list type="number">
    /// <item><b>Snapshotting</b>（主线程，分帧）：由 <see cref="Pump"/> 每帧采集至多
    ///       <see cref="MaxEntitiesPerFrame"/> 个实体，把运行时状态拷成纯托管 POCO；</item>
    /// <item><b>Writing</b>（后台线程）：<see cref="System.Threading.Tasks.Task.Run(System.Action)"/>
    ///       把只读快照写成 <c>world.sav.tmp</c>；主线程只做一次 <c>IsCompleted</c> 检查，不阻塞；</item>
    /// <item><b>Finalizing</b>（主线程）：原子替换 + 写元数据 + 触发事件。</item>
    /// </list>
    /// </para>
    /// <para>
    /// <b>线程安全规则</b>：后台线程只读快照 POCO，<b>禁止</b>访问 Node / Component /
    /// GPU 资源 / ResourceManager / ChunkManager 等活动对象或注册表 —— 因此组件的 TypeId
    /// 在采集阶段就已冻结进快照。
    /// </para>
    /// <para>
    /// 需要"立刻拿到结果"的场合（测试、退出前保存）用 <see cref="SaveBlocking"/>。
    /// </para>
    /// </summary>
    public sealed class SaveSystem : ISaveSystem
    {
        private readonly ObjectGameAccessor _game;
        private readonly SaveRegistry _registry;
        private readonly SaveMigrationPipeline _migrations;
        private string _saveRoot;

        /// <summary>当前进行中的保存作业；终态后置 null。</summary>
        private SaveJob? _job;

        /// <summary>当前保存作业状态。</summary>
        internal Async.SaveJobState JobState { get; private set; } = Async.SaveJobState.Idle;

        /// <summary>最近一次错误信息。</summary>
        /// <summary>最近一次加载/保存失败的错误信息（成功后清空）；供游戏 UI 展示读档失败原因。</summary>
        public string? LastError { get; private set; }

        /// <summary>当前作业槽位。</summary>
        internal int JobSlotIndex { get; private set; } = -1;

        /// <summary>进度 0..1。</summary>
        internal float JobProgress { get; private set; }

        /// <summary>
        /// 采集阶段每帧最多处理的实体数（默认 512）。
        /// <para>调小可降低单帧峰值耗时，代价是保存整体更晚完成。</para>
        /// </summary>
        public int MaxEntitiesPerFrame { get; set; } = 512;

        /// <summary>
        /// 派生节点判定（由模块在装配期设置，如 Tilemap 集成桥）。
        /// <para>
        /// 采集阶段对每个节点调用一次：返回 true 表示该节点是运行期派生产物，应连同子树整体跳过。
        /// 未设置（null）时不做任何排除。
        /// </para>
        /// </summary>
        public Func<StoneEngine.Nodes.Node, bool>? DerivedNodeFilter { get; set; }

        /// <summary>游玩时长提供者（由游戏设置）。</summary>
        public Func<TimeSpan>? PlayTimeProvider { get; set; }

        /// <summary>游戏版本提供者（由游戏设置）。</summary>
        public Func<string?>? GameVersionProvider { get; set; }

        /// <inheritdoc />
        public event EventHandler<SaveCompletedEventArgs>? SaveCompleted;

        /// <inheritdoc />
        public event EventHandler<SaveFailedEventArgs>? SaveFailed;

        /// <summary>
        /// 构造存档系统。通常由 <see cref="SaveSystemInitializer"/> 调用；
        /// 亦公开供独立验证工具（如 <c>StoneEngine.Scaffold verify-save</c>）直接组装，
        /// 以便在不启动图形宿主的情况下做序列化回归。
        /// </summary>
        /// <param name="game">宿主访问抽象。</param>
        /// <param name="registry">参与者注册表。</param>
        public SaveSystem(ObjectGameAccessor game, SaveRegistry registry)
        {
            _game = game;
            _registry = registry;
            _migrations = new SaveMigrationPipeline(SaveFormat.Version);
            _saveRoot = Path.Combine(ResolveDataRoot(), "Content", "Saves");
        }

        /// <summary>
        /// 存档根基准：优先游戏运行目录（引擎包/游戏包分离时是游戏数据根），
        /// 无 EngineGame 的验证工具回退 exe 目录。
        /// </summary>
        private static string ResolveDataRoot()
        {
            try
            {
                var game = StoneEngine.EngineGame.Instance;
                if (game != null && !string.IsNullOrWhiteSpace(game.RunningDirectory))
                    return game.RunningDirectory;
            }
            catch { }
            return AppContext.BaseDirectory;
        }

        /// <summary>参与者注册表（供模块追加注册）。</summary>
        public SaveRegistry Registry => _registry;

        /// <summary>
        /// 读取指定槽位存档中的实体 Guid 集合（只读诊断用，不修改任何引擎对象）。
        /// <para>
        /// 用途：验证工具与调试面板需要确认「哪些节点真的进了档」——尤其是派生节点
        /// 排除规则（<see cref="DerivedNodeFilter"/>）是否生效。若要检查内存场景是否含某节点，
        /// 会因加载是"覆盖"语义而误判（未入档的内存节点不会被移除）。
        /// </para>
        /// </summary>
        /// <param name="slotIndex">槽位号。</param>
        /// <returns>实体 Guid 集合；文件不存在时返回空集合。</returns>
        public IReadOnlyCollection<Guid> ReadSavedEntityGuids(int slotIndex)
        {
            string savePath = Path.Combine(SaveSlotManager.GetSlotDirectory(_saveRoot, slotIndex), SaveFormat.SaveFileName);
            if (!File.Exists(savePath)) return Array.Empty<Guid>();

            var read = SaveFileReader.Read(savePath);
            var guids = new List<Guid>();
            foreach (var scene in read.Scenes)
                foreach (var entity in scene.Entities)
                    guids.Add(entity.Guid);
            return guids;
        }

        /// <inheritdoc />
        public bool IsBusy => JobState is Async.SaveJobState.Snapshotting
            or Async.SaveJobState.Writing or Async.SaveJobState.Finalizing;

        /// <summary>
        /// 读取指定槽位存档中的 <b>Tilemap 覆盖块清单</b>（只读诊断用，不加载块数据、不修改引擎对象）。
        /// <para>
        /// 用途：确认"该存档带了哪些地图改动"，以及验证存档的<b>自包含性</b> ——
        /// 清单非空即表示地图增量在 <c>world.sav</c> 内，读档时无需依赖槽位目录里的 <c>.chunk</c> 残留。
        /// </para>
        /// </summary>
        /// <param name="slotIndex">槽位号。</param>
        /// <returns>覆盖块清单；文件不存在时返回空集合。</returns>
        public IReadOnlyList<SavedChunkInfo> ReadSavedChunkManifest(int slotIndex)
        {
            string savePath = Path.Combine(SaveSlotManager.GetSlotDirectory(_saveRoot, slotIndex), SaveFormat.SaveFileName);
            if (!File.Exists(savePath)) return Array.Empty<SavedChunkInfo>();

            using var read = SaveFileReader.Open(savePath);
            var list = new List<SavedChunkInfo>(read.Chunks.Count);
            foreach (var c in read.Chunks)
                list.Add(new SavedChunkInfo(c.LayerIndex, c.ChunkX, c.ChunkY, c.Width, c.Height, c.Gids != null));
            return list;
        }

        /// <inheritdoc />
        public string SaveRoot
        {
            get => _saveRoot;
            set => _saveRoot = string.IsNullOrWhiteSpace(value)
                ? Path.Combine(ResolveDataRoot(), "Content", "Saves")
                : value;
        }

        /// <inheritdoc />
        public void RegisterMigration(ISaveMigration migration) => _migrations.Register(migration);

        /// <inheritdoc />
        public IReadOnlyList<SaveSlotInfo> EnumerateSlots() => SaveSlotManager.Enumerate(_saveRoot);

        /// <inheritdoc />
        public SaveSlotInfo? GetSlot(int slotIndex) => SaveSlotManager.Get(_saveRoot, slotIndex);

        /// <inheritdoc />
        public string GetSlotChunksDirectory(int slotIndex)
        {
            string dir = Path.Combine(SaveSlotManager.GetSlotDirectory(_saveRoot, slotIndex), SaveFormat.ChunksDirName);
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <inheritdoc />
        public SaveJobStatus QueryStatus() => new()
        {
            State = JobState.ToString(),
            Progress = JobProgress,
            SlotIndex = JobSlotIndex,
            ErrorMessage = LastError
        };

        /// <summary>
        /// 发起一次保存：<b>立即返回</b>，只做启动工作（建槽位目录、准备采集器），
        /// 之后由 <see cref="Pump"/> 每帧推进状态机。
        /// </summary>
        /// <param name="slotIndex">槽位号（-1 为快速存档槽）。</param>
        /// <param name="metadata">随档元数据（可为 null）。</param>
        public void Save(int slotIndex, SaveMetadata? metadata)
        {
            if (IsBusy)
            {
                Debug.WriteLine("[Save] 已有保存作业进行中，忽略本次请求。");
                return;
            }

            JobSlotIndex = slotIndex;
            JobProgress = 0f;
            LastError = null;

            try
            {
                string slotDir = SaveSlotManager.GetSlotDirectory(_saveRoot, slotIndex);
                string chunksDir = Path.Combine(slotDir, SaveFormat.ChunksDirName);
                Directory.CreateDirectory(slotDir);
                Directory.CreateDirectory(chunksDir);

                var scene = _game.GetActiveScene();
                var job = new SaveJob
                {
                    SlotIndex = slotIndex,
                    Metadata = metadata ?? new SaveMetadata(),
                    SlotDir = slotDir,
                    SavePath = Path.Combine(slotDir, SaveFormat.SaveFileName),
                    TmpPath = Path.Combine(slotDir, SaveFormat.TempSaveFileName),
                    ChunksDir = chunksDir,
                    Scene = scene
                };

                // 采集器（主线程分帧推进）
                job.Capture = new SceneCapture(_registry, DerivedNodeFilter);
                job.Capture.Begin(
                    scene,
                    job.Snapshot,
                    PlayTimeProvider?.Invoke() ?? (metadata?.PlayTime ?? TimeSpan.Zero),
                    GameVersionProvider?.Invoke() ?? metadata?.GameVersion,
                    SaveSlotManager.SerializeMetadata(job.Metadata));

                JobState = Async.SaveJobState.Snapshotting;
                _job = job;
                Debug.WriteLine($"[Save] 开始保存到槽位 {slotIndex}（分帧采集，每帧 {MaxEntitiesPerFrame} 个实体）。");
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        /// <summary>
        /// 主线程每帧推进（由 <see cref="Async.SavePump"/> 调用）。空闲时为空操作。
        /// </summary>
        public void Pump()
        {
            // 终态保留一帧供 UI 读取（进度/错误），下一次推进复位为空闲
            if (_job == null)
            {
                if (JobState is Async.SaveJobState.Completed or Async.SaveJobState.Faulted)
                {
                    JobState = Async.SaveJobState.Idle;
                    JobProgress = 0f;
                }
                return;
            }

            try
            {
                switch (JobState)
                {
                    case Async.SaveJobState.Snapshotting:
                        PumpSnapshotting();
                        break;
                    case Async.SaveJobState.Writing:
                        PumpWriting();
                        break;
                    case Async.SaveJobState.Finalizing:
                        PumpFinalizing();
                        break;
                }
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        /// <summary>阶段 1（主线程分帧）：采集实体，完成后转后台写出。</summary>
        private void PumpSnapshotting()
        {
            var job = _job!;
            bool done = job.Capture.Step(MaxEntitiesPerFrame);
            JobProgress = done ? 0.5f : 0.5f * job.Capture.Progress;

            if (!done) return;

            // 覆盖块采集：需要访问活动的 Tilemap 对象，必须留在主线程（通常只有少量改动块）
            TilemapSaveBridge.CollectChunks(job.Scene, job.Snapshot, job.ChunksDir);

            // 类型表按「索引 == TypeId」冻结；此后快照只读，后台不再触碰注册表
            job.TypeTable.AddRange(_registry.KeysById);

            JobState = Async.SaveJobState.Writing;
            var snapshot = job.Snapshot;
            var typeTable = job.TypeTable;
            string tmpPath = job.TmpPath;
            job.WriteTask = System.Threading.Tasks.Task.Run(() =>
                SnapshotSerializer.Write(snapshot, tmpPath, typeTable));
        }

        /// <summary>阶段 2（后台写出）：主线程只做一次完成检查，不阻塞。</summary>
        private void PumpWriting()
        {
            var job = _job!;
            var task = job.WriteTask;
            if (task == null || !task.IsCompleted) return;

            if (task.IsFaulted)
            {
                Fail(task.Exception?.GetBaseException()
                     ?? new InvalidOperationException("[Save] 后台写出失败。"));
                return;
            }

            JobState = Async.SaveJobState.Finalizing;
        }

        /// <summary>
        /// 是否抓取缩略图（默认开）。关闭后元数据里不会有 <c>thumbnailFile</c>。
        /// </summary>
        public bool ThumbnailsEnabled { get; set; } = true;

        /// <summary>
        /// 缩略图尺寸（默认 320×180）。
        /// </summary>
        public (int Width, int Height) ThumbnailSize { get; set; } =
            (Slots.ThumbnailCapture.DefaultWidth, Slots.ThumbnailCapture.DefaultHeight);

        /// <summary>
        /// <b>宿主在每帧 Draw 完成之后调用</b>（装配期由 <see cref="SaveSystemInitializer"/>
        /// 订阅 <c>EngineGame.Rendering</c> 自动接好）。
        /// <para>
        /// 后备缓冲只在绘制完成后才是完整的一帧，所以在 Update 阶段（<see cref="Pump"/>）读会拿到
        /// 未绘制完或已呈现的内容。这里只做"有请求就抓一次"。
        /// </para>
        /// </summary>
        public void OnFrameRendered()
        {
            var job = _job;
            if (job == null || !job.WantsThumbnail || job.ThumbnailDone) return;

            job.ThumbnailDone = true;   // 无论成败都置位，避免状态机永久等待
            try
            {
                if (_game.GetGraphicsDevice() is GraphicsDevice gd)
                {
                    string path = Path.Combine(job.SlotDir, Slots.ThumbnailCapture.FileName);
                    if (Slots.ThumbnailCapture.TryCapture(gd, path, ThumbnailSize.Width, ThumbnailSize.Height))
                        job.ThumbnailFile = Slots.ThumbnailCapture.FileName;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Save] 缩略图抓取异常（不影响存档）：{ex.Message}");
            }
        }

        /// <summary>阶段 3（主线程收尾）：原子替换 → 元数据 → 事件。</summary>
        private void PumpFinalizing()
        {
            var job = _job!;

            // 缩略图：请求在下一帧「Draw 之后」抓取（此处只是登记，不读后备缓冲）
            if (ThumbnailsEnabled && !job.WantsThumbnail && !job.ThumbnailDone)
            {
                bool hasDevice = _game.GetGraphicsDevice() is GraphicsDevice;
                if (hasDevice)
                {
                    job.WantsThumbnail = true;
                    return;                 // 等待 OnFrameRendered
                }
                job.ThumbnailDone = true;   // 无图形设备（如无头自检）→ 直接跳过，避免卡住流水线
            }
            if (job.WantsThumbnail && !job.ThumbnailDone) return;

            // 原子替换：目标存在用 Replace（同卷原子），否则直接 Move
            if (File.Exists(job.SavePath)) File.Replace(job.TmpPath, job.SavePath, destinationBackupFileName: null);
            else File.Move(job.TmpPath, job.SavePath);

            job.Metadata.SaveVersion = SaveFormat.Version;
            job.Metadata.GameVersion ??= GameVersionProvider?.Invoke();
            job.Metadata.ThumbnailFile = job.ThumbnailFile;
            SaveSlotManager.WriteMetadata(job.SlotDir, job.Metadata);

            JobProgress = 1f;
            JobState = Async.SaveJobState.Completed;
            _job = null;
            SaveCompleted?.Invoke(this, new SaveCompletedEventArgs
            {
                SlotIndex = job.SlotIndex,
                Metadata = job.Metadata
            });
            Debug.WriteLine($"[Save] 已保存到槽位 {job.SlotIndex}：{job.SavePath}");
        }

        /// <summary>
        /// <b>阻塞式</b>保存：内部循环推进状态机直到终态。
        /// <para>
        /// 适用：退出前保存、没有 Update 循环的宿主、自动化测试。
        /// 常规游戏循环请用 <see cref="Save"/> + <see cref="Pump"/>（不卡主线程）。
        /// </para>
        /// </summary>
        /// <param name="slotIndex">槽位号。</param>
        /// <param name="metadata">随档元数据。</param>
        /// <param name="timeoutMs">超时（毫秒），默认 60 秒。</param>
        /// <returns>终态作业状态。</returns>
        public SaveJobStatus SaveBlocking(int slotIndex, SaveMetadata? metadata = null, int timeoutMs = 60000)
        {
            Save(slotIndex, metadata);

            var sw = Stopwatch.StartNew();
            while (IsBusy && sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();
                // 仍在进行（多为等待后台写出）→ 让出时间片，避免空转烧 CPU
                if (IsBusy) System.Threading.Thread.Sleep(1);
            }

            if (IsBusy)
            {
                LastError = $"[Save] 保存超时（>{timeoutMs} ms）。";
                JobState = Async.SaveJobState.Faulted;
                _job = null;
            }
            return QueryStatus();
        }

        /// <summary>把作业置为失败态并清理。</summary>
        private void Fail(Exception ex)
        {
            JobState = Async.SaveJobState.Faulted;
            LastError = ex.Message;
            int slot = _job?.SlotIndex ?? JobSlotIndex;
            _job = null;
            Debug.WriteLine($"[Save] 保存失败：{ex}");
            SaveFailed?.Invoke(this, new SaveFailedEventArgs { SlotIndex = slot, Exception = ex });
        }

        /// <summary>一次保存作业的全部上下文（主线程准备、后台消费）。</summary>
        private sealed class SaveJob
        {
            public int SlotIndex;
            public SaveMetadata Metadata = new();
            public string SlotDir = string.Empty;
            public string SavePath = string.Empty;
            public string TmpPath = string.Empty;
            public string ChunksDir = string.Empty;

            /// <summary>采集时的活动场景（覆盖块采集需要它，仅主线程使用）。</summary>
            public StoneEngine.Scene? Scene;

            public SaveSnapshot Snapshot { get; } = new();
            public SceneCapture Capture = null!;
            public List<string> TypeTable { get; } = new();
            public System.Threading.Tasks.Task? WriteTask;

            /// <summary>是否已请求缩略图抓取（等待宿主在 Draw 之后兑现）。</summary>
            public bool WantsThumbnail;

            /// <summary>缩略图抓取是否已结算（成功或放弃都会置位）。</summary>
            public bool ThumbnailDone;

            /// <summary>抓取成功的缩略图文件名（相对槽位目录）。</summary>
            public string? ThumbnailFile;
        }

        /// <summary>最近一次加载产生的告警（供验证工具与调试控制台读取）。</summary>
        public System.Collections.Generic.IReadOnlyList<string> LastLoadWarnings => _lastLoadWarnings;

        private readonly System.Collections.Generic.List<string> _lastLoadWarnings = new();

        /// <inheritdoc />
        public void Load(int slotIndex)
        {
            _lastLoadWarnings.Clear();
            if (IsBusy)
            {
                Debug.WriteLine("[Save] 正在保存中，忽略本次加载。");
                return;
            }
            try
            {
                string slotDir = SaveSlotManager.GetSlotDirectory(_saveRoot, slotIndex);
                string savePath = Path.Combine(slotDir, SaveFormat.SaveFileName);
                string chunksDir = Path.Combine(slotDir, SaveFormat.ChunksDirName);
                if (!File.Exists(savePath))
                {
                    Debug.WriteLine($"[Save] 存档不存在：{savePath}");
                    return;
                }

                // 流式打开：组件负载按偏移 seek 读取，不在内存中复制整档（用完即释放句柄）
                using var read = SaveFileReader.Open(savePath);

                // 迁移：旧版本存档逐级升级到当前版本（当前档零开销；改写负载时才晋升缓冲）
                int migratedSteps = _migrations.Apply(read);
                if (migratedSteps > 0)
                {
                    string msg = $"[Save] 存档已从 v{read.Version - migratedSteps} 逐级迁移到 v{read.Version}（共 {migratedSteps} 级）。";
                    _lastLoadWarnings.Add(msg);
                    Debug.WriteLine(msg);
                }

                var scene = _game.GetActiveScene();
                if (scene == null)
                {
                    Debug.WriteLine("[Save] 无活动场景，加载中止。");
                    return;
                }

                var deser = new SnapshotDeserializer(_registry);
                var warnings = deser.Apply(scene, read);
                foreach (string w in warnings)
                {
                    _lastLoadWarnings.Add(w);
                    Debug.WriteLine(w);
                }

                // Tilemap 覆盖块恢复：把存档里的地图增量写回槽位目录并应用（自包含，不依赖目录残留）
                int chunksApplied = TilemapSaveBridge.ApplyChunks(read, scene, chunksDir);
                if (chunksApplied > 0)
                    Debug.WriteLine($"[Save] 已应用 {chunksApplied} 个 Tilemap 覆盖块。");

                Debug.WriteLine($"[Save] 已从槽位 {slotIndex} 加载。");
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Debug.WriteLine($"[Save] 加载失败：{ex}");
            }
        }

        /// <inheritdoc />
        public void DeleteSlot(int slotIndex) => SaveSlotManager.Delete(_saveRoot, slotIndex);
    }
}
