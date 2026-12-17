using System;
using System.Collections.Generic;
using System.IO;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor;

public sealed partial class EditorApp
{
    private readonly List<RecentProjectEntry> _recentProjects = new();
    private bool _showHome;

    /// <summary>最近打开/创建的工程列表（启动主页展示；按最近时间倒序）。</summary>
    public IReadOnlyList<RecentProjectEntry> RecentProjects => _recentProjects;

    /// <summary>当前是否显示启动入口主页（无工程时的整窗入口页）。</summary>
    public bool ShowHomePage => _showHome && Project == null;

    /// <summary>
    /// 是否属于“不显示启动主页”的自动化/取证模式：
    /// 自检、面板取证、截图取证等需要进入常规编辑器界面的既有流程保持原行为。
    /// <c>--smoke</c> / <c>--shot</c> 不在此列（无工程冒烟可用于截取主页）。
    /// </summary>
    private bool IsUiAutomationWithoutHome =>
        _options.SelfCheck || _options.TabsSelfCheck || _options.LevelSlotSelfCheck ||
        _options.StampSelfCheck || _options.DisabledSelfCheck || _options.NodeRefSelfCheck ||
        _options.TplSelfCheck || _options.LevelSlotShot || _options.DisabledShot ||
        _options.TplShot || _options.TabsShot || _options.LayersShot ||
        _options.GuiEditShot || _options.TileShot || _options.TileMapCreateShot ||
        _options.TileMapFallbackShot || _options.PlayShot ||
        !string.IsNullOrEmpty(_options.PanelShot) ||
        !string.IsNullOrWhiteSpace(_options.SelectNodeName) ||
        _options.RepaintTestFrames > 0 || _options.ProbeCamera ||
        !string.IsNullOrWhiteSpace(_options.MsdfDemoPath);

    /// <summary>初始化启动主页状态与最近工程列表（OnInitialize 时调用一次）。</summary>
    internal void InitializeHomePage()
    {
        _showHome = string.IsNullOrWhiteSpace(_options.ProjectPath) && !IsUiAutomationWithoutHome;
        RefreshRecentProjects();
    }

    /// <summary>重新读取本机最近工程列表。</summary>
    public void RefreshRecentProjects()
    {
        _recentProjects.Clear();
        _recentProjects.AddRange(RecentProjectsStore.Load());
    }

    /// <summary>从最近列表移除一个工程并刷新界面缓存。</summary>
    public void RemoveRecentProject(string projectFilePath)
    {
        RecentProjectsStore.Remove(projectFilePath);
        RefreshRecentProjects();
    }

    /// <summary>清空最近项目列表并刷新界面缓存。</summary>
    public void ClearRecentProjects()
    {
        RecentProjectsStore.Clear();
        RefreshRecentProjects();
    }

    /// <summary>打开最近列表里的工程（文件不存在时给出提示并刷新列表）。</summary>
    public void OpenRecentProject(RecentProjectEntry entry)
    {
        if (entry == null) return;
        if (!File.Exists(entry.FilePath))
        {
            ShowToast("工程文件不存在：" + entry.FilePath, 4f);
            RefreshRecentProjects();
            return;
        }
        LoadProjectFromPath(entry.FilePath);
    }

    /// <summary>
    /// 工程成功打开/创建后的收尾：退出启动主页、把该工程提升到最近列表首位。
    /// </summary>
    internal void NotifyProjectOpened(EditorProject project, string projectFilePath)
    {
        _showHome = false;
        if (project == null) return;
        // 自检程序会创建大量临时工程：不写入用户的最近列表，避免污染真实使用记录。
        if (IsSelfCheck) return;
        if (ProjectBuildProps.Ensure(project.RootPath))
        {
            Console.WriteLine("[工程] 已生成 Directory.Build.props（脚本 IDE 工程自动定位引擎源码；可用 STONE_ENGINE_ROOT 覆盖）");
        }
        if (!string.IsNullOrWhiteSpace(projectFilePath))
        {
            RecentProjectsStore.AddOrPromote(projectFilePath, project.Name);
        }
        RefreshRecentProjects();
    }
}
