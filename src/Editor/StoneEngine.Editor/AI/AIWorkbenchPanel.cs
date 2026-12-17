using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ImGuiNET;
using Microsoft.Xna.Framework;
using StoneEngine.AI;
using StoneEngine.AI.Navigation;
using StoneEngine.AI.Steering;
using StoneEngine.Core;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.UI;
using StoneEngine.Editor.UI.Graph;
using StoneEngine.Nodes;
using NumVec2 = System.Numerics.Vector2;
using NumVec4 = System.Numerics.Vector4;

namespace StoneEngine.Editor.AI
{
    // 别名必须放 namespace 声明内：外层 StoneEngine.ImGui 命名空间会遮蔽 ImGuiNET.ImGui 类型。
    using ImGui = ImGuiNET.ImGui;

    /// <summary>
    /// <b>AI 工作台</b>：一个浮窗内提供三个页签 —— 导航网格（含 A* 测试）、追击预览、状态机编辑与参数测试。
    /// <para>
    /// 数据源与契约：<c>.ainav</c>（<see cref="NavGridAssetIO"/>）与 <c>.aifsm</c>（<see cref="AIStateMachineAssetIO"/>）资产；
    /// 追击预览使用真实的 <see cref="ChaseAgent"/>，寻路使用真实的 <see cref="AStarPathfinder"/>，状态机预览使用真实的
    /// <see cref="AIStateMachineInstance"/>。面板不持有任何平行实现 —— 所见即运行时行为。
    /// </para>
    /// <para>
    /// 公开 API（自检/菜单/资产打开依赖）：<see cref="IsOpen"/>、<see cref="ActiveTab"/>、<see cref="CurrentNavGrid"/>、
    /// <see cref="CurrentStateMachine"/>、<see cref="StateMachinePreview"/>、<see cref="LastPath"/>、<see cref="Open"/>、
    /// <see cref="OpenNavGrid"/>、<see cref="OpenStateMachine"/>、<see cref="NewNavGridAsset"/>、<see cref="NewStateMachineAsset"/>、
    /// <see cref="SaveActiveAsset"/>、<see cref="RunPathTest"/>、<see cref="StepChasePreview"/>、<see cref="ResetChasePreview"/>、
    /// <see cref="StepStateMachinePreview"/>、<see cref="ResetStateMachinePreview"/>、<see cref="ChasePreviewAgent"/>、<see cref="ChasePreviewTarget"/>。
    /// </para>
    /// <para>
    /// 健壮性约定：无工程 / 无资产 / 资产缺失 / 坏 JSON 一律不抛异常（面板内显示提示并保留可恢复状态）；
    /// 所有 ImGui <c>Begin*</c>/<c>End*</c> 严格配对（异常安全），保证真实帧绘制不会触发 cimgui 断言。
    /// </para>
    /// </summary>
    public sealed partial class AIWorkbenchPanel
    {
        /// <summary>页签索引：导航网格。</summary>
        private const int TabNav = 0;
        /// <summary>页签索引：追击预览。</summary>
        private const int TabChase = 1;
        /// <summary>页签索引：状态机。</summary>
        private const int TabFsm = 2;
        /// <summary>窗口标题（<c>###id</c> 固定窗口身份，标题文字仍为「AI 工作台」）。</summary>
        private const string WindowTitle = "AI 工作台###ai_workbench";

        private readonly EditorApp _app;

        /// <summary>面板是否打开（窗口 X / 菜单关闭后为 false；数据保留以便再次打开）。</summary>
        private bool _open;
        /// <summary>当前活动页签（0/1/2）。</summary>
        private int _activeTab = TabNav;
        /// <summary>待编程选中的页签（-1 = 无）；在页签栏用 <c>ImGuiTabItemFlags.SetSelected</c> 生效。</summary>
        private int _selectTabRequest = -1;
        /// <summary>真实 UI 帧绘制计数（自检冒烟断言用）。</summary>
        private int _drawFrameCount;
        /// <summary>本会话中已真实绘制过的页签位掩码（bit0=导航 bit1=追击 bit2=状态机）。</summary>
        private int _tabsDrawnMask;
        /// <summary>最近一次加载/保存失败的提示（自检冒烟诊断用；成功后清空）。</summary>
        private string? _lastError;

        // ==================== 导航网格状态 ====================

        /// <summary>当前导航网格资产绝对路径（未打开/未保存时为 null）。</summary>
        private string? _navUri;
        /// <summary>当前导航网格模型（null = 空态）。</summary>
        private NavGrid? _grid;
        /// <summary>网格/配置/端点是否有未保存改动。</summary>
        private bool _navDirty;
        /// <summary>导航页状态提示（加载/保存/生成/错误）。</summary>
        private string? _navMessage;
        private bool _navMessageOk;
        /// <summary>导航画布是否已真实绘制过（冒烟断言）。</summary>
        private bool _navCanvasDrawn;

        // ==================== A* 测试状态 ====================

        /// <summary>当前起点（世界坐标；可为阻挡格 —— A* 会吸附到最近可走格）。</summary>
        private Vector2 _navStart;
        private bool _navStartSet;
        /// <summary>当前终点（世界坐标）。</summary>
        private Vector2 _navGoal;
        private bool _navGoalSet;
        /// <summary>最近一次 A* 测试结果（<see cref="RunPathTest"/> 更新）。</summary>
        private NavPath? _lastPath;
        /// <summary>路径结果状态行（独立于 <see cref="_navMessage"/>）。</summary>
        private string? _pathMessage;
        private bool _pathMessageOk;
        /// <summary>A* 测试选项（允许部分路径 / 平滑 / 权重 / 预算）。</summary>
        private readonly PathfindingOptions _pathOptions = new() { AllowPartialPath = true, SmoothPath = true };
        /// <summary>导航页当前工具：0=绘制障碍 1=擦除 2=设起点 3=设终点。</summary>
        private int _navTool;

        // ==================== 追击预览状态 ====================

