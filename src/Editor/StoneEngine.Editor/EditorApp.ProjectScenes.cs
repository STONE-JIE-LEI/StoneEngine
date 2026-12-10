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
/// EditorApp 的<b>工程级场景管理</b>（场景面板的"全部场景"视图）。
/// <para>
/// 标签模型下每个标签只持有自己的组合图；本层负责把「工程清单 + 各场景 SubScenes 引用 + 标签状态」
/// 合成一棵按父子排列的树，并提供工程级动作：新建/导入/打开/移除/设入口。
/// </para>
/// </summary>
public sealed partial class EditorApp
{
    /// <summary>工程场景树（由 <see cref="RefreshProjectScenes"/> 重建）。</summary>
    public ProjectSceneIndex ProjectScenes { get; } = new();

    /// <summary>重建工程场景树（工程清单 / 打开标签 / 活动标签内容有变化时调用）。</summary>
    public void RefreshProjectScenes()
    {
        if (Project == null)
        {
            ProjectScenes.RebuildEmpty();
            return;
        }
        var openTabs = _tabs.Where(t => t.Kind == TabKind.Scene && t.CanonicalPath != null)
            .Select(t => t.CanonicalPath!);
        var activePaths = new List<string>();
        if (Workspace != null)
        {
            foreach (SceneGraphNode node in Workspace.Graph.EnumeratePreOrder())
                if (node.FilePath != null) activePaths.Add(node.FilePath);
        }
        ProjectScenes.Rebuild(Project, openTabs, activePaths);
    }

    /// <summary>按工程场景树打开标签（同文件已开则聚焦；子场景已装载则定位）。</summary>
    public SceneTab? OpenProjectScene(string path, bool focus = true)
    {
        SceneTab? tab = OpenSceneTab(path, focus);
        RefreshProjectScenes();
        return tab;
    }

