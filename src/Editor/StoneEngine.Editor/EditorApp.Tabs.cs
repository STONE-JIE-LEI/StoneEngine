using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StoneEngine.Core;
using StoneEngine.Editor.Commands;
using StoneEngine.Editor.Scenes;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor;

/// <summary>
/// EditorApp 的<b>场景标签层</b>（P0）：标签集合、入口固定标签、打开/聚焦/关闭、视图状态捕获与恢复。
/// <para>
/// ★ 设计要点（与 docs/EDITOR-TABS-AND-NODE-TEMPLATES-PLAN.md 对齐）：
/// 全局只有<b>一个活场景</b>（<c>SceneManager.Change</c> 会销毁历史场景），所以标签不是"多场景并行"，
/// 而是"文档 + 撤销栈 + 视图快照"的三元组；<see cref="ActiveTab"/> 决定谁参与装配。
/// </para>
/// <para>
/// ★ 兼容技巧：<see cref="EditorApp.Workspace"/> / <see cref="EditorApp.Commands"/> /
/// <see cref="EditorApp.SelectedNodeGuid"/> 全部转发到活动标签 —— 其它 200+ 处调用点无需改动。
/// </para>
/// </summary>
public sealed partial class EditorApp
{
    /// <summary>全部标签（入口标签恒在 index 0）。</summary>
    private readonly List<SceneTab> _tabs = new();

    /// <summary>没有活动标签时 <see cref="Commands"/> 的落点（保持既有"命令栈恒可用"契约）。</summary>
    private readonly CommandStack _detachedCommands = new();

    /// <summary>标签不可用（缺失/解析失败）时用于渲染占位空场景的工作区；不参与保存、不进标签。</summary>
    private SceneWorkspace? _placeholderWorkspace;

    /// <summary>当前活动标签（null = 未打开任何场景）。</summary>
    public SceneTab? ActiveTab { get; private set; }

    /// <summary>全部标签（只读视图；顺序即标签栏顺序）。</summary>
    public IReadOnlyList<SceneTab> Tabs => _tabs;

    /// <summary>最近一次切标签的重建耗时（毫秒；诊断用）。</summary>
    public double LastTabSwitchMs { get; private set; }

    /// <summary>切标签累计次数（诊断用）。</summary>
    public int TabSwitchCount { get; private set; }

    /// <summary>
    /// 待由标签栏消费的"请把 ImGui 选中态挪到这个标签"请求。
    /// <para>ImGui 的标签选中态是它内部维护的；程序化切标签（打开/关闭/快捷键）必须显式通知一次，
    /// 否则下一帧"ImGui 选中的标签"与 ActiveTab 不一致，会被跟随逻辑切回去（来回抖动）。</para>
    /// </summary>
    private SceneTab? _pendingTabFocus;

    /// <summary>取走一次性聚焦请求（标签栏每帧调用一次）。</summary>
    internal SceneTab? ConsumeTabFocusRequest()
    {
        SceneTab? tab = _pendingTabFocus;
        _pendingTabFocus = null;
        return tab;
    }

    // ======================================================================
    //  基础：隐式标签 / 占位场景
    // ======================================================================

    /// <summary>
    /// 保证存在一个活动标签。
    /// <para>
    /// 自检与"未打开工程先建内存场景"的既有路径会直接给 <see cref="Workspace"/> 赋值 ——
    /// 那些路径不该被标签层拦住，因此这里按需补一个纯内存标签（标题 Untitled.scene）。
    /// </para>
    /// </summary>
    private SceneTab EnsureImplicitTab()
    {
        if (ActiveTab != null) return ActiveTab;
        var tab = new SceneTab("scene:memory:" + Guid.NewGuid().ToString("N"), TabKind.Scene,
            "Untitled.scene", null);
        _tabs.Add(tab);
        ActiveTab = tab;
        return tab;
    }

    /// <summary>按标签准备"未装载场景"的占位工作区（只用于渲染，不参与保存）。</summary>
    private SceneWorkspace EnsurePlaceholder(SceneTab tab)
    {
        var doc = new SceneDocument { Name = tab.Title };
        _placeholderWorkspace = new SceneWorkspace(new SceneDocumentGraph(new SceneGraphNode(doc)));
        return _placeholderWorkspace;
    }

    /// <summary>把场景渲染回退成空场景（关闭最后一个标签、或标签装载失败时）。</summary>
    private void ResetToEmptyScene(string name = "Empty")
    {
        var doc = new SceneDocument { Name = name };
        EnsureMainCameraNode(doc);
        _placeholderWorkspace = new SceneWorkspace(new SceneDocumentGraph(new SceneGraphNode(doc)));
        SelectedNodeGuid = null;
        ReloadScene(preserveCamera: false);
    }    // ======================================================================
    //  打开 / 聚焦 / 去重
    // ======================================================================