        /// <summary>追击预览使用的真实 <see cref="ChaseAgent"/>（惰性创建；重置/切换网格时重建）。</summary>
        private ChaseAgent? _chaseAgent;
        /// <summary>追击预览参数（面板编辑；直接作为 agent.Settings）。</summary>
        private readonly ChaseSettings _chaseSettings = new();
        /// <summary>追击预览目标点（可点击/拖动画布移动）。</summary>
        private Vector2 _chaseTarget;
        /// <summary>是否正在播放（按真实 ImGui 帧 delta 推进）。</summary>
        private bool _chasePlaying;
        /// <summary>最近一步决策快照（用于显示模式/视线/路径状态）。</summary>
        private ChaseStep? _chaseLastStep;
        /// <summary>追击画布是否已真实绘制过（冒烟断言）。</summary>
        private bool _chaseCanvasDrawn;

        // ==================== 状态机状态 ====================

        /// <summary>当前 .aifsm 资产绝对路径。</summary>
        private string? _fsmUri;
        /// <summary>当前编辑中的状态机模型（null = 空态）。</summary>
        private AIStateMachine? _machine;
        /// <summary>模型是否有未保存改动。</summary>
        private bool _fsmDirty;
        /// <summary>状态机页状态提示。</summary>
        private string? _fsmMessage;
        private bool _fsmMessageOk;
        /// <summary>测试用状态机实例（由当前编辑模型重建；懒重建：模型脏时在测试/重置/应用时重建）。</summary>
        private AIStateMachineInstance? _fsmPreview;
        /// <summary>模型自上次重建预览后是否被编辑过。</summary>
        private bool _fsmPreviewDirty;
        /// <summary>状态机预览是否自动推进（播放）。</summary>
        private bool _fsmPlaying;
        /// <summary>最近状态切换日志（旧 → 新，最多 12 条）。</summary>
        private readonly List<string> _fsmLog = new();
        /// <summary>模型校验结果缓存（编辑后重算）。</summary>
        private List<string> _fsmValidation = new();
        private bool _fsmValidationDirty = true;
        /// <summary>状态机编辑表是否已真实绘制过（冒烟断言）。</summary>
        private bool _fsmEditorDrawn;

        /// <summary>首用窗口布局是否已决定（见 Draw 中的说明）。</summary>
        private bool _firstUseLayoutDecided;
        /// <summary>首用布局是否采用「右侧窄栏（给图编辑器让出左侧）」。</summary>
        private bool _firstUseFsmLayout;

        /// <summary>创建 AI 工作台面板（由 <see cref="EditorUi"/> 持有；面板不自行订阅事件）。</summary>
        /// <param name="app">编辑器宿主。</param>
        internal AIWorkbenchPanel(EditorApp app)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
        }

        // ==================== 公开 API ====================

        /// <summary>面板当前是否打开。</summary>
        public bool IsOpen => _open;

        /// <summary>当前活动页签（0=导航网格，1=追击预览，2=状态机）。</summary>
        public int ActiveTab => _activeTab;

        /// <summary>当前导航网格资产绝对路径（未打开为 null）。</summary>
        public string? NavGridUri => _navUri;

        /// <summary>当前状态机资产绝对路径（未打开为 null）。</summary>
        public string? StateMachineUri => _fsmUri;

        /// <summary>当前导航网格模型（空态为 null）。</summary>
        public NavGrid? CurrentNavGrid => _grid;

        /// <summary>
        /// 当前状态机模型（空态为 null）。
        /// <para>若图编辑器有内容改动（按图内容签名判断，不含布局坐标），读取前会先同步「图 → 模型」；
        /// 直接改模型（脚本/自检）而图未改动时不会被覆盖。</para>
        /// </summary>
        public AIStateMachine? CurrentStateMachine
        {
            get
            {
                SyncModelFromGraphIfChanged();
                return _machine;
            }
        }

        /// <summary>状态机测试用实例（未加载模型时为 null；编辑模型后仍返回旧实例，测试/重置/应用时重建）。</summary>
        public AIStateMachineInstance? StateMachinePreview => _fsmPreview;

        /// <summary>最近一次 A* 测试结果（<see cref="RunPathTest"/> 更新；未测试/已清空为 null）。</summary>
        public NavPath? LastPath => _lastPath;

        /// <summary>追击预览使用的真实 <see cref="ChaseAgent"/> 实例（未初始化时为 null；首次进入追击页或调用 Step 时创建）。</summary>
        public ChaseAgent? ChasePreviewAgent => _chaseAgent;

        /// <summary>追击预览目标点（世界坐标；点击/拖动画布更新）。</summary>
        public Vector2 ChasePreviewTarget => _chaseTarget;

        /// <summary>关闭面板（窗口 X / 菜单关闭；暂停预览，保留已加载的资产与未保存改动以便再次打开）。</summary>
        public void Close()
        {
            _open = false;
            _chasePlaying = false;
            _fsmPlaying = false;
            // 同步清 ShowAIWorkbench 标记：否则 EditorUi.Draw 下一帧看到「标记为真但面板已关」会立刻自动重开
            //（公开 API Close() / 自检里调用的 Close() 都应该真关掉）。
            _app.Flags.ShowAIWorkbench = false;
            // 关闭工作台时清理嵌入图面板（图文档与未保存标记保留在面板内存，重开可继续/保存）
            _fsmGraphWanted = false;
            _fsmAutoWidenChecked = false;
            CloseStateMachineGraphPanel();
        }

        /// <summary>
        /// 标记工作台已打开：置 <c>_open</c> 并同步 <c>EditorApp.Flags.ShowAIWorkbench</c>（供 EditorUi.Draw 判定是否绘制；
        /// 与 <see cref="Close"/> 清标记配对，保证 Close() 后不会被自动重开，而编程 Open* 后仍会被绘制）。
        /// </summary>
        private void MarkWorkbenchOpen()
        {
            _open = true;
            _app.Flags.ShowAIWorkbench = true;
            // 重新打开工作台：下次进入状态机页时允许再做一次「浮动窄窗自动加宽」
            _fsmAutoWidenChecked = false;
        }

