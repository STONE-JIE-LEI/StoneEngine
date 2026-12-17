using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StoneEngine.Core;
using StoneEngine.Editor.Data;
using StoneEngine.Runtime;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor.Play
{
    /// <summary>
    /// Play 构建前的纯逻辑：入口场景解析、场景路径校验、game.json 生成。
    /// 不写盘、不启动进程，便于 ConsoleVerify 无窗口断言。
    /// </summary>
    public static class PlayBuildPlanner
    {
        /// <summary>
        /// 解析工程入口场景（相对 <see cref="EditorProject.ScenesDir"/>）。
        /// 优先 <see cref="EditorProject.EntryScene"/>，为空回退 <see cref="EditorProject.Scenes"/> 第一项。
        /// </summary>
        public static string ResolveEntrySceneRelative(EditorProject project, out string error)
        {
            error = string.Empty;
            if (project == null) { error = "未打开工程。"; return string.Empty; }

            string relative = project.EntryScene;
            if (string.IsNullOrWhiteSpace(relative) && project.Scenes.Count > 0)
                relative = project.Scenes[0];
            if (string.IsNullOrWhiteSpace(relative))
            {
                error = "工程没有入口场景。请在场景面板里新建场景并设为启动场景。";
                return string.Empty;
            }

            relative = relative.Replace('\\', '/').TrimStart('/');
            if (Path.IsPathRooted(relative) || relative.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(s => s == ".."))
            {
                error = $"入口场景必须是 Scenes/ 下的相对路径（当前：{relative}）。";
                return string.Empty;
            }

            string full = Path.GetFullPath(Path.Combine(project.ScenesDir,
                relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!File.Exists(full))
            {
                error = $"入口场景文件不存在：{full}";
                return string.Empty;
            }
            if (!GameProjectManifest.IsUnderRoot(project.ScenesDir, full))
            {
                error = $"入口场景越出工程 Scenes 目录：{full}";
                return string.Empty;
            }
            return relative;
        }

        /// <summary>
        /// 校验当前工作区是否可安全落盘成运行快照：所有场景必须有路径、存在于 Scenes/ 下、没有缺失引用。
        /// </summary>
        public static List<string> ValidateWorkspaceForRun(SceneWorkspace? workspace, EditorProject? project)
        {
            var errors = new List<string>();
            if (workspace == null) { errors.Add("当前没有已打开的场景工作区。"); return errors; }
            if (project == null) { errors.Add("未打开工程。"); return errors; }

            foreach (var node in workspace.Graph.EnumeratePreOrder())
            {
                if (node.IsMissing)
                {
                    errors.Add($"子场景文件缺失：{node.PathLabel} → {node.ReferencedPath}");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(node.FilePath))
                {
                    errors.Add($"场景没有磁盘路径：{node.PathLabel}（请先「另存为」）");
                    continue;
                }
                if (!GameProjectManifest.IsUnderRoot(project.ScenesDir, node.FilePath!))
                {
                    errors.Add($"场景文件不在工程 Scenes 目录下：{node.PathLabel} → {node.FilePath}");
                }
            }
            return errors;
        }

        /// <summary>按入口相对路径生成独立运行清单；<paramref name="entryRelative"/> 相对 Scenes/。</summary>
        public static GameProjectManifest CreateManifest(EditorProject project, string entryRelative)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            var window = (project.PlayWindow ?? new GameWindowSettings()).Clone();
            window.Normalize();
            var manifest = new GameProjectManifest
            {
                SchemaVersion = GameProjectManifest.CurrentSchemaVersion,
                ProjectName = string.IsNullOrWhiteSpace(project.Name) ? "Game" : project.Name,
                EntryScene = "Scenes/" + entryRelative.Replace('\\', '/').TrimStart('/'),
                Window = window,
                EngineSettings = project.EngineSettings?.Clone() ?? new EngineSettings(),
                PostProcessing = project.PostProcessing?.Clone() ?? new PostProcessingSettings(),
                // 渲染设置取<b>当前运行时值</b>（所见即所得）：用户在编辑器里用 --linear / 热键调好的画面，
                // ★ 单一真源（2026-12-13）：project.Rendering 是唯一长期来源。
                //   构建前先把当前运行值固化进工程快照（所见即所得），再只从该快照写 game.json。
                Rendering = (project.Rendering = RenderingSettingsSnapshot.From(RenderingSettings.Current)),
                // 模块配置随工程走：显式列表原样带入（Build 顶部会校验并规范化为有效闭包）；
                // null = 旧工程未配置，保持 legacy 全量；不要在这里擅自补成必要模块子集，否则旧工程行为会变。
                EnabledModules = project.EnabledModules?.ToList(),
                SourceProject = Path.Combine(project.RootPath, project.Name + EditorProject.FileExtension),
                BuiltAtUtc = DateTime.UtcNow,
            };
            return manifest;
        }
    }
}