    /// <summary>以<b>独立标签</b>打开场景（即使它已被别的标签当子场景装载）。</summary>
    public SceneTab? OpenSceneTabStandalone(string path, bool focus = true)
        => OpenSceneTab(path, focus, standalone: true);

    /// <summary>找"工作区里包含该场景文件"的标签（返回其图节点）。第二个参数是该图内的节点。</summary>
    public SceneTab? FindTabContainingScene(string path, out SceneGraphNode? node)
    {
        node = null;
        if (string.IsNullOrWhiteSpace(path)) return null;
        string full;
        try { full = Path.GetFullPath(path); } catch { return null; }
        foreach (SceneTab tab in _tabs)
        {
            SceneGraphNode? hit = tab.Workspace?.Graph.FindByFilePath(full);
            if (hit == null) continue;
            node = hit;
            return tab;
        }
        return null;
    }

    /// <summary>把该场景定位到它所在的标签（子场景则切到那一层）。</summary>
    public bool LocateSceneInTabs(string path)
    {
        SceneTab? tab = FindTabContainingScene(path, out SceneGraphNode? node);
        if (tab == null) return false;
        ActivateTab(tab);
        if (node != null) SetActiveScene(node);
        return true;
    }

    /// <summary>
    /// 某场景文件被保存后，把"其它包含它的标签"标成待刷新（切回时从磁盘重载）。
    /// <para>独立标签与"父标签里的子场景副本"是两份内存文档 —— 保存后必须让另一边知会，否则看到旧的。</para>
    /// </summary>
    public void MarkTabsContainingPathStale(string? path, SceneTab? except = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string full;
        try { full = Path.GetFullPath(path); } catch { return; }
        foreach (SceneTab tab in _tabs)
        {
            if (ReferenceEquals(tab, except) || tab.Workspace == null) continue;
            // 同一工作区（父组合 ↔ 子场景共享视图）本来就是一份数据，不需要"待刷新"
            if (except != null && ReferenceEquals(tab.Workspace, except.Workspace)) continue;
            if (tab.Workspace.Graph.FindByFilePath(full) != null) tab.NeedsReload = true;
        }
    }