    /// <summary>
    /// <b>工程级新建场景</b>：创建独立的 <c>.scene.json</c>，登记进工程清单，
    /// 并在<b>后台</b>标签打开（不抢焦点 —— 否则视口/层级会"跳到新场景"，看起来像换了个项目）。
    /// </summary>
    public bool NewProjectScene()
    {
        if (RejectWriteDuringPlay("新建场景")) return false;
        EditorProject? project = Project;
        if (project == null)
        {
            System.Windows.Forms.MessageBox.Show("尚未打开工程。\n\n请先新建或打开一个工程。", "StoneEngine Editor",
                MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
            return false;
        }
        using var dlg = new System.Windows.Forms.SaveFileDialog
        {
            Title = "新建场景（工程级）",
            Filter = "场景资产 (*.scene.json)|*.scene.json",
            FileName = NextSceneFileName(project),
            InitialDirectory = Directory.Exists(project.ScenesDir) ? project.ScenesDir : "",
            OverwritePrompt = true,
        };
        if (dlg.ShowDialog() != DialogResult.OK) return false;
        try
        {
            var doc = new SceneDocument { Name = Path.GetFileNameWithoutExtension(dlg.FileName) };
            EnsureMainCameraNode(doc);
            SceneAssetSerializer.SaveToFile(doc, dlg.FileName);
            UpdateProjectSceneList(dlg.FileName);
            // ★ focus:false —— 新场景不抢当前标签/视口
            OpenSceneTab(dlg.FileName, focus: false);
            RefreshProjectScenes();
            LastScenePanelMessage = "已新建场景：" + SceneTab.TitleFor(dlg.FileName) + "（后台标签，未切换视图）";
            DebugLog.Info("[场景] " + LastScenePanelMessage);
            ShowToast(LastScenePanelMessage, 3.5f);
            return true;
        }
        catch (Exception ex)
        {
            System.Windows.Forms.MessageBox.Show("新建场景失败：" + ex.Message, "StoneEngine Editor",
                MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
            return false;
        }
    }

    /// <summary>
    /// <b>导入已有场景到工程</b>：只登记进工程清单 + 后台开标签。
    /// <para>
    /// ★ 不挂到当前场景下：被导入场景<b>自带的 SubScenes 会按引用关系</b>在工程场景树里排成它的子级；
    /// 要挂成别人的子场景请用「作为子场景添加…」（那是显式动作）。
    /// </para>
    /// </summary>
    public bool ImportProjectScene()
    {
        if (RejectWriteDuringPlay("导入场景")) return false;
        EditorProject? project = Project;
        if (project == null)
        {
            ShowToast("请先打开工程", 3.5f);
            return false;
        }
        using var dlg = new System.Windows.Forms.OpenFileDialog
        {
            Title = "导入场景到工程",
            Filter = "场景资产 (*.scene.json)|*.scene.json|所有文件 (*.*)|*.*",
            InitialDirectory = Directory.Exists(project.ScenesDir) ? project.ScenesDir : "",
            Multiselect = true,
        };
        if (dlg.ShowDialog() != DialogResult.OK) return false;
        int imported = 0;
        foreach (string file in dlg.FileNames)
        {
            try
            {
                UpdateProjectSceneList(file);
                OpenSceneTab(file, focus: false);
                imported++;
            }
            catch (Exception ex)
            {
                DebugLog.Error("[场景] 导入失败：" + file, ex);
            }
        }
        RefreshProjectScenes();
        LastScenePanelMessage = $"已导入 {imported} 个场景（按各自引用关系排列，未挂到当前场景）";
        ShowToast(LastScenePanelMessage, 4f);
        return imported > 0;
    }

    /// <summary>从工程清单移除场景（<b>不删文件</b>）。</summary>
    public bool RemoveProjectSceneFromList(string absolutePath)
    {
        if (Project == null || string.IsNullOrWhiteSpace(absolutePath)) return false;
        string full;
        try { full = Path.GetFullPath(absolutePath); } catch { return false; }
        string rel = Path.GetRelativePath(Project.ScenesDir, full).Replace('\\', '/');
        if (rel.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(rel))
        {
            // 不在 Scenes 目录下：尝试按工程根相对路径移除
            rel = Path.GetRelativePath(Project.RootPath, full).Replace('\\', '/');
        }
        bool removed = Project.Scenes.RemoveAll(r =>
            string.Equals(r.Replace('\\', '/'), rel, StringComparison.OrdinalIgnoreCase)) > 0;
        if (!removed)
        {
            removed = Project.Scenes.RemoveAll(r =>
            {
                string? abs = ResolveProjectScenePath(r);
                return abs != null && string.Equals(abs, full, StringComparison.OrdinalIgnoreCase);
            }) > 0;
        }
        if (!removed)
        {
            ShowToast("该场景不在工程清单里", 3f);
            return false;
        }
        Project.Save();
        RefreshProjectScenes();
        LastScenePanelMessage = "已从工程移除（文件保留）：" + SceneTab.TitleFor(full);
        DebugLog.Info("[场景] " + LastScenePanelMessage);
        return true;
    }

    /// <summary>工程清单里的相对路径 → 绝对路径（找不到返回 null）。</summary>
    public string? ResolveProjectScenePath(string relative)
    {
        if (Project == null || string.IsNullOrWhiteSpace(relative)) return null;
        try
        {
            return Path.GetFullPath(Path.IsPathRooted(relative)
                ? relative
                : Path.Combine(Project.RootPath,
                    relative.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));
        }
        catch { return null; }
    }

    /// <summary>按路径设为启动场景（工程场景面板用；不需要该场景先在当前标签里）。</summary>
    public bool SetEntrySceneByPath(string absolutePath)
    {
        if (Project == null || string.IsNullOrWhiteSpace(absolutePath)) return false;
        string full = Path.GetFullPath(absolutePath);
        string rel = Path.GetRelativePath(Project.ScenesDir, full).Replace('\\', '/');
        if (rel.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(rel))
        {
            ShowToast("场景不在工程 Scenes 目录下，不能设为启动场景", 4f);
            return false;
        }
        Project.EntryScene = rel;
        Project.Save();
        MigrateEntryPin(full);
        RefreshProjectScenes();
        ShowToast("启动场景已设为《" + SceneTab.TitleFor(full) + "》", 3.5f);
        return true;
    }

    /// <summary>工程面板：在该场景下新建子场景（必要时先打开它的标签）。</summary>
    public bool CreateSubSceneUnder(string scenePath)
    {
        SceneTab? tab = OpenSceneTab(scenePath, focus: true);
        if (tab?.Workspace == null)
        {
            ShowToast("该场景未能打开，无法添加子场景", 4f);
            return false;
        }
        SetActiveScene(tab.Workspace.Root);
        bool created = CreateAndAddSubScene();
        RefreshProjectScenes();
        return created;
    }

    /// <summary>工程面板：把已有场景挂成该场景的子场景（必要时先打开它的标签）。</summary>
    public bool AddExistingSubSceneUnder(string scenePath)
    {
        SceneTab? tab = OpenSceneTab(scenePath, focus: true);
        if (tab?.Workspace == null)
        {
            ShowToast("该场景未能打开，无法添加子场景", 4f);
            return false;
        }
        SetActiveScene(tab.Workspace.Root);
        bool added = AddExistingSubScene();
        RefreshProjectScenes();
        return added;
    }

    /// <summary>场景面板底部的操作提示（最近一次工程级场景操作结果）。</summary>
    public string LastScenePanelMessage { get; private set; } = string.Empty;
}