        /// <summary>
        /// 打开工作台并可选地加载指定资产、切到指定页签。
        /// <para>
        /// <paramref name="uri"/> 非空：按扩展名自动选页签（<c>.ainav</c> → 0，<c>.aifsm</c> → 2），除非显式给了 <paramref name="tab"/>；
        /// 加载失败不抛异常（面板显示错误，保留原资产）。
        /// </para>
        /// <para>
        /// <paramref name="uri"/> 为空：若 <paramref name="tab"/> 指定则切到该页并确保该页已加载资产；
        /// 否则优先保持当前已加载的资产；当前页没有资产时自动取 Catalog 首个 <c>.ainav</c>（导航/追击页）或 <c>.aifsm</c>（状态机页）；
        /// 仍未找到则退到另一类资产；都没有则显示空态 + 新建按钮（不崩溃）。
        /// </para>
        /// </summary>
        /// <param name="uri">资产绝对路径（<c>.ainav</c>/<c>.aifsm</c>），可为 null。</param>
        /// <param name="tab">目标页签 0/1/2，可为 null（自动）。</param>
        public void Open(string? uri = null, int? tab = null)
        {
            MarkWorkbenchOpen();
            // 取证/QA 钩子：STONE_AI_OPEN_TAB=0|1|2 时，未显式指定 uri/tab 的打开（菜单 / --panel=ai）默认切到该页签。
            // 只影响「未指定」的调用；显式 Open(uri, tab) / OpenNavGrid / OpenStateMachine 不受影响。
            if (tab == null && string.IsNullOrEmpty(uri)
                && int.TryParse(Environment.GetEnvironmentVariable("STONE_AI_OPEN_TAB"), out int envTab))
            {
                tab = Math.Clamp(envTab, 0, 2);
            }
            if (!string.IsNullOrEmpty(uri))
            {
                string ext = Path.GetExtension(uri).ToLowerInvariant();
                if (ext == ".aifsm")
                {
                    int target = tab.HasValue ? Math.Clamp(tab.Value, 0, 2) : TabFsm;
                    _activeTab = target;
                    _selectTabRequest = target;
                    LoadStateMachineAsset(uri);
                }
                else if (ext == ".ainav")
                {
                    int target = tab.HasValue ? Math.Clamp(tab.Value, 0, 2) : TabNav;
                    _activeTab = target;
                    _selectTabRequest = target;
                    LoadNavGridAsset(uri);
                }
                else
                {
                    int target = tab.HasValue ? Math.Clamp(tab.Value, 0, 2) : TabNav;
                    _activeTab = target;
                    _selectTabRequest = target;
                    if (target == TabFsm) SetFsmMessage($"不是 .aifsm 资产：{Path.GetFileName(uri)}", false);
                    else SetNavMessage($"不是 .ainav 资产：{Path.GetFileName(uri)}", false);
                }
                return;
            }
            if (tab.HasValue)
            {
                int target = Math.Clamp(tab.Value, 0, 2);
                _activeTab = target;
                _selectTabRequest = target;
                EnsureAssetForTab(target);
                OnTabActivated(target);
                return;
            }
            // 未指定 uri/tab：优先保持当前；当前页没有资产时自动找 Catalog 首个；再退到另一类资产。
            if (HasAssetForTab(_activeTab))
            {
                _selectTabRequest = _activeTab;
                OnTabActivated(_activeTab);
                return;
            }
            if (EnsureAssetForTab(_activeTab))
            {
                _selectTabRequest = _activeTab;
                OnTabActivated(_activeTab);
                return;
            }
            int fallback = _activeTab == TabFsm ? TabNav : TabFsm;
            if (EnsureAssetForTab(fallback))
            {
                _activeTab = fallback;
                _selectTabRequest = fallback;
                OnTabActivated(fallback);
                return;
            }
            OnTabActivated(_activeTab);
        }

        /// <summary>打开指定 <c>.ainav</c> 资产并切到导航网格页签（加载失败不抛异常）。</summary>
        /// <param name="uri">.ainav 绝对路径。</param>
        public void OpenNavGrid(string uri)
        {
            MarkWorkbenchOpen();
            _activeTab = TabNav;
            _selectTabRequest = TabNav;
            LoadNavGridAsset(uri);
        }

        /// <summary>打开指定 <c>.aifsm</c> 资产并切到状态机页签（加载失败不抛异常）。</summary>
        /// <param name="uri">.aifsm 绝对路径。</param>
        public void OpenStateMachine(string uri)
        {
            MarkWorkbenchOpen();
            _activeTab = TabFsm;
            _selectTabRequest = TabFsm;
            LoadStateMachineAsset(uri);
            _fsmGraphWanted = _machine != null;
        }

        /// <summary>
        /// 在 <c>Project.ContentDir/ai/</c> 下自动命名（<c>NavGrid1.ainav</c>、<c>NavGrid2.ainav</c>…）创建一个空导航网格并打开。
        /// <para>写盘后执行 <c>RefreshCatalog</c> + <c>IResourceManager.Invalidate</c>；无工程时只给提示不抛异常。</para>
        /// </summary>
        public void NewNavGridAsset()
        {
            var project = _app.Project;
            if (project == null)
            {
                SetNavMessage("需要先创建或打开工程才能新建 AI 导航网格", false);
                DebugLog.Warn("[AI 工作台] 新建导航网格失败：未打开工程");
                return;
            }
            try
            {
                string uri = AllocateAssetPath("NavGrid", ".ainav");
                string assetName = AssetNameFromUri(uri);
                var grid = new NavGrid(20, 12, 32f, Vector2.Zero);
                Directory.CreateDirectory(Path.GetDirectoryName(uri)!);
                NavGridAssetIO.SaveToFile(uri, grid, assetName);
                _app.RefreshCatalog();
                _app.GetService<IResourceManager>()?.Invalidate(assetName);
                MarkWorkbenchOpen();
                _activeTab = TabNav;
                _selectTabRequest = TabNav;
                LoadNavGridAsset(uri);
                SetNavMessage($"已新建 {assetName}（20x12，全可走）", true);
            }
            catch (Exception ex)
            {
                SetNavMessage($"新建导航网格失败：{ex.GetType().Name}: {ex.Message}", false);
                DebugLog.Error("[AI 工作台] 新建导航网格失败", ex);
            }
        }

