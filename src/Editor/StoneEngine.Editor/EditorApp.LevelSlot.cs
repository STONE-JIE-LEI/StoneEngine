using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using StoneEngine.Core;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.Scenes;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor;

/// <summary>
/// EditorApp 的<b>关卡槽</b>（外壳场景按需挂载一关）。
/// <para>
/// 数据：<see cref="SceneDocument.LevelSlotCatalog"/>（.lvlset 资产名）+ <c>LevelSlotDefault</c>。
/// 编辑器只装配"预览关卡"（不是全部候选），切换预览 = 卸载旧关卡场景 + 装载新关卡场景；
/// 关卡场景是外壳 <c>EditorScene</c> 的子场景，不声明主相机。
/// </para>
/// </summary>
public sealed partial class EditorApp
{
    private readonly Dictionary<string, string> _levelPreviewByScene = new(StringComparer.OrdinalIgnoreCase);
    private Scene? _editorPreviewLevelScene;
    private readonly List<Scene> _editorPreviewAdditiveScenes = new();

    /// <summary>编辑器里叠加预览的关卡场景（按挂载顺序；后挂在上）。</summary>
    public IReadOnlyList<Scene> EditorAdditivePreviewScenes => _editorPreviewAdditiveScenes;

    /// <summary>是否启用"叠加预览"（勾选后选择叠加关卡不卸载基础预览）。</summary>
    public bool AdditivePreviewEnabled { get; set; }

    /// <summary>编辑器当前挂载的预览关卡场景（无则 null；自检/诊断用）。</summary>
    public Scene? EditorPreviewLevelScene => _editorPreviewLevelScene;

    /// <summary>当前标签根场景是否有可用的关卡槽。</summary>
    public bool HasLevelSlot => Workspace?.Root.Document.LevelSlotCatalog is { Length: > 0 };

    /// <summary>当前外壳场景的目录绝对路径（不存在/未配置返回 null）。</summary>
    public string? ActiveLevelCatalogPath
    {
        get
        {
            string? asset = Workspace?.Root.Document.LevelSlotCatalog;
            if (Project == null || string.IsNullOrWhiteSpace(asset)) return null;
            string rel = asset.Replace('\\', '/').Trim();
            if (rel.EndsWith(".lvlset", StringComparison.OrdinalIgnoreCase)) rel = rel[..^".lvlset".Length];
            return Path.GetFullPath(Path.Combine(Project.ContentDir,
                (rel + ".lvlset").Replace('/', Path.DirectorySeparatorChar)));
        }
    }

    /// <summary>装载当前外壳场景的关卡目录（失败给出原因，不抛）。</summary>
    public bool TryLoadActiveLevelCatalog(out LevelCatalogAsset? catalog, out string error)
    {
        catalog = null;
        error = string.Empty;
        string? path = ActiveLevelCatalogPath;
        if (path == null) { error = "当前场景没有配置关卡槽"; return false; }
        if (!File.Exists(path)) { error = "关卡目录文件不存在：" + path; return false; }
        try { catalog = LevelCatalogAsset.LoadFromFile(path); return true; }
        catch (Exception ex) { error = "关卡目录解析失败：" + ex.Message; return false; }
    }

    /// <summary>当前预览关卡 Id（显式选择 > 文档默认 > 目录默认）。</summary>
    public string? ActivePreviewLevelId
    {
        get
        {
            if (!TryLoadActiveLevelCatalog(out LevelCatalogAsset? catalog, out _) || catalog == null) return null;
            string key = PreviewKey;
            if (_levelPreviewByScene.TryGetValue(key, out string? explicitId) && catalog.Find(explicitId) != null)
                return catalog.Find(explicitId)!.Id;
            string? docDefault = Workspace?.Root.Document.LevelSlotDefault;
            if (!string.IsNullOrWhiteSpace(docDefault) && catalog.Find(docDefault!) != null) return docDefault;
            return catalog.DefaultLevel?.Id;
        }
    }

    private string PreviewKey => Workspace?.Root.FilePath ?? "<memory-scene>";

    /// <summary>切换预览关卡（只影响编辑器视口；不写盘、不改变关卡清单）。</summary>
    public bool SetPreviewLevel(string levelId)
    {
        if (!TryLoadActiveLevelCatalog(out LevelCatalogAsset? catalog, out string error))
        {
            ShowToast(error, 4f);
            return false;
        }
        LevelDefinition? level = catalog!.Find(levelId);
        if (level == null) { ShowToast("关卡目录里没有该关卡", 3.5f); return false; }
        _levelPreviewByScene[PreviewKey] = level.Id;
        ReloadScene(preserveCamera: true);
        return true;
    }