    /// <summary>按规范化绝对路径找标签。</summary>
    public SceneTab? FindTabByPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string full;
        try { full = Path.GetFullPath(path); }
        catch { return null; }
        return _tabs.FirstOrDefault(t => t.CanonicalPath != null
            && string.Equals(t.CanonicalPath, full, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 打开场景到标签（<b>不替换</b>任何既有标签）。
    /// <orderedlist>
    /// <item>同文件已打开 ⇒ 聚焦该标签（不新增）。</item>
    /// <item>该文件正被某个标签作为<b>子场景</b>引用 ⇒ 聚焦那个标签并切到该子场景（一文件一文档）。</item>
    /// <item>否则新建标签并装载。</item>
    /// </orderedlist>
    /// </summary>
    public SceneTab? OpenSceneTab(string path, bool focus = true, bool standalone = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string full;
        try { full = Path.GetFullPath(path); }
        catch { return null; }

        // ① 同文件已开：聚焦，保持唯一文档实例
        SceneTab? same = FindTabByPath(full);
        if (same != null)
        {
            if (focus)
            {
                ActivateTab(same);
                // ★ "打开某文件"的语义 = 让该文件成为当前活动场景：
                //   根文件 → Root；子场景文件 → 对应节点。否则会停在上一次编辑的子场景，
                //   后续"添加子场景引用/加节点"会落到错误的层（自检实测会连锁失败）。
                if (same.Workspace != null)
                {
                    SceneGraphNode? node = same.Workspace.Graph.FindByFilePath(full) ?? same.Workspace.Root;
                    SetActiveScene(node);
                }
            }
            DebugLog.Info("[标签] 该场景已在标签中打开，已聚焦：" + SceneTab.TitleFor(full));
            return same;
        }

        // ② 是某个已打开标签的子场景：默认聚焦父标签并定位（一文件一文档）；
        //    standalone=true 时跳过这一步 ⇒ 独立成标签（子场景也能单独编辑）。
        if (!standalone)
        {
            foreach (SceneTab tab in _tabs)
            {
                SceneGraphNode? subNode = tab.Workspace?.Graph.FindByFilePath(full);
                if (subNode == null) continue;
                if (focus)
                {
                    ActivateTab(tab);
                    SetActiveScene(subNode);
                }
                DebugLog.Info($"[标签] 《{SceneTab.TitleFor(full)}》已作为《{tab.Title}》的子场景装载，已定位到该子场景");
                return tab;
            }
        }
        else
        {
            // ★ "独立打开子场景" = 同一工作区的第二视图，不是第二份文档：
            //   共享 SceneWorkspace 实例 ⇒ 任何一边改动都是改同一份数据；也不新建编辑器相机。
            SceneTab? owner = FindTabContainingScene(full, out SceneGraphNode? sharedNode);
            if (owner != null)
            {
                SceneTab? existing = _tabs.FirstOrDefault(t => t.IsSharedSubSceneTab
                    && t.CanonicalPath != null
                    && string.Equals(t.CanonicalPath, full, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    if (focus) ActivateTab(existing);
                    return existing;
                }
                var sharedTab = new SceneTab("shared:" + full.ToLowerInvariant(), TabKind.Scene,
                    SceneTab.TitleFor(full), full)
                {
                    Workspace = owner.Workspace,
                    IsSharedSubSceneTab = true,
                };
                sharedTab.View.ActiveScenePathLabel = sharedNode?.PathLabel;
                _tabs.Add(sharedTab);
                if (focus) ActivateTab(sharedTab);
                PersistTabsToProject();
                RefreshProjectScenes();
                DebugLog.Info($"[标签] 已打开共享视图《{SceneTab.TitleFor(full)}》（与《{owner.Title}》同一份数据）");
                return sharedTab;
            }
        }

        // ③ 新建标签
        var created = new SceneTab("scene:" + full.ToLowerInvariant(), TabKind.Scene, SceneTab.TitleFor(full), full);
        LoadTabFromDisk(created, full);
        _tabs.Add(created);
        if (focus) ActivateTab(created);
        PersistTabsToProject();
        RefreshProjectScenes();
        return created;
    }

    /// <summary>
    /// 打开（或建立）<b>入口固定标签</b>。入口标签恒在 index 0、不可关闭。
    /// <para>入口文件变更时复用同一标签实例（Id 保持 "entry"，ImGui 标签 ID 稳定）。</para>
    /// </summary>
    public SceneTab OpenEntryTab(string path, bool focus = true)
    {
        string full = Path.GetFullPath(path);
        SceneTab? tab = _tabs.FirstOrDefault(t => t.Id == SceneTab.EntryTabId);
        if (tab == null)
        {
            tab = new SceneTab(SceneTab.EntryTabId, TabKind.Scene, SceneTab.TitleFor(full), full);
            _tabs.Insert(0, tab);
        }
        else
        {
            // 入口改文件：同一标签换内容（不新建，避免"固定标签"出现两个）
            int index = _tabs.IndexOf(tab);
            if (index > 0) { _tabs.RemoveAt(index); _tabs.Insert(0, tab); }
        }
        tab.IsPinned = true;
        foreach (SceneTab other in _tabs) other.IsPinned = ReferenceEquals(other, tab);
        LoadTabFromDisk(tab, full);
        if (focus)
        {
            if (ReferenceEquals(tab, ActiveTab))
            {
                // ★ 换工程复用入口标签：Workspace 已换新文档，但 ActivateTab 的"同标签"快速分支不会重建活场景
                //   ⇒ 层级/文档已是新工程，渲染栈仍停在旧工程场景（用户报障：视口残留上一个工程画面）。
                //   这里必须强制整树重建（清旧编辑会话/选择/视图状态）。
                ExitTileEditMode();
                if (GuiEditMode) ExitGuiEditMode();
                _pendingTabFocus = tab;
                SelectedNodeGuid = null;
                ReloadScene(preserveCamera: false);
            }
            else
            {
                ActivateTab(tab);
            }
        }
        PersistTabsToProject();
        return tab;
    }

    /// <summary>
    /// 入口场景变更后迁移"固定"标记：旧入口变成普通可关闭标签，新入口置固定并置顶。
    /// <para>
    /// ★ 只迁移标记，<b>不改文件内容</b>：另存为不会自动改启动配置，入口变更必须显式发生
    /// （避免"我另存了一份就偷偷改了启动场景"）。
    /// </para>
    /// </summary>
    public void MigrateEntryPin(string entryPath)
    {
        if (string.IsNullOrWhiteSpace(entryPath)) return;
        string full = Path.GetFullPath(entryPath);
        SceneTab? target = FindTabByPath(full) ?? OpenSceneTab(full, focus: false);
        if (target == null) return;
        foreach (SceneTab tab in _tabs) tab.IsPinned = ReferenceEquals(tab, target);
        int index = _tabs.IndexOf(target);
        if (index > 0) { _tabs.RemoveAt(index); _tabs.Insert(0, target); }
        PersistTabsToProject();
        DebugLog.Info("[标签] 入口标签已迁移：" + target.Title);
    }

    /// <summary>从磁盘装载标签内容（失败只记录状态，不抛给调用方）。</summary>
    private void LoadTabFromDisk(SceneTab tab, string full)
    {
        tab.RebindPath(full);
        tab.Workspace = null;
        tab.LoadError = null;
        if (!File.Exists(full))
        {
            tab.LoadState = TabLoadState.Missing;
            tab.LoadError = "文件不存在：" + full;
            return;
        }
        try
        {
            SceneWorkspace ws = SceneWorkspace.Load(full);
            // ★ 打开场景<b>不得改写文档</b>：旧实现会给每个根场景补 MainCameraNode，
            //   一个本无相机的关卡被打开一次就被永久塞进相机并被保存（编辑器方便自己，污染内容）。
            //   编辑器取景由 EditorScene 的视图相机负责；需要相机节点请显式添加/新建场景时生成。
            ws.ActiveNode = ws.Root;
            tab.Workspace = ws;
            tab.LoadState = TabLoadState.Ok;
            tab.TemplateStamps.Clear();
            RefreshTemplateStamps(tab);
            tab.SceneFileStamps.Clear();
            RefreshSceneFileStamps(tab);
            UpdateProjectSceneList(full);
        }
        catch (Exception ex)
        {
            tab.LoadState = TabLoadState.Error;
            tab.LoadError = ex.Message;
            DebugLog.Error($"[标签] 装载场景失败：{full}", ex);
        }
    }

    /// <summary>
    /// 标签的<b>视图根</b>：共享子场景标签 = 该子场景节点（独立视口只装配它的子树）；其它 = 工作区根。
    /// </summary>
    public SceneGraphNode? ViewRootOf(SceneTab? tab)
    {
        if (tab?.Workspace == null) return null;
        if (tab.IsSharedSubSceneTab && tab.CanonicalPath != null)
        {
            SceneGraphNode? node = tab.Workspace.Graph.FindByFilePath(tab.CanonicalPath);
            if (node != null) return node;
        }
        return tab.Workspace.Root;
    }

    /// <summary>当前活动标签的视图根（层级/场景面板/装配都以它为准）。</summary>
    public SceneGraphNode? ViewRoot => ViewRootOf(ActiveTab);

    /// <summary>该标签是否为"已禁用装配的子场景视图"（仍可编辑，但不参与父组合装配）。</summary>
    public bool IsTabSceneDisabled(SceneTab? tab)
    {
        if (tab is not { IsSharedSubSceneTab: true } || tab.CanonicalPath == null || tab.Workspace == null)
            return false;
        SceneGraphNode? node = tab.Workspace.Graph.FindByFilePath(tab.CanonicalPath);
        return node?.Reference is { Enabled: false };
    }

    /// <summary>当前视图根是否处于"已禁用装配"状态。</summary>
    public bool IsViewRootDisabled => IsTabSceneDisabled(ActiveTab);

    /// <summary>
    /// 检测场景文件外部改动并决定处置：干净 → 标待刷新（随后从磁盘重载）；有未保存改动 →
    /// 置 <see cref="SceneTab.ExternalChangeDetected"/> 并提示（保存会被保护，不会静默覆盖外部）。
    /// </summary>
    private void DetectSceneExternalChange(SceneTab tab, bool activate)
    {
        if (tab is not { Kind: TabKind.Scene, OwnsWorkspace: true }) return;
        if (!RefreshSceneFileStamps(tab)) return;
        if (tab.IsDirty)
        {
            tab.ExternalChangeDetected = true;
            ShowToast($"《{tab.Title}》的磁盘文件已被外部修改；当前有未保存改动，保存前会二次确认", 5f);
            DebugLog.Warn("[场景] 外部修改与本地未保存改动冲突：" + tab.Title);
        }
        else
        {
            tab.NeedsReload = true;
            DebugLog.Info("[场景] 检测到外部修改，将重新载入：" + tab.Title);
            _ = activate;
        }
    }

    /// <summary>
    /// 刷新并比对本标签工作区里全部场景文件的戳；返回<b>是否有文件在编辑器外被修改</b>。
    /// <para>首次见到只记戳不算改动；缺失文件（戳 0）不计。</para>
    /// </summary>
    public bool RefreshSceneFileStamps(SceneTab tab)
    {
        if (tab?.Workspace == null) return false;
        bool changed = false;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (SceneGraphNode node in tab.Workspace.Graph.EnumeratePreOrder())
        {
            string? path = node.FilePath;
            if (string.IsNullOrEmpty(path)) continue;
            long stamp = 0;
            try
            {
                var info = new FileInfo(path);
                if (info.Exists) stamp = info.LastWriteTimeUtc.Ticks ^ info.Length;
            }
            catch { }
            if (stamp == 0) continue;
            seen.Add(path);
            if (tab.SceneFileStamps.TryGetValue(path, out long previous) && previous != stamp) changed = true;
            tab.SceneFileStamps[path] = stamp;
        }
        foreach (string stale in tab.SceneFileStamps.Keys.ToList())
            if (!seen.Contains(stale)) tab.SceneFileStamps.Remove(stale);
        return changed;
    }

    /// <summary>保存成功后刷新该标签的戳并清除外部冲突标记。</summary>
    public void ClearExternalConflict(SceneTab tab)
    {
        tab.ExternalChangeDetected = false;
        RefreshSceneFileStamps(tab);
    }

    /// <summary>外部冲突时"是否覆盖外部文件"的确认（自检可替换；null = 弹窗）。</summary>
    public Func<string, bool>? ExternalConflictSaveOverride { get; set; }

    /// <summary>保存全部时，对"外部改动且本地脏"的标签做汇总提示。</summary>
    public List<string> CollectExternalConflicts()
        => _tabs.Where(t => t is { Kind: TabKind.Scene, OwnsWorkspace: true, ExternalChangeDetected: true })
                .Select(t => t.Title).ToList();

    /// <summary>
    /// 自检临时工程根目录：放在<b>系统临时目录</b>而不是 <c>bin</c>（D 盘）。
    /// ★ 自检里的 F5 夹具会带一份 PlayerHost 副本（数百 MB），放在 bin 下会让工程盘频繁被写满，
    ///   删除时还可能被系统/沙箱放进回收站，越跑越占空间。
    /// </summary>
    internal static string CreateSelfCheckRoot(string name)
        => Path.Combine(Path.GetTempPath(), "StoneEngineSelfCheck", name, DateTime.Now.ToString("HHmmss"));

    /// <summary>当前视图内的场景节点（共享子场景标签 = 该子场景子树；其它 = 整张组合图）。</summary>
    public IEnumerable<SceneGraphNode> ViewNodes()
    {
        SceneGraphNode? root = ViewRoot;
        return root == null ? Enumerable.Empty<SceneGraphNode>() : root.EnumeratePreOrder();
    }

    /// <summary>视图根在界面上的显示名（共享标签去掉父场景面包屑，只显示自身及以上）。</summary>
    public string ViewDisplayLabel(SceneGraphNode? node)
    {
        if (node == null) return string.Empty;
        SceneGraphNode? root = ViewRoot;
        if (root == null) return node.PathLabel;
        string rootLabel = root.PathLabel;
        string full = node.PathLabel;
        if (string.Equals(full, rootLabel, StringComparison.Ordinal)) return node.DisplayName;
        if (full.StartsWith(rootLabel + " / ", StringComparison.Ordinal))
            return full[(rootLabel.Length + 3)..];
        return full;
    }

    // ======================================================================
    //  激活（切标签）
    // ======================================================================

    /// <summary>
    /// 激活标签：抓旧标签视图 → 换活动标签 → 整树重建 → 还原视图。
    /// <para>运行预览（F6）期间禁止切换：活场景正被预览占用，重建会直接撕掉运行实例。</para>
    /// </summary>
    public bool ActivateTab(SceneTab tab)
    {
        if (tab == null || !_tabs.Contains(tab)) return false;
        if (ReferenceEquals(tab, ActiveTab))
        {
            _pendingTabFocus = tab;
            DetectSceneExternalChange(tab, activate: false);
            if (tab.NeedsReload)
            {
                // ★ 待刷新必须走"从磁盘重载"：内存重建只会把旧文档再画一遍（模板改了也看不到新值）。
                //   脏标签会被 TryRefreshTabFromDisk 拒绝并保留标记。
                if (!TryRefreshTabFromDisk(tab))
                    ReloadScene(preserveCamera: false, restoreView: tab.View);
            }
            return true;
        }
        if (IsPlaying)
        {
            ShowToast("运行预览中不能切换场景标签，请先停止预览（F6）", 3.5f);
            return false;
        }

        var started = DateTime.UtcNow;

        // ★ 同一工作区的两个标签（父组合 ↔ 子场景共享视图）：只是换"看哪一层"，
        //   数据是同一份 ⇒ 不重建场景、不重选相机，只应用视图状态（否则就变成"两份实例"了）。
        if (tab.Workspace != null && ActiveTab?.Workspace != null
            && ReferenceEquals(tab.Workspace, ActiveTab.Workspace)
            && ReferenceEquals(ViewRootOf(tab), ViewRootOf(ActiveTab)))
        {
            CaptureActiveTabView();
            ExitTileEditMode();
            if (GuiEditMode) ExitGuiEditMode();
            ActiveTab = tab;
            _pendingTabFocus = tab;
            ApplyTabActiveScene(tab);
            if (EditScene?.EditorCamera is { } sharedCam && tab.View.HasCamera)
            {
                sharedCam.Position = tab.View.CameraPosition;
                sharedCam.Zoom = tab.View.CameraZoom;
            }
            SelectedNodeGuid = tab.SelectedNodeGuid;
            if (SelectedNodeGuid is Guid sharedSel && FindLiveNode(sharedSel) == null) SelectedNodeGuid = null;
            UpdateSpecialNodeMode(SelectedNodeGuid);
            TabSwitchCount++;
            RefreshProjectScenes();
            LastTabSwitchMs = (DateTime.UtcNow - started).TotalMilliseconds;
            DebugLog.Info($"[标签] 切到共享视图《{tab.Title}》（同一工作区，未重建）");
            return true;
        }

        // 编辑器外部改了模板/场景文件 ⇒ 戳变化 ⇒ 标待刷新（脏标签会拒绝刷新并给出提示）
        if (tab.Kind == TabKind.Scene && !tab.IsSharedSubSceneTab)
        {
            DetectSceneExternalChange(tab, activate: true);
            if (RefreshTemplateStamps(tab)) tab.NeedsReload = true;
        }
        // 待刷新：这里只换文档（干净才换），随后的 ReloadScene 会用新文档重建
        if (tab.NeedsReload) TryRefreshTabFromDisk(tab);

        CaptureActiveTabView();

        // 退出会跨文档串味的编辑会话（瓦片/画布/GUI），视图状态已进 tab.View
        ExitTileEditMode();
        if (GuiEditMode) ExitGuiEditMode();

        ActiveTab = tab;
        if (tab.Workspace == null) EnsurePlaceholder(tab);
        _pendingTabFocus = tab;

        // 选择状态在切换瞬间属于旧标签 ⇒ 先清，再由新标签自己的快照决定
        SelectedNodeGuid = tab.SelectedNodeGuid;
        ReloadScene(preserveCamera: false, restoreView: tab.View);

        // 快照里的节点可能已随重建消失（模板同步/结构变更），清掉悬空选择
        if (SelectedNodeGuid is Guid sel && FindLiveNode(sel) == null)
            SelectedNodeGuid = null;

        tab.NeedsReload = false;
        TabSwitchCount++;
        RefreshProjectScenes();
        LastTabSwitchMs = (DateTime.UtcNow - started).TotalMilliseconds;
        DebugLog.Info($"[标签] 切换到《{tab.Title}》耗时 {LastTabSwitchMs:0.0}ms（工作区={(tab.Workspace != null ? "OK" : "占位")}，撤销栈={tab.Commands.UndoLabels.Count}）");
        return true;
    }

    /// <summary>
    /// 结构命令统一入口：入栈并<b>标脏</b>。
    /// <para>
    /// ★ 为什么必须标脏：<see cref="DocSnapshotCommand"/> 的 mutate 在构造时就跑完了，
    /// 而它的 <c>Do</c>（唯一标脏的地方）只在"重做"时才被调用；直接 <c>Commands.Push</c> 会留下
    /// "文档变了但工作区还是干净的" ⇒ <c>SaveAllScenes</c>（只保存脏场景）静默漏写。
    /// 这是既有 8 处结构命令共有的隐患（加节点/删节点/移动/增删组件），此处统一收口。
    /// </para>
    /// </summary>
    private void PushStructuralCommand(DocSnapshotCommand command)
    {
        Commands.Push(command);
        Workspace?.MarkActiveDirty();
        // ★ 结构命令的 mutate 已就地改完文档，但不会走 ApplyDocumentToScene：
        //   这里必须显式刷新"直接子场景里指向本场景的引用克隆"（删/加子节点要立刻反映到子场景）。
        RefreshReferenceClonesForScene(ActiveSceneNode, reload: false);
    }

    /// <summary>把标签记录的活动子场景应用到（共享的）工作区。</summary>
    private void ApplyTabActiveScene(SceneTab tab)
    {
        if (tab.Workspace == null) return;
        string? label = tab.View.ActiveScenePathLabel;
        if (string.IsNullOrEmpty(label))
        {
            if (tab.IsSharedSubSceneTab && ViewRootOf(tab) is { } viewRoot) tab.Workspace.ActiveNode = viewRoot;
            return;
        }
        SceneGraphNode? node = tab.Workspace.Graph.EnumeratePreOrder()
            .FirstOrDefault(n => string.Equals(n.PathLabel, label, StringComparison.Ordinal));
        if (node != null) tab.Workspace.ActiveNode = node;
    }

    /// <summary>把活动标签的视图状态写回它自己（相机/选择/活动子场景/瓦片会话）。</summary>
    private void CaptureActiveTabView()
    {
        SceneTab? tab = ActiveTab;
        if (tab == null) return;
        tab.SelectedNodeGuid = SelectedNodeGuid;
        if (EditScene?.EditorCamera is { } cam)
        {
            tab.View.CameraPosition = cam.Position;
            tab.View.CameraZoom = cam.Zoom;
            tab.View.HasCamera = true;
        }
        // ★ 共享子场景标签的"活动场景"是**每个标签自己的视图位置**，不是工作区全局 ActiveNode
        //   （全局那份属于拥有者标签）。用全局值覆盖会导致：切走再切回时恢复到父场景，
        //   后续编辑写进父文档而不是子场景文档（禁用期间编辑"丢失"的真实原因）。
        if (!tab.IsSharedSubSceneTab)
            tab.View.ActiveScenePathLabel = Workspace?.ActiveNode?.PathLabel;
        tab.View.TileEditNodeGuid = _tileEdit?.NodeGuid;
        tab.View.TileEditActiveLayer = _tileEdit?.ActiveLayer ?? 0;
    }

    /// <summary>下一个标签（循环；无标签返回 null）。</summary>
    public SceneTab? NextTab(int delta = 1)
    {
        if (_tabs.Count == 0) return null;
        int index = ActiveTab == null ? 0 : _tabs.IndexOf(ActiveTab);
        if (index < 0) index = 0;
        int next = ((index + delta) % _tabs.Count + _tabs.Count) % _tabs.Count;
        return _tabs[next];
    }

    // ======================================================================
    //  关闭
    // ======================================================================

    /// <summary>
    /// 关闭标签（入口标签拒绝关闭）。活动标签关闭后落到相邻标签；一个都不剩则渲染空场景。
    /// </summary>
    public bool CloseTab(SceneTab tab, bool guard = true, bool persist = true)
    {
        if (tab == null || !_tabs.Contains(tab)) return false;
        if (tab.IsPinned)
        {
            ShowToast("入口场景常驻，不能关闭；请先在工程设置里更改入口场景", 4f);
            DebugLog.Warn("[标签] 入口标签不可关闭：" + tab.Title);
            return false;
        }
        if (IsPlaying)
        {
            ShowToast("运行预览中不能关闭标签，请先停止预览（F6）", 3.5f);
            return false;
        }
        if (guard && tab.IsDirty && !ConfirmTabDiscard(tab)) return false;

        // ★ 共享子场景视图：不拥有工作区 ⇒ 只摘标签（先把活动标签切回拥有者，避免触发整树重建）
        if (tab.IsSharedSubSceneTab)
        {
            if (ReferenceEquals(tab, ActiveTab))
            {
                SceneTab? ownerTab = _tabs.FirstOrDefault(t => t.OwnsWorkspace
                    && ReferenceEquals(t.Workspace, tab.Workspace));
                if (ownerTab != null) ActivateTab(ownerTab);
            }
            _tabs.Remove(tab);
            if (persist) PersistTabsToProject();
            RefreshProjectScenes();
            DebugLog.Info("[标签] 已关闭共享视图：" + tab.Title);
            return true;
        }

        // ★ 拥有者关闭时，连带关掉它的共享视图（视图没有独立数据，留着会指向已关闭的组合）
        foreach (SceneTab shared in _tabs.Where(t => t.IsSharedSubSceneTab
                     && ReferenceEquals(t.Workspace, tab.Workspace)).ToList())
        {
            CloseTab(shared, guard: false, persist: false);
        }

        int index = _tabs.IndexOf(tab);
        bool wasActive = ReferenceEquals(ActiveTab, tab);
        _tabs.Remove(tab);
        if (wasActive)
        {
            ActiveTab = null;
            SceneTab? next = _tabs.Count > 0 ? _tabs[Math.Clamp(index, 0, _tabs.Count - 1)] : null;
            if (next != null)
            {
                ActiveTab = next;
                _pendingTabFocus = next;
                SelectedNodeGuid = next.SelectedNodeGuid;
                ReloadScene(preserveCamera: false, restoreView: next.View);
                if (SelectedNodeGuid is Guid sel && FindLiveNode(sel) == null) SelectedNodeGuid = null;
            }
            else
            {
                ResetToEmptyScene();
            }
        }
        if (persist) PersistTabsToProject();
        RefreshProjectScenes();
        DebugLog.Info("[标签] 已关闭：" + tab.Title);
        return true;
    }

    /// <summary>关闭除指定标签外的全部（入口标签保留）。</summary>
    public int CloseOtherTabs(SceneTab keep)
    {
        int closed = 0;
        foreach (SceneTab tab in _tabs.ToList())
        {
            if (ReferenceEquals(tab, keep) || tab.IsPinned) continue;
            // 同一工作区的其它视图（父组合 / 子场景共享标签）一起保留，否则 keep 会被连带关闭
            if (tab.Workspace != null && ReferenceEquals(tab.Workspace, keep.Workspace)) continue;
            if (CloseTab(tab)) closed++;
        }
        return closed;
    }

    /// <summary>关闭指定标签右侧的全部（入口标签保留）。</summary>
    public int CloseTabsToRight(SceneTab anchor)
    {
        int index = _tabs.IndexOf(anchor);
        if (index < 0) return 0;
        int closed = 0;
        foreach (SceneTab tab in _tabs.Skip(index + 1).ToList())
        {
            if (tab.IsPinned) continue;
            if (tab.Workspace != null && ReferenceEquals(tab.Workspace, anchor.Workspace)) continue;
            if (CloseTab(tab)) closed++;
        }
        return closed;
    }

    /// <summary>关闭全部普通标签（入口保留）。</summary>
    public int CloseAllTabs(bool discard = false)
    {
        int closed = 0;
        // 批量关闭期间不逐次写会话记录（换工程时 Project 可能已经指向新工程，
        // 逐次持久化会把旧标签的相对路径写进新工程）
        foreach (SceneTab tab in _tabs.ToList())
        {
            if (tab.IsPinned) continue;
            if (CloseTab(tab, guard: !discard, persist: false)) closed++;
        }
        PersistTabsToProject();
        return closed;
    }

    /// <summary>单标签的未保存确认（Yes=保存后关闭 / No=直接丢 / Cancel=取消）。</summary>
    private bool ConfirmTabDiscard(SceneTab tab)
    {
        SceneWorkspace? ws = tab.Workspace;
        if (ws == null || !ws.HasUnsavedChanges) return true;
        if (UnsavedConfirmOverride != null) return UnsavedConfirmOverride("关闭标签");

        List<SceneGraphNode> dirty = ws.EnumerateDirty().ToList();
        string list = string.Join("\n", dirty.Take(8).Select(n =>
            "  · " + n.PathLabel + (n.FilePath == null ? "（尚无磁盘路径）" : "")));
        if (dirty.Count > 8) list += $"\n  · …另有 {dirty.Count - 8} 个";
        DialogResult result = MessageBox.Show(
            $"标签《{tab.Title}》有 {dirty.Count} 个场景未保存：\n\n{list}\n\n是否先保存再关闭？",
            "未保存的改动", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Exclamation);
        switch (result)
        {
            case DialogResult.Cancel:
                return false;
            case DialogResult.No:
                return true;
            default:
                return SaveTab(tab);
        }
    }

    /// <summary>保存指定标签（含无路径条目的告警）。</summary>
    private bool SaveTab(SceneTab tab)
    {
        if (tab?.Workspace == null) return false;
        if (tab.Kind == TabKind.Template) return SaveTemplateTab(tab);
        int saved = tab.Workspace.SaveAll();
        foreach (SceneGraphNode node in tab.Workspace.EnumerateDirty())
            DebugLog.Warn($"[场景] 《{node.PathLabel}》尚无磁盘路径，未保存（请先「另存为」）");
        bool clean = !tab.Workspace.HasUnsavedChanges;
        if (saved > 0) DebugLog.Info($"[场景] 标签《{tab.Title}》保存 {saved} 个场景");
        return clean;
    }

    // ======================================================================
    //  持久化
    // ======================================================================

    /// <summary>
    /// 把当前标签集合写进工程内存态（相对 <see cref="EditorProject.RootPath"/>，工程可整体迁移）。
    /// <para>实际落盘由 <see cref="SaveProject"/> / <see cref="SyncEditorStateToProject"/> 统一完成。</para>
    /// </summary>
    public void PersistTabsToProject()
    {
        if (Project == null) return;
        var list = new List<string>();
        foreach (SceneTab tab in _tabs)
        {
            // 共享子场景视图是派生态，不进会话（父标签会恢复整个组合）
            if (tab.IsPinned || tab.Kind != TabKind.Scene || tab.IsSharedSubSceneTab) continue;
            if (tab.CanonicalPath == null) continue;
            try
            {
                string rel = Path.GetRelativePath(Project.RootPath, tab.CanonicalPath).Replace('\\', '/');
                if (!rel.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(rel))
                    list.Add(rel);
            }
            catch { /* 跨盘符：不记录（下次会话不恢复，但不影响当前编辑） */ }
        }
        Project.LastOpenSceneTabs = list;
    }

    /// <summary>恢复上次会话的标签（入口标签之外；缺失文件跳过并记录）。</summary>
    public void RestoreSessionTabs(SceneTab? entryTab)
    {
        if (Project == null) return;
        string? entryPath = Project.EntryScene is { Length: > 0 } entryRel
            ? Path.GetFullPath(Path.Combine(Project.ScenesDir, entryRel.Replace('/', Path.DirectorySeparatorChar)))
            : null;
        foreach (string rel in Project.LastOpenSceneTabs ?? new List<string>())
        {
            string full;
            try { full = Path.GetFullPath(Path.Combine(Project.RootPath, rel.Replace('/', Path.DirectorySeparatorChar))); }
            catch { continue; }
            if (entryPath != null && string.Equals(full, entryPath, StringComparison.OrdinalIgnoreCase)) continue;
            if (FindTabByPath(full) != null) continue;
            if (!File.Exists(full))
            {
                DebugLog.Warn("[标签] 上次会话的场景已不存在，跳过恢复：" + rel);
                continue;
            }
            OpenSceneTab(full, focus: false);
        }
        // 恢复不抢焦点：活动标签仍是入口（保证"启动即入口场景"）
        if (entryTab != null) { ActiveTab = entryTab; _pendingTabFocus = entryTab; }
    }

    /// <summary>枚举所有标签的未保存场景节点（确认对话框/状态栏用）。</summary>
    public IEnumerable<(SceneTab Tab, SceneGraphNode Node)> EnumerateDirtyTabNodes()
    {
        foreach (SceneTab tab in _tabs)
        {
            if (tab.Workspace == null) continue;
            foreach (SceneGraphNode node in tab.Workspace.EnumerateDirty())
                yield return (tab, node);
        }
    }
}