        /// <summary>
        /// 在 <c>Project.ContentDir/ai/</c> 下自动命名（<c>StateMachine1.aifsm</c>…）创建一个带最小示例（Idle/Chase）的 AI 状态机并打开。
        /// <para>写盘后执行 <c>RefreshCatalog</c> + <c>IResourceManager.Invalidate</c>；无工程时只给提示不抛异常。</para>
        /// </summary>
        public void NewStateMachineAsset()
        {
            var project = _app.Project;
            if (project == null)
            {
                SetFsmMessage("需要先创建或打开工程才能新建 AI 状态机", false);
                DebugLog.Warn("[AI 工作台] 新建状态机失败：未打开工程");
                return;
            }
            try
            {
                string uri = AllocateAssetPath("StateMachine", ".aifsm");
                string assetName = AssetNameFromUri(uri);
                AIStateMachine machine = CreateStarterStateMachine(assetName);
                Directory.CreateDirectory(Path.GetDirectoryName(uri)!);
                AIStateMachineAssetIO.SaveToFile(uri, machine, assetName);
                _app.RefreshCatalog();
                _app.GetService<IResourceManager>()?.Invalidate(assetName);
                MarkWorkbenchOpen();
                _activeTab = TabFsm;
                _selectTabRequest = TabFsm;
                LoadStateMachineAsset(uri);
                _fsmGraphWanted = true;
                SetFsmMessage($"已新建 {assetName}（Idle/Chase 示例，可在图编辑器中编辑、测试区测试切换）", true);
            }
            catch (Exception ex)
            {
                SetFsmMessage($"新建状态机失败：{ex.GetType().Name}: {ex.Message}", false);
                DebugLog.Error("[AI 工作台] 新建状态机失败", ex);
            }
        }

        /// <summary>
        /// 保存当前页签对应的资产（导航/追击页签 → 当前 <c>.ainav</c>；状态机页签 → 当前 <c>.aifsm</c>）。
        /// <para>成功后写回文件 + <c>RefreshCatalog</c> + <c>IResourceManager.Invalidate</c>；失败返回 false 并在面板显示原因。</para>
        /// </summary>
        /// <returns>保存成功返回 true；无资产 / 无工程 / 写盘失败返回 false。</returns>
        public bool SaveActiveAsset()
        {
            return _activeTab == TabFsm ? SaveStateMachine() : SaveNavGrid();
        }

        // ==================== 页签激活 / 资产自动选择 ====================

        /// <summary>该页签当前是否已经有加载好的资产。</summary>
        private bool HasAssetForTab(int tab) => tab == TabFsm ? _machine != null : _grid != null;

        /// <summary>确保某页签有资产可显示：已有则保持；没有则取 Catalog 首个对应扩展名资产加载。</summary>
        private bool EnsureAssetForTab(int tab)
        {
            if (tab == TabFsm)
            {
                if (_machine != null) return true;
                string? uri = FindFirstAiAssetUri(".aifsm");
                if (uri == null) return false;
                LoadStateMachineAsset(uri);
                return _machine != null;
            }
            if (_grid != null) return true;
            string? navUri = FindFirstAiAssetUri(".ainav");
            if (navUri == null) return false;
            LoadNavGridAsset(navUri);
            return _grid != null;
        }

        /// <summary>页签被激活（用户点击或编程切页）时的惰性初始化：加载缺失资产 / 初始化预览实例。</summary>
        private void OnTabActivated(int tab)
        {
            if (tab == TabNav || tab == TabChase)
            {
                // 切走状态机页：重置「浮动窄窗自动加宽」一次性标记（切回时若仍窄会再加宽一次）
                _fsmAutoWidenChecked = false;
                if (_grid == null) EnsureAssetForTab(tab);
                if (tab == TabChase) EnsureChasePreview();
            }
            else
            {
                if (_machine == null) EnsureAssetForTab(TabFsm);
                // 进入状态机页：自动打开图窗口；图内容有改动先同步回模型再（按需）重建预览
                _fsmGraphWanted = true;
                SyncModelFromGraphIfChanged();
                EnsureStateMachinePreview();
            }
        }

        /// <summary>Catalog 中该扩展名的首个资产（按目录顺序，即资产名序）；目录里没有时刷新一次目录再试（容忍刚写入的资产）。</summary>
        private string? FindFirstAiAssetUri(string extension)
        {
            string? uri = FindAiAssetUriInCatalog(extension);
            if (uri != null || _app.Project == null) return uri;
            _app.RefreshCatalog();
            return FindAiAssetUriInCatalog(extension);
        }

        /// <summary>在已加载的资产目录里找首个指定扩展名资产。</summary>
        private string? FindAiAssetUriInCatalog(string extension)
        {
            foreach (AssetCatalog.AssetEntry asset in _app.Catalog.Assets)
            {
                if (string.Equals(asset.Extension, extension, StringComparison.OrdinalIgnoreCase))
                    return asset.Uri;
            }
            return null;
        }

        /// <summary>Catalog 中指定扩展名的全部资产（用于页签内的资产下拉；按资产名序）。</summary>
        private List<AssetCatalog.AssetEntry> GetAiAssets(string extension)
        {
            var list = new List<AssetCatalog.AssetEntry>();
            foreach (AssetCatalog.AssetEntry asset in _app.Catalog.Assets)
            {
                if (string.Equals(asset.Extension, extension, StringComparison.OrdinalIgnoreCase))
                    list.Add(asset);
            }
            return list;
        }