    /// <summary>给当前外壳场景设置关卡目录资产（资产名，不带扩展名）。</summary>
    public bool SetLevelSlotCatalog(string? assetName)
    {
        if (Workspace?.Root.Document == null) return false;
        SceneDocument doc = Workspace.Root.Document;
        doc.LevelSlotCatalog = string.IsNullOrWhiteSpace(assetName) ? null : assetName!.Replace('\\', '/').Trim();
        doc.LevelSlotDefault = null;
        if (doc.LevelSlotCatalog != null)
        {
            if (TryLoadActiveLevelCatalog(out LevelCatalogAsset? catalog, out string catalogError))
                doc.LevelSlotDefault = catalog?.DefaultLevel?.Id;
            else if (catalogError.Length > 0)
                ShowToast(catalogError, 4f);
        }
        _levelPreviewByScene.Remove(PreviewKey);
        Workspace.MarkDirty(Workspace.Root);
        ReloadScene(preserveCamera: true);
        return true;
    }

    /// <summary>设置关卡槽默认关卡（写文档，随场景保存）。</summary>
    public bool SetLevelSlotDefault(string levelId)
    {
        if (Workspace?.Root.Document == null) return false;
        Workspace.Root.Document.LevelSlotDefault = levelId;
        Workspace.MarkDirty(Workspace.Root);
        _levelPreviewByScene.Remove(PreviewKey);
        ReloadScene(preserveCamera: true);
        return true;
    }

    /// <summary>选择已有 .lvlset 作为当前场景的关卡目录。</summary>
    public bool PickLevelCatalogAsset()
    {
        if (Project == null) { ShowToast("请先打开工程", 3f); return false; }
        using var dlg = new OpenFileDialog
        {
            Title = "选择关卡目录（.lvlset）",
            Filter = "关卡目录 (*.lvlset)|*.lvlset",
            InitialDirectory = Directory.Exists(Project.ContentDir) ? Project.ContentDir : "",
        };
        if (dlg.ShowDialog() != DialogResult.OK) return false;
        string rel = Path.GetRelativePath(Project.ContentDir, dlg.FileName).Replace('\\', '/');
        if (rel.StartsWith("../", StringComparison.Ordinal))
        {
            ShowToast("关卡目录必须放在工程 Content 目录下", 4f);
            return false;
        }
        if (rel.EndsWith(".lvlset", StringComparison.OrdinalIgnoreCase)) rel = rel[..^".lvlset".Length];
        return SetLevelSlotCatalog(rel);
    }

