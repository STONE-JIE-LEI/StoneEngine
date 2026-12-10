using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using StoneEngine;

namespace StoneEngine.SceneAssets
{
    /// <summary>一次异步切关的进度状态。</summary>
    public enum LevelTransitionState
    {
        /// <summary>已排队，尚未开始读盘。</summary>
        Queued,
        /// <summary>后台读取/反序列化关卡文档中。</summary>
        Loading,
        /// <summary>主线程装配（模板展开/引用展开/场景构建）中。</summary>
        Mounting,
        /// <summary>完成：新关卡已挂载。</summary>
        Completed,
        /// <summary>失败：保留原关卡。</summary>
        Failed,
        /// <summary>被取消：保留原关卡。</summary>
        Cancelled,
    }

    /// <summary>异步切关句柄（轮询 <see cref="State"/>/<see cref="Progress"/>）。</summary>
    public sealed class LevelTransitionHandle
    {
        internal LevelTransitionHandle(string levelId, string path, bool additive)
        {
            LevelId = levelId;
            Path = path;
            Additive = additive;
        }

        /// <summary>目标关卡 Id。</summary>
        public string LevelId { get; }

        /// <summary>目标关卡文件绝对路径。</summary>
        public string Path { get; }

        /// <summary>是否叠加挂载（不卸载已有基础关卡）。</summary>
        public bool Additive { get; }

        /// <summary>当前状态。</summary>
        public LevelTransitionState State { get; internal set; } = LevelTransitionState.Queued;

        /// <summary>0~1 进度（阶段粗粒度）。</summary>
        public float Progress { get; internal set; } = 0.05f;

        /// <summary>失败原因（成功时为空）。</summary>
        public string Error { get; internal set; } = string.Empty;

        /// <summary>是否已成功完成。</summary>
        public bool Succeeded => State == LevelTransitionState.Completed;

        internal Task<SceneDocument>? IoTask;
        internal SceneDocument? Document;
        internal SceneDocumentGraph? Graph;
        internal Scene? Built;
        internal bool AlreadyMountedNoOp;
    }

    /// <summary>关卡槽状态。</summary>
    public enum LevelSlotState
    {
        /// <summary>未挂载任何关卡。</summary>
        Idle,
        /// <summary>正在卸载。</summary>
        Unmounting,
        /// <summary>正在装载关卡场景文件。</summary>
        Loading,
        /// <summary>正在装配并挂到外壳场景。</summary>
        Mounting,
        /// <summary>关卡已激活。</summary>
        Active,
        /// <summary>切换失败。</summary>
        Failed,
    }

    /// <summary>已挂载关卡信息。</summary>
    public sealed record MountedLevelInfo(string Id, bool Additive, Scene Scene);

    /// <summary>
    /// <b>关卡槽运行期驱动器</b>：外壳场景（GUI/HUD/Player 常驻）按需挂载关卡子场景。
    /// <para>
    /// ★ 与"子场景装配"的根本区别：<c>SubScenes</c> 是装配期全部实例化；本类只在请求时装载选中关卡。
    /// Replace 关卡：卸掉当前所有关卡再挂新；<b>Additive</b> 关卡：叠在已有关卡之上（教程/UI/特效层），
    /// 后挂的关卡在子场景链上更靠后（后绘制/后更新）。
    /// </para>
    /// </summary>
    public sealed class SceneDirector
    {
        private readonly EngineGame _game;
        private readonly Scene _slotScene;
        private readonly SceneComponentRegistry _registry;
        private readonly string _catalogDirectory;
        private readonly SceneDocument? _referenceParent;
        private readonly List<MountedLevelInfo> _mounted = new();

        /// <summary>构造驱动器。</summary>
        public SceneDirector(EngineGame game, Scene slotScene, LevelCatalogAsset catalog,
            string catalogDirectory, SceneComponentRegistry? registry = null,
            SceneDocument? referenceParent = null)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _slotScene = slotScene ?? throw new ArgumentNullException(nameof(slotScene));
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _catalogDirectory = catalogDirectory ?? string.Empty;
            _registry = registry ?? SceneComponentRegistry.Default;
            _referenceParent = referenceParent;
        }

        /// <summary>关卡目录。</summary>
        public LevelCatalogAsset Catalog { get; }

        /// <summary>已挂载关卡（按挂载顺序；叠加层在后面）。</summary>
        public IReadOnlyList<MountedLevelInfo> MountedLevels => _mounted;

        /// <summary>顶层关卡 Id（无关卡 = null）。</summary>
        public string? ActiveLevelId => _mounted.Count > 0 ? _mounted[^1].Id : null;

        /// <summary>顶层关卡场景（无关卡 = null）。</summary>
        public Scene? ActiveLevelScene => _mounted.Count > 0 ? _mounted[^1].Scene : null;