        /// <summary>页签内的资产下拉：选中别的资产即回调（当前资产不在目录中时追加一项占位，选中不触发）。</summary>
        private void DrawAssetSelector(string id, string extension, string? currentUri, Action<string> onPick)
        {
            List<AssetCatalog.AssetEntry> assets = GetAiAssets(extension);
            if (assets.Count == 0)
            {
                ImGui.TextDisabled($"（目录无 {extension} 资产）");
                return;
            }
            bool currentListed = false;
            for (int i = 0; i < assets.Count; i++)
            {
                if (string.Equals(assets[i].Uri, currentUri, StringComparison.OrdinalIgnoreCase)) { currentListed = true; break; }
            }
            int count = assets.Count + (currentListed || string.IsNullOrEmpty(currentUri) ? 0 : 1);
            var labels = new string[count];
            int cur = -1;
            for (int i = 0; i < assets.Count; i++)
            {
                labels[i] = assets[i].DisplayName;
                if (string.Equals(assets[i].Uri, currentUri, StringComparison.OrdinalIgnoreCase)) cur = i;
            }
            if (!currentListed && !string.IsNullOrEmpty(currentUri))
            {
                labels[count - 1] = $"（当前）{Path.GetFileName(currentUri)}";
                cur = count - 1;
            }
            if (cur < 0) cur = 0;
            ImGui.SetNextItemWidth(220f);
            if (ImGui.Combo(id, ref cur, labels, labels.Length))
            {
                if (cur >= 0 && cur < assets.Count && !string.Equals(assets[cur].Uri, currentUri, StringComparison.OrdinalIgnoreCase))
                    onPick(assets[cur].Uri);
            }
        }

        // ==================== 绘制入口 ====================

        /// <summary>每帧在 ImGui 帧内调用（由 <see cref="EditorUi.Draw"/> 在 <c>ShowAIWorkbench</c> 为真时调用）。</summary>
        public void Draw()
        {
            if (!_open) return;
            if (_app.ImGui == null) return;
            _drawFrameCount++;
            var vp = ImGui.GetMainViewport();
            // 默认靠右、留出左侧视口（截图/编辑时能同时看到场景里的 Enemy/Player）；仍可自由拖动/缩放。
            // 首次打开时 ImGui 页签栏会在第一帧自动选中 tab 0（随后才按 _selectTabRequest 选中目标页），
            // 因此首用尺寸只在第一次 Draw 决定一次（按请求/当前页签），之后保持一致。
            // ★ T18：状态机页改为「内嵌图（上）+ 精简状态区（下）」后不再需要给独立图窗口让位：
            //   FSM 首开统一用宽栏（900~1120 × 620~760）；导航/追击页沿用 760~1000 × 500~680；
            //   两者都只走 FirstUseEver —— 尊重用户已有 dock / imgui.ini 布局（用户把工作台 dock 成
            //   「视口 | AI 工作台」时直接在该页签内生效，不再强制浮动/改尺寸）。
            if (!_firstUseLayoutDecided)
            {
                _firstUseLayoutDecided = true;
                _firstUseFsmLayout = _activeTab == TabFsm || _selectTabRequest == TabFsm;
            }
            bool fsmFirstUse = _firstUseFsmLayout;
            float width = fsmFirstUse
                ? Math.Clamp(vp.WorkSize.X - 380f, 900f, 1120f)
                : Math.Clamp(vp.WorkSize.X - 480f, 760f, 1000f);
            float height = fsmFirstUse
                ? Math.Clamp(vp.WorkSize.Y - 140f, 620f, 760f)
                : Math.Clamp(vp.WorkSize.Y - 170f, 500f, 680f);
            float posX = vp.WorkPos.X + MathF.Max(24f, vp.WorkSize.X - width - 24f);
            float posY = vp.WorkPos.Y + 52f;
            ImGui.SetNextWindowPos(new NumVec2(posX, posY), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSize(new NumVec2(width, height), ImGuiCond.FirstUseEver);
            bool open = true;
            if (!ImGui.Begin(WindowTitle, ref open, ImGuiWindowFlags.None))
            {
                ImGui.End();
                if (!open) Close();
                return;
            }
            try
            {
                DrawHeader();
                ImGui.Separator();
                DrawTabBar();
            }
            finally
            {
                ImGui.End();
                if (!open) Close();
            }
            // ★ T18：不再有独立图窗口 —— 节点图由状态机页内嵌绘制（见 DrawFsmTab 的 DrawEmbedded）；
            //   切到导航/追击页时图随页签隐藏（面板/图文档保留），切回状态机页自动恢复绘制。
        }

        /// <summary>标题行：面板名 + 两端当前资产摘要。</summary>
        private void DrawHeader()
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(new NumVec4(0.52f, 0.78f, 1f, 1f), "AI 工作台");
            ImGui.SameLine();
            ImGui.TextDisabled("|");
            ImGui.SameLine();
            string navInfo = _grid != null ? $"导航网格：{AssetDisplayName(_navUri)}({_grid.Width}x{_grid.Height})" : "导航网格：未打开";
            string fsmInfo = _machine != null ? $"状态机：{AssetDisplayName(_fsmUri)}({_machine.States.Count} 状态)" : "状态机：未打开";
            ImGui.TextDisabled($"{navInfo}    {fsmInfo}");
        }

        /// <summary>三页签栏（编程选页通过 <c>ImGuiTabItemFlags.SetSelected</c>；<c>BeginTabItem</c>/<c>EndTabItem</c> 严格配对）。</summary>
        private void DrawTabBar()
        {
            if (ImGui.BeginTabBar("##ai_tabs", ImGuiTabBarFlags.None))
            {
                DrawTabItem(TabNav, "导航网格##ai_tab_nav");
                DrawTabItem(TabChase, "追击预览##ai_tab_chase");
                DrawTabItem(TabFsm, "状态机##ai_tab_fsm");
                ImGui.EndTabBar();
            }
            _selectTabRequest = -1;
        }

        /// <summary>单个页签：命中编程选页请求时加 <c>SetSelected</c>；首次激活时惰性加载资产并绘制正文。</summary>
        private void DrawTabItem(int index, string label)
        {
            bool tabOpen = true;
            ImGuiTabItemFlags flags = _selectTabRequest == index ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
            if (!ImGui.BeginTabItem(label, ref tabOpen, flags)) return;
            try
            {
                if (_activeTab != index)
                {
                    _activeTab = index;
                    OnTabActivated(index);
                }
                _tabsDrawnMask |= 1 << index;
                switch (index)
                {
                    case TabNav: DrawNavTab(); break;
                    case TabChase: DrawChaseTab(); break;
                    default: DrawFsmTab(); break;
                }
            }
            finally
            {
                ImGui.EndTabItem();
            }
        }