    /// <summary>新建关卡目录：选若干 .scene.json，写入 Content 下并挂到当前场景。</summary>
    public bool CreateLevelCatalogAsset()
    {
        if (Project == null) { ShowToast("请先打开工程", 3f); return false; }
        // ★ 文件名里不能带 `/`：Windows 保存对话框把 `/` 当非法字符（会被吞掉或直接失败）。
        //   "放到哪个子目录"用 InitialDirectory 表达，FileName 只留纯文件名。
        (string initialDir, string defaultFileName) = LevelCatalogSaveDialogDefaults(Project);
        using var save = new SaveFileDialog
        {
            Title = "新建关卡目录",
            Filter = "关卡目录 (*.lvlset)|*.lvlset",
            InitialDirectory = initialDir,
            FileName = defaultFileName,
        };
        if (save.ShowDialog() != DialogResult.OK) return false;
        string catalogPath = save.FileName;
        if (!catalogPath.EndsWith(".lvlset", StringComparison.OrdinalIgnoreCase)) catalogPath += ".lvlset";
        string catalogDir = Path.GetDirectoryName(catalogPath) ?? Project.ContentDir;
        string relFromContent = Path.GetRelativePath(Project.ContentDir, catalogPath).Replace('\\', '/');
        if (relFromContent.StartsWith("../", StringComparison.Ordinal))
        {
            ShowToast("关卡目录必须放在工程 Content 目录下", 4f);
            return false;
        }

        using var pick = new OpenFileDialog
        {
            Title = "选择要加入目录的关卡场景（可多选）",
            Filter = "场景 (*.scene.json)|*.scene.json",
            InitialDirectory = Directory.Exists(Project.ScenesDir) ? Project.ScenesDir : "",
            Multiselect = true,
        };
        if (pick.ShowDialog() != DialogResult.OK) return false;

        var catalog = new LevelCatalogAsset { Name = Path.GetFileNameWithoutExtension(catalogPath) };
        int index = 0;
        foreach (string scene in pick.FileNames)
        {
            string id = Path.GetFileName(scene);
            if (id.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase)) id = id[..^".scene.json".Length];
            string rel;
            try { rel = Path.GetRelativePath(catalogDir, scene).Replace('\\', '/'); }
            catch { rel = scene.Replace('\\', '/'); }
            catalog.Levels.Add(new LevelDefinition
            {
                Id = id,
                ScenePath = rel,
                DisplayName = id,
                Default = index == 0,
            });
            index++;
        }
        if (catalog.Levels.Count == 0) { ShowToast("没有选择关卡场景", 4f); return false; }
        catalog.SaveToFile(catalogPath);
        RefreshCatalog();
        string assetName = relFromContent.EndsWith(".lvlset", StringComparison.OrdinalIgnoreCase)
            ? relFromContent[..^".lvlset".Length] : relFromContent;
        LastLevelSlotMessage = $"已创建关卡目录《{catalog.Name}》（{catalog.Levels.Count} 关）";
        ShowToast(LastLevelSlotMessage, 4f);
        return SetLevelSlotCatalog(assetName);
    }

    /// <summary>
    /// 「新建关卡目录」对话框默认值：初始目录 = 工程 Content/Levels（自动创建），文件名 = 纯文件名。
    /// <para>★ 绝不把子目录塞进 <c>FileName</c>（含 `/` 在 Windows 上非法）。</para>
    /// </summary>
    public static (string InitialDirectory, string FileName) LevelCatalogSaveDialogDefaults(EditorProject project)
    {
        string levelsDir = Path.Combine(project.ContentDir, "Levels");
        try { Directory.CreateDirectory(levelsDir); } catch { /* 权限问题交给后续保存报错 */ }
        return (Directory.Exists(levelsDir) ? levelsDir : project.ContentDir, "Set.lvlset");
    }

    /// <summary>打开某关卡的场景标签（关卡场景是独立文件，可单独编辑）。</summary>
    public bool OpenLevelSceneTab(string levelId)
    {
        if (!TryLoadActiveLevelCatalog(out LevelCatalogAsset? catalog, out string error) || catalog == null)
        {
            ShowToast(error, 4f);
            return false;
        }
        string? path = catalog.ResolveScenePath(levelId, Path.GetDirectoryName(ActiveLevelCatalogPath!) ?? string.Empty);
        if (path == null || !File.Exists(path)) { ShowToast("关卡场景文件不存在", 4f); return false; }
        OpenSceneTab(path, focus: true);
        return true;
    }

    private bool _previewLevelRefreshPending;

    /// <summary>
    /// 外壳文档改动后：若预览关卡里含"指向外壳的引用"，标记需要重建预览（下一帧最多重建一次）。
    /// <para>引用克隆是装载时快照：不重建的话，外壳改值后预览关卡还是旧值（编辑器所见 ≠ 切关后的真实结果）。</para>
    /// </summary>
    private void MarkPreviewLevelRefreshIfNeeded()
    {
        if (!HasLevelSlot) return;
        if (EditorPreviewLevelScene is not EditorScene preview || preview.Document == null) return;
        if (!SceneNodeReferenceCodec.ContainsReference(preview.Document.Root)) return;
        _previewLevelRefreshPending = true;
    }

    /// <summary>消费"预览关卡待重建"标记（每帧最多重建一次，避免属性拖动时每 tick 重建）。</summary>
    public void FlushPendingPreviewLevelRefresh()
    {
        if (!_previewLevelRefreshPending) return;
        _previewLevelRefreshPending = false;
        if (IsPlaying || Workspace == null) return;
        ReloadScene(preserveCamera: true);
    }

    /// <summary>
    /// 叠加预览：把某关卡以 Additive 方式挂到当前外壳视图（不卸载基础预览）。
    /// </summary>
    public bool MountAdditivePreview(string levelId)
    {
        if (!TryLoadActiveLevelCatalog(out LevelCatalogAsset? catalog, out string error) || catalog == null)
        {
            ShowToast(error, 4f);
            return false;
        }
        LevelDefinition? level = catalog.Find(levelId);
        if (level == null) { ShowToast("关卡目录里没有该关卡", 3.5f); return false; }
        if (_editorPreviewAdditiveScenes.Count > 0
            && _editorPreviewAdditiveScenes.Any(s => s.Name == level.DisplayName))
        {
            ShowToast("该关卡已叠加预览", 3f);
            return false;
        }
        if (Workspace?.Root.Document == null || EditScene == null) return false;
        string? path = catalog.ResolveScenePath(levelId, Path.GetDirectoryName(ActiveLevelCatalogPath!) ?? string.Empty);
        if (path == null || !File.Exists(path)) { ShowToast("关卡场景文件不存在", 4f); return false; }
        try
        {
            SceneDocumentGraph graph = new SceneDocumentGraphLoader().LoadFromFile(path, Workspace.Root.Document);
            var assembler = new SceneGraphAssembler(Registry, node =>
                new EditorScene(this, node.Document, Registry, createFreeCamera: false, node));
            SceneGraphBuildResult build = assembler.Build(this, graph);
            Scene built = build.Root;
            EditScene.AddSubScene(built);   // 叠加在外壳子场景链末尾（后绘制）
            _editorPreviewAdditiveScenes.Add(built);
            SceneGraphWarnings.AddRange(build.Warnings);
            LastLevelSlotMessage = $"已叠加预览《{level.DisplayName ?? level.Id}》";
            return true;
        }
        catch (Exception ex)
        {
            ShowToast("叠加预览失败：" + ex.Message, 4f);
            return false;
        }
    }

    /// <summary>清空所有叠加预览（基础预览保留）。</summary>
    public void ClearAdditivePreviews()
    {
        if (EditScene == null) { _editorPreviewAdditiveScenes.Clear(); return; }
        foreach (Scene scene in _editorPreviewAdditiveScenes.ToList())
        {
            try { EditScene.RemoveSubScene(scene, UnloadPolicy.DestroyImmediately); } catch { }
        }
        _editorPreviewAdditiveScenes.Clear();
        LastLevelSlotMessage = "已清空叠加预览";
    }

    /// <summary>最近一次关卡槽操作结果。</summary>
    public string LastLevelSlotMessage { get; private set; } = string.Empty;

    /// <summary>
    /// 按"预览关卡"装配一个关卡场景，挂到外壳 <see cref="EditorScene"/> 下（只装这一关，不装其它候选）。
    /// </summary>
    private void MountEditorPreviewLevel(EditorScene root, bool focusedView)
    {
        _editorPreviewLevelScene = null;
        _editorPreviewAdditiveScenes.Clear();   // 根场景重建会把它们一起销毁
        if (focusedView || root == null) return;
        if (Workspace?.Root.Document.LevelSlotCatalog is not { Length: > 0 }) return;
        if (!TryLoadActiveLevelCatalog(out LevelCatalogAsset? catalog, out string error) || catalog == null)
        {
            DebugLog.Warn("[关卡槽] 编辑器预览跳过：" + error);
            return;
        }
        string? levelId = ActivePreviewLevelId;
        if (string.IsNullOrWhiteSpace(levelId)) return;
        string? path = catalog.ResolveScenePath(levelId!, Path.GetDirectoryName(ActiveLevelCatalogPath!) ?? string.Empty);
        if (path == null || !File.Exists(path))
        {
            DebugLog.Warn($"[关卡槽] 预览关卡文件不存在：{levelId} → {path}");
            return;
        }
        try
        {
            // 关卡是外壳的子场景：关卡内指向外壳节点的引用在这里按"外壳文档"展开
            SceneDocumentGraph graph = new SceneDocumentGraphLoader().LoadFromFile(
                path, Workspace?.Root.Document);
            var assembler = new SceneGraphAssembler(Registry, node =>
                new EditorScene(this, node.Document, Registry, createFreeCamera: false, node));
            var build = assembler.Build(this, graph);
            root.AddSubScene(build.Root);   // 外壳已初始化 ⇒ 关卡立即初始化/加载，参与渲染与更新
            _editorPreviewLevelScene = build.Root;
            SceneGraphWarnings.AddRange(build.Warnings);
            DebugLog.Info($"[关卡槽] 预览挂载：{levelId}（{path}）");
        }
        catch (Exception ex)
        {
            SceneGraphWarnings.Add("[关卡槽] 预览装配失败：" + ex.Message);
            DebugLog.Error("[关卡槽] 预览装配失败", ex);
        }
    }
}