        /// <summary>当前状态。</summary>
        public LevelSlotState State { get; private set; } = LevelSlotState.Idle;

        /// <summary>最近一次失败原因。</summary>
        public string LastError { get; private set; } = string.Empty;

        /// <summary>即将装载某关。</summary>
        public event Action<string>? LevelWillLoad;

        /// <summary>关卡已挂载。</summary>
        public event Action<string, Scene>? LevelLoaded;

        /// <summary>关卡已卸载。</summary>
        public event Action<string>? LevelUnloaded;

        /// <summary>切换失败。</summary>
        public event Action<string, string>? TransitionFailed;

        private LevelTransitionHandle? _pending;

        /// <summary>当前未完成的异步切关（无则 null）。</summary>
        public LevelTransitionHandle? ActiveTransition => _pending;

        /// <summary>该关卡当前是否已挂载。</summary>
        public bool IsMounted(string levelId)
            => _mounted.Any(m => string.Equals(m.Id, levelId, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// 请求<b>异步</b>切关：立即返回句柄；读盘/反序列化在后台线程，模板展开/引用展开/场景装配在主线程，
        /// 需要宿主每帧调用 <see cref="Pump"/> 推进。失败或取消都保留当前关卡。
        /// </summary>
        public LevelTransitionHandle RequestLevelAsync(string levelId)
        {
            LastError = string.Empty;
            if (_pending != null) CancelPending();

            LevelDefinition? level = Catalog.Find(levelId);
            string? path = Catalog.ResolveScenePath(levelId, _catalogDirectory);
            var handle = new LevelTransitionHandle(levelId, path ?? level?.ScenePath ?? string.Empty,
                level?.Additive ?? false);
            if (level == null || path == null || !File.Exists(path))
            {
                handle.State = LevelTransitionState.Failed;
                handle.Error = level == null ? $"关卡目录里没有《{levelId}》" : $"关卡场景文件不存在：{path ?? level.ScenePath}";
                LastError = handle.Error;
                TransitionFailed?.Invoke(levelId, handle.Error);
                return handle;
            }
            if (handle.Additive && IsMounted(levelId))
            {
                // 叠加关卡已挂着：幂等，直接完成（不重复挂）
                handle.AlreadyMountedNoOp = true;
                handle.State = LevelTransitionState.Completed;
                handle.Progress = 1f;
                return handle;
            }

            _pending = handle;
            State = LevelSlotState.Loading;
            LevelWillLoad?.Invoke(levelId);
            return handle;
        }

        /// <summary>取消未完成的异步切关（保留当前关卡）。</summary>
        public void CancelPending()
        {
            LevelTransitionHandle? pending = _pending;
            if (pending == null) return;
            _pending = null;
            if (pending.State is LevelTransitionState.Queued or LevelTransitionState.Loading
                or LevelTransitionState.Mounting)
            {
                pending.State = LevelTransitionState.Cancelled;
                pending.Progress = 0f;
                State = _mounted.Count > 0 ? LevelSlotState.Active : LevelSlotState.Idle;
            }
        }

        /// <summary>
        /// 推进异步切关（宿主每帧一次）：后台读盘 → 主线程装载（模板/引用展开）→ 主线程装配 + 挂载。
        /// </summary>
        public void Pump()
        {
            LevelTransitionHandle? pending = _pending;
            if (pending == null) return;

            switch (pending.State)
            {
                case LevelTransitionState.Queued:
                    pending.IoTask = Task.Run(() =>
                    {
                        string text = File.ReadAllText(pending.Path);
                        return SceneAssetSerializer.Deserialize(text);
                    });
                    pending.State = LevelTransitionState.Loading;
                    pending.Progress = 0.15f;
                    break;

                case LevelTransitionState.Loading:
                    if (pending.IoTask is { IsCompleted: false }) return;
                    if (pending.IoTask == null || pending.IoTask.IsFaulted)
                    {
                        FailPending(pending, "读取关卡文档失败：" +
                            (pending.IoTask?.Exception?.GetBaseException().Message ?? "未知错误"));
                        return;
                    }
                    pending.Document = pending.IoTask.Result;
                    pending.Progress = 0.45f;
                    try
                    {
                        pending.Graph = new SceneDocumentGraphLoader().Load(pending.Document!, pending.Path, _referenceParent);
                        pending.Progress = 0.65f;
                        pending.State = LevelTransitionState.Mounting;
                    }
                    catch (Exception ex)
                    {
                        FailPending(pending, "关卡装配失败（已保留当前关卡）：" + ex.Message);
                    }
                    break;

                case LevelTransitionState.Mounting:
                    try
                    {
                        Scene built = BuildScene(pending.Graph!);
                        CommitMount(pending.LevelId, pending.Additive, built);
                        pending.State = LevelTransitionState.Completed;
                        pending.Progress = 1f;
                        _pending = null;
                    }
                    catch (Exception ex)
                    {
                        FailPending(pending, "关卡挂载失败（已保留当前关卡）：" + ex.Message);
                    }
                    break;
            }
        }

        /// <summary>同步挂载关卡（Replace：卸掉所有旧关；Additive：叠加）。返回是否成功。</summary>
        public bool RequestLevel(string levelId)
        {
            LastError = string.Empty;
            LevelDefinition? level = Catalog.Find(levelId);
            if (level == null) return Fail(levelId, $"关卡目录里没有《{levelId}》");
            string? path = Catalog.ResolveScenePath(levelId, _catalogDirectory);
            if (path == null || !File.Exists(path))
                return Fail(levelId, $"关卡场景文件不存在：{path ?? level.ScenePath}");
            if (level.Additive && IsMounted(levelId))
            {
                return true;   // 叠加关卡幂等
            }

            LevelWillLoad?.Invoke(levelId);
            Scene built;
            try
            {
                State = LevelSlotState.Loading;
                SceneDocumentGraph graph = new SceneDocumentGraphLoader().LoadFromFile(path, _referenceParent);
                State = LevelSlotState.Mounting;
                built = BuildScene(graph);
            }
            catch (Exception ex)
            {
                State = _mounted.Count > 0 ? LevelSlotState.Active : LevelSlotState.Failed;
                LastError = "装载关卡失败（已保留当前关卡）：" + ex.Message;
                TransitionFailed?.Invoke(levelId, LastError);
                return false;
            }

            CommitMount(level.Id, level.Additive, built);
            State = LevelSlotState.Active;
            return true;
        }

        /// <summary>卸载指定关卡（叠加层常用；基础关也可单独卸）。</summary>
        public bool UnmountLevel(string levelId)
        {
            int index = _mounted.FindIndex(m => string.Equals(m.Id, levelId, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return false;
            MountedLevelInfo info = _mounted[index];
            _mounted.RemoveAt(index);
            try { _slotScene.RemoveSubScene(info.Scene, UnloadPolicy.DestroyImmediately); }
            catch (Exception ex) { LastError = "卸载关卡失败：" + ex.Message; }
            State = _mounted.Count > 0 ? LevelSlotState.Active : LevelSlotState.Idle;
            LevelUnloaded?.Invoke(info.Id);
            return true;
        }

        /// <summary>卸载全部关卡（后挂的先卸）。</summary>
        public bool Unload()
        {
            if (_mounted.Count == 0) { State = LevelSlotState.Idle; return true; }
            State = LevelSlotState.Unmounting;
            for (int i = _mounted.Count - 1; i >= 0; i--)
            {
                MountedLevelInfo info = _mounted[i];
                try { _slotScene.RemoveSubScene(info.Scene, UnloadPolicy.DestroyImmediately); }
                catch (Exception ex) { LastError = "卸载关卡失败：" + ex.Message; }
                LevelUnloaded?.Invoke(info.Id);
            }
            _mounted.Clear();
            State = LevelSlotState.Idle;
            return true;
        }

        private Scene BuildScene(SceneDocumentGraph graph)
        {
            var assembler = new SceneGraphAssembler(_registry, node => new SceneAssetScene(
                _game, node.Document, _registry, declaresMainCamera: false, isRootScene: false));
            return assembler.Build(_game, graph).Root;
        }

        private void CommitMount(string levelId, bool additive, Scene built)
        {
            var unloadedIds = new List<string>();
            if (!additive)
            {
                // Replace：新关已装配成功，才卸旧关（失败不会走到这里）
                for (int i = _mounted.Count - 1; i >= 0; i--)
                {
                    MountedLevelInfo info = _mounted[i];
                    try { _slotScene.RemoveSubScene(info.Scene, UnloadPolicy.DestroyImmediately); }
                    catch (Exception ex) { LastError = "卸载关卡失败：" + ex.Message; }
                    unloadedIds.Add(info.Id);
                }
                _mounted.Clear();
            }

            _slotScene.AddSubScene(built);   // 外壳已运行 ⇒ 立即初始化/加载
            _mounted.Add(new MountedLevelInfo(levelId, additive, built));
            State = LevelSlotState.Active;
            foreach (string id in unloadedIds) LevelUnloaded?.Invoke(id);
            LevelLoaded?.Invoke(levelId, built);
        }

        private void FailPending(LevelTransitionHandle pending, string error)
        {
            pending.State = LevelTransitionState.Failed;
            pending.Error = error;
            pending.Progress = 0f;
            _pending = null;
            State = _mounted.Count > 0 ? LevelSlotState.Active : LevelSlotState.Failed;
            LastError = error;
            TransitionFailed?.Invoke(pending.LevelId, error);
        }

        private bool Fail(string levelId, string error)
        {
            State = LevelSlotState.Failed;
            LastError = error;
            TransitionFailed?.Invoke(levelId, error);
            return false;
        }
    }
}