        // ==================== 资产加载 ====================

        /// <summary>加载 <c>.ainav</c>：读字节 → <see cref="NavGridAssetIO.TryLoadFromBytes"/>；失败不抛异常、保留原资产。</summary>
        private void LoadNavGridAsset(string uri)
        {
            if (string.IsNullOrEmpty(uri)) return;
            var warnings = new List<string>();
            NavGrid? grid;
            try
            {
                byte[] bytes = File.ReadAllBytes(uri);
                grid = NavGridAssetIO.TryLoadFromBytes(bytes, AssetNameFromUri(uri), warnings);
            }
            catch (Exception ex)
            {
                SetNavMessage($"加载失败：{Path.GetFileName(uri)}（{ex.GetType().Name}: {ex.Message}）", false);
                DebugLog.Warn($"[AI 工作台] 加载导航网格失败：{uri}（{ex.Message}）");
                return;
            }
            foreach (string warning in warnings) DebugLog.Warn($"[AI 工作台] {warning}");
            if (grid == null)
            {
                SetNavMessage($"加载失败：{Path.GetFileName(uri)} 不是有效的 .ainav 资产（详见控制台）", false);
                return;
            }
            _grid = grid;
            _navUri = uri;
            _navDirty = false;
            _navTool = 0;
            _lastPath = null;
            _pathMessage = null;
            _navStartSet = false;
            _navGoalSet = false;
            _chaseAgent = null;
            _chaseLastStep = null;
            _chasePlaying = false;
            _lastError = null;
            EnsureNavEndpoints();
            SetNavMessage(warnings.Count > 0
                ? $"已加载 {AssetNameFromUri(uri)}（{warnings.Count} 条警告，详见控制台）"
                : $"已加载 {AssetNameFromUri(uri)}（{grid.Width}x{grid.Height}，可走 {grid.WalkableCount} / 阻挡 {grid.BlockedCount}）", true);
            _lastError = null;
        }

        /// <summary>加载 <c>.aifsm</c>：读字节 → <see cref="AIStateMachineAssetIO.TryLoadFromBytes"/>；失败不抛异常、保留原资产。</summary>
        private void LoadStateMachineAsset(string uri)
        {
            if (string.IsNullOrEmpty(uri)) return;
            var warnings = new List<string>();
            AIStateMachine? machine;
            try
            {
                byte[] bytes = File.ReadAllBytes(uri);
                machine = AIStateMachineAssetIO.TryLoadFromBytes(bytes, AssetNameFromUri(uri), warnings);
            }
            catch (Exception ex)
            {
                SetFsmMessage($"加载失败：{Path.GetFileName(uri)}（{ex.GetType().Name}: {ex.Message}）", false);
                DebugLog.Warn($"[AI 工作台] 加载状态机失败：{uri}（{ex.Message}）");
                return;
            }
            foreach (string warning in warnings) DebugLog.Warn($"[AI 工作台] {warning}");
            if (machine == null)
            {
                SetFsmMessage($"加载失败：{Path.GetFileName(uri)} 不是有效的 .aifsm 资产（详见控制台）", false);
                return;
            }
            _machine = machine;
            _fsmUri = uri;
            _fsmDirty = false;
            _fsmPlaying = false;
            _fsmValidationDirty = true;
            _lastError = null;
            // 切换资产：关闭旧图窗口并按新模型重建图文档（FSM 页绘制时自动重开）
            RebuildStateMachineGraphFromMachine();
            _fsmGraphWanted = true;
            RebuildStateMachinePreview();
            SetFsmMessage(warnings.Count > 0
                ? $"已加载 {AssetNameFromUri(uri)}（{warnings.Count} 条警告，详见控制台）"
                : $"已加载 {AssetNameFromUri(uri)}（{machine.States.Count} 状态 / {machine.Transitions.Count} 过渡 / {machine.Parameters.Count} 参数）", true);
            _lastError = null;
        }

        // ==================== 状态机预览（重建 / 步进 / 日志） ====================

        /// <summary>确保预览实例与当前模型一致：模型被编辑过（<see cref="_fsmPreviewDirty"/>）或实例为空时重建；否则保留（运行态参数不被清掉）。</summary>
        private void EnsureStateMachinePreview()
        {
            if (_machine == null)
            {
                _fsmPreview = null;
                return;
            }
            if (_fsmPreview == null || _fsmPreviewDirty || !ReferenceEquals(_fsmPreview.Machine, _machine))
                RebuildStateMachinePreview();
        }

        /// <summary>用当前编辑中的模型重建预览实例：写参数默认值、进入合法初始状态、清空切换日志并订阅 <c>StateChanged</c>。</summary>
        private void RebuildStateMachinePreview()
        {
            _fsmPreview = null;
            _fsmLog.Clear();
            _fsmPreviewDirty = false;
            if (_machine == null) return;
            var instance = new AIStateMachineInstance(_machine);
            instance.StateChanged += OnPreviewStateChanged;
            _fsmPreview = instance;
            _fsmLog.Add($"重置：初始状态 {StateLabel(instance.CurrentState)}");
        }

        /// <summary>预览状态切换回调：记录「时间 + 旧状态 -&gt; 新状态」到日志（最多保留 12 条）。</summary>
        private void OnPreviewStateChanged(string from, string to)
        {
            if (_fsmPreview == null) return;
            _fsmLog.Add($"{_fsmPreview.TotalTime:0.00}s  {StateLabel(from)} -> {StateLabel(to)}");
            while (_fsmLog.Count > 12) _fsmLog.RemoveAt(0);
        }

        /// <summary>状态名显示（空串显示为「（无）」）。</summary>
        private static string StateLabel(string? state) => string.IsNullOrEmpty(state) ? "（无）" : state;

        /// <summary>
        /// 确定性推进状态机预览：累计推进 <paramref name="seconds"/>（按 1/60 秒分步 <see cref="AIStateMachineInstance.Tick"/>，至少调用一次 Tick），返回后状态已更新。
        /// <para>若模型编辑后尚未重建，会先按当前模型重建预览（会重置参数为默认值并清空日志）。</para>
        /// </summary>
        /// <param name="seconds">推进时长（秒）；&lt;= 0 时只调用一次 <c>Tick(0)</c>。</param>
        public void StepStateMachinePreview(float seconds)
        {
            // 图内容有改动时先同步回模型（仅内容变化才标脏预览；图未变不重建，保留运行期参数）
            SyncModelFromGraphIfChanged();
            EnsureStateMachinePreview();
            AIStateMachineInstance? instance = _fsmPreview;
            if (instance == null) return;
            if (seconds <= 0f || float.IsNaN(seconds))
            {
                instance.Tick(0f);
                return;
            }
            float remaining = seconds;
            int guard = 0;
            const float maxStep = 1f / 60f;
            while (remaining > 1e-6f && guard++ < 200000)
            {
                float dt = MathF.Min(remaining, maxStep);
                instance.Tick(dt);
                remaining -= dt;
            }
        }

        /// <summary>重置状态机预览：按当前编辑模型重建实例（回初始状态、参数回默认值、清空切换日志）并停止自动播放。</summary>
        public void ResetStateMachinePreview()
        {
            _fsmPlaying = false;
            SyncModelFromGraphIfChanged();
            _fsmPreviewDirty = true;
            RebuildStateMachinePreview();
        }

        // ==================== 资产路径 / 命名 / 默认模型辅助 ====================

        /// <summary>uri → 资产名（Content 相对路径去扩展名；非 Content 内则用文件名）。</summary>
        private string AssetNameFromUri(string uri)
        {
            var project = _app.Project;
            if (project != null)
            {
                string rel = Path.GetRelativePath(project.ContentDir, uri);
                if (!rel.StartsWith("..", StringComparison.Ordinal))
                    return Path.ChangeExtension(rel, null)!.Replace('\\', '/');
            }
            return Path.GetFileNameWithoutExtension(uri);
        }

        /// <summary>当前资产的显示名（无 uri 时返回占位）。</summary>
        private static string AssetDisplayName(string? uri)
            => string.IsNullOrEmpty(uri) ? "（未命名）" : Path.GetFileName(uri);

        /// <summary>在 <c>Content/ai/</c> 下分配一个尚不存在的自动命名路径（<c>NavGrid1.ainav</c>…）。</summary>
        private string AllocateAssetPath(string prefix, string extension)
        {
            var project = _app.Project ?? throw new InvalidOperationException("未打开工程");
            string dir = Path.Combine(project.ContentDir, "ai");
            Directory.CreateDirectory(dir);
            for (int i = 1; i < 10000; i++)
            {
                string path = Path.Combine(dir, $"{prefix}{i}{extension}");
                if (!File.Exists(path)) return path;
            }
            return Path.Combine(dir, $"{prefix}_{DateTime.UtcNow.Ticks}{extension}");
        }

        /// <summary>新建状态机的起步模板：Idle/Chase 两状态 + targetVisible/targetDistance 两参数 + 两条 Bool 过渡（开箱可测状态切换）。</summary>
        private static AIStateMachine CreateStarterStateMachine(string name)
        {
            var machine = new AIStateMachine { Name = name, InitialState = "Idle" };
            machine.Parameters.Add(new AIParameterDefinition("targetVisible", AIParameterType.Bool, "false"));
            machine.Parameters.Add(new AIParameterDefinition("targetDistance", AIParameterType.Float, "0"));
            machine.States.Add(new AIStateDefinition("Idle", "idle"));
            machine.States.Add(new AIStateDefinition("Chase", "chase"));
            var toChase = new AIStateTransitionDefinition("Idle", "Chase", AIConditionLogic.All, 0, 0f);
            toChase.Conditions.Add(new AICondition("targetVisible", AIConditionOperator.Equals, "true"));
            machine.Transitions.Add(toChase);
            var toIdle = new AIStateTransitionDefinition("Chase", "Idle", AIConditionLogic.All, 0, 0f);
            toIdle.Conditions.Add(new AICondition("targetVisible", AIConditionOperator.Equals, "false"));
            machine.Transitions.Add(toIdle);
            return machine;
        }

        /// <summary>设置导航页状态提示；失败时同步记录 <see cref="_lastError"/>（自检诊断）。</summary>
        private void SetNavMessage(string message, bool ok)
        {
            _navMessage = message;
            _navMessageOk = ok;
            if (!ok) _lastError = message;
        }

        /// <summary>设置状态机页状态提示；失败时同步记录 <see cref="_lastError"/>（自检诊断）。</summary>
        private void SetFsmMessage(string message, bool ok)
        {
            _fsmMessage = message;
            _fsmMessageOk = ok;
            if (!ok) _lastError = message;
        }

        // ==================== 自检 / 诊断钩子（EditorUi 冒烟用） ====================

        /// <summary>真实 UI 帧绘制计数（自检冒烟）。</summary>
        internal int DrawFrameCount => _drawFrameCount;
        /// <summary>已真实绘制过的页签位掩码（bit0=导航 bit1=追击 bit2=状态机）。</summary>
        internal int TabsDrawnMask => _tabsDrawnMask;
        /// <summary>导航画布是否真实绘制过。</summary>
        internal bool NavCanvasDrawn => _navCanvasDrawn;
        /// <summary>追击画布是否真实绘制过。</summary>
        internal bool ChaseCanvasDrawn => _chaseCanvasDrawn;
        /// <summary>状态机编辑区（图窗口已确保 + 测试区）是否已真实绘制过。</summary>
        internal bool FsmEditorDrawn => _fsmEditorDrawn;
        /// <summary>嵌入图真实绘制（已完成适配）的帧数（仅 FSM 页绘制时递增；切到导航/追击页不增）。</summary>
        internal int StateMachineGraphDrawnFrames => _fsmGraphDrawnFrames;
        /// <summary>嵌入图最近一次适配后的画布缩放（未绘制/未打开为 null）。</summary>
        internal float? StateMachineGraphFittedZoom => _fsmGraphPanel is { IsOpen: true } p ? p.SelfCheckFittedZoom : null;
        /// <summary>当前图文档的节点数（未构建图为 0）。</summary>
        internal int StateMachineGraphNodeCount => _fsmGraph?.Nodes.Count ?? 0;
        /// <summary>当前图文档的连线数（未构建图为 0）。</summary>
        internal int StateMachineGraphEdgeCount => _fsmGraph?.Edges.Count ?? 0;
        /// <summary>嵌入图是否真实绘制过（至少一帧完成适配）。</summary>
        internal bool StateMachineGraphDrawn => _fsmGraphDrawnFrames > 0;
        /// <summary>节点图是否以嵌入形式绘制在状态机页内（T18 起恒为 true；不再有独立浮窗）。</summary>
        internal bool StateMachineGraphEmbedded => true;
        /// <summary>精简状态区是否已真实绘制（自检诊断）。</summary>
        internal bool FsmCompactStatusDrawn => _fsmCompactStatusDrawn;
        /// <summary>状态机页内嵌图区域（屏幕坐标 x/y/w/h；FSM 页真实绘制时记录；未绘制为 null）。</summary>
        internal (float X, float Y, float Width, float Height)? FsmGraphRegion => _fsmGraphRegion;
        /// <summary>状态机页精简状态区（屏幕坐标 x/y/w/h；FSM 页真实绘制时记录；未绘制为 null）。</summary>
        internal (float X, float Y, float Width, float Height)? FsmStatusRegion => _fsmStatusRegion;
        /// <summary>内嵌图区域上沿（屏幕 y；未绘制为 0）。</summary>
        internal float FsmGraphTop => _fsmGraphRegion?.Y ?? 0f;
        /// <summary>内嵌图区域下沿（屏幕 y = top+height；未绘制为 0）。</summary>
        internal float FsmGraphBottom => _fsmGraphRegion is { } g ? g.Y + g.Height : 0f;
        /// <summary>内嵌图区域高度（未绘制为 0）。</summary>
        internal float FsmGraphHeight => _fsmGraphRegion?.Height ?? 0f;
        /// <summary>内嵌图区域宽度（未绘制为 0）。</summary>
        internal float FsmGraphWidth => _fsmGraphRegion?.Width ?? 0f;
        /// <summary>精简状态区上沿（屏幕 y；未绘制为 0）。</summary>
        internal float FsmStatusTop => _fsmStatusRegion?.Y ?? 0f;
        /// <summary>精简状态区下沿（屏幕 y = top+height；未绘制为 0）。</summary>
        internal float FsmStatusBottom => _fsmStatusRegion is { } s ? s.Y + s.Height : 0f;
        /// <summary>精简状态区高度（未绘制为 0）。</summary>
        internal float FsmStatusHeight => _fsmStatusRegion?.Height ?? 0f;
        /// <summary>精简状态区宽度（未绘制为 0）。</summary>
        internal float FsmStatusWidth => _fsmStatusRegion?.Width ?? 0f;
        /// <summary>最近一次失败原因（加载/保存失败时非空；成功后清空）。</summary>
        internal string? LastError => _lastError;

        /// <summary>AI 状态机图宿主（无状态；自检/诊断可直接复用其静态同步函数）。</summary>
        public AIStateMachineGraphHost? StateMachineGraphHost => _fsmGraphHost;

        /// <summary>当前状态机图文档（图编辑权威文档；打开/新建/保存后刷新；空态为 null）。</summary>
        public GraphDocument? StateMachineGraph => _fsmGraph;

        /// <summary>当前内嵌图面板（T18 起嵌在状态机页内；切到导航/追击页时保留但隐藏；关闭工作台后为 null）。</summary>
        public GraphEditorPanel? StateMachineGraphPanel => _fsmGraphPanel;

        /// <summary>
        /// 状态机页内嵌图当前是否处于打开/可见态：工作台打开、当前在状态机页、图已展开且面板已创建。
        /// 切到导航/追击页 → false（图不绘制，面板/文档保留）；切回状态机页 → 自动恢复 true。
        /// </summary>
        public bool StateMachineGraphOpen => _open && _activeTab == TabFsm && _fsmGraphWanted && _machine != null && _fsmGraphPanel is { IsOpen: true };

        /// <summary>强制切到指定页签（自检冒烟逐帧覆盖三页签用；不改变资产内容）。</summary>
        /// <param name="tab">0/1/2。</param>
        internal void SelfCheckForceTab(int tab)
        {
            if (tab < TabNav || tab > TabFsm) return;
            _activeTab = tab;
            _selectTabRequest = tab;
            OnTabActivated(tab);
        }

        /// <summary>诊断摘要（冒烟 PASS 行/失败定位用）。</summary>
        internal string DiagnosticsSummary
        {
            get
            {
                string nav = _grid != null ? $"{_grid.Width}x{_grid.Height}" : "无";
                string fsm = _machine != null ? $"{_machine.States.Count}状态/{_machine.Transitions.Count}过渡" : "无";
                string path = _lastPath != null ? _lastPath.Status.ToString() : "无";
                string zoom = StateMachineGraphFittedZoom is { } z ? z.ToString("0.##") : "-";
                string graph = _fsmGraph == null
                    ? "无"
                    : $"打开={StateMachineGraphOpen},嵌入={StateMachineGraphEmbedded},绘制帧={_fsmGraphDrawnFrames},节点={_fsmGraph.Nodes.Count},连线={_fsmGraph.Edges.Count},缩放={zoom}";
                string regions = (_fsmGraphRegion is { } gr ? $"图={gr.Width:0}x{gr.Height:0}@({gr.X:0},{gr.Y:0})" : "图=未绘") + "," +
                                 (_fsmStatusRegion is { } sr ? $"状态={sr.Width:0}x{sr.Height:0}@({sr.X:0},{sr.Y:0})" : "状态=未绘") +
                                 $",精简状态={_fsmCompactStatusDrawn}";
                return $"网格={nav} 状态机={fsm} 路径={path} 绘制帧={_drawFrameCount} 页签掩码=0x{_tabsDrawnMask:X} " +
                       $"画布(导航={_navCanvasDrawn},追击={_chaseCanvasDrawn}) 状态机页={_fsmEditorDrawn} 图({graph}) 区域({regions})";
            }
        }
    }
}
