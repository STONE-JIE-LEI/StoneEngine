using System;
using System.Linq;
using ImGuiNET;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Editor.Play;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Lighting;
using StoneEngine.Rendering.Lighting.Shadows;
using StoneEngine.Runtime;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 工程运行设置：入口场景 + 独立运行窗口参数。
    /// <para>所有字段直接写 <see cref="StoneEngine.Editor.Data.EditorProject.PlayWindow"/>，点「保存设置」或 F5 前统一落盘。</para>
    /// </summary>
    public sealed class ProjectSettingsPanel
    {
        private readonly EditorApp _app;

        public ProjectSettingsPanel(EditorApp app) => _app = app;

        public void Draw()
        {
            // 取证：把面板拉到前台（整窗截图用）。
            if (_app.IsPanelShot && _app.PanelShotId == "project") ImGuiNET.ImGui.SetNextWindowFocus();
            if (!_app.Flags.ShowProjectSettings) return;
            bool open = _app.Flags.ShowProjectSettings;
            if (!ImGuiNET.ImGui.Begin("运行设置", ref open))
            {
                if (!open) _app.Flags.ShowProjectSettings = false;
                ImGuiNET.ImGui.End();
                return;
            }
            try
            {
                DrawContent();
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowProjectSettings = false;
            }
        }

        private void DrawContent()
        {
            var project = _app.Project;
            if (project == null)
            {
                ImGuiNET.ImGui.TextDisabled("（未打开工程）");
                return;
            }

            var window = project.PlayWindow ??= new GameWindowSettings();

            ImGuiNET.ImGui.TextDisabled("入口场景（F5 独立运行从它开始）");
            string entryLabel = string.IsNullOrWhiteSpace(project.EntryScene) ? "（未设置）" : project.EntryScene;
            if (ImGuiNET.ImGui.BeginCombo("##entryScene", entryLabel))
            {
                foreach (string scene in project.Scenes)
                {
                    bool selected = string.Equals(scene, project.EntryScene, StringComparison.OrdinalIgnoreCase);
                    if (ImGuiNET.ImGui.Selectable(scene, selected))
                    {
                        project.EntryScene = scene;
                        project.Save();
                    }
                }
                ImGuiNET.ImGui.EndCombo();
            }

            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.TextDisabled("窗口（初始窗口大小）");
            string title = window.Title ?? string.Empty;
            if (ImGuiNET.ImGui.InputText("窗口标题", ref title, 256))
                window.Title = title;

            // ★ task-20：窗口宽高 = 初始窗口大小；运行期世界层虚拟分辨率/后备缓冲始终=实际窗口（Player 随拖拽/全屏自动跟随）。
            //   适配模式仍保留：世界层恒铺满，但玩家 GUI 的 Desktop 呈现（LetterBox=Fit / Stretch）与编辑器/F6 设计画布仍按它适配。
            bool designChanged = false;
            int ww = window.WindowWidth, wh = window.WindowHeight;
            if (ImGuiNET.ImGui.DragInt("初始窗口宽", ref ww, 1f, 64, 16384))
            {
                window.WindowWidth = ww;
                designChanged = true;
            }
            if (ImGuiNET.ImGui.DragInt("初始窗口高", ref wh, 1f, 64, 16384))
            {
                window.WindowHeight = wh;
                designChanged = true;
            }
            ImGuiNET.ImGui.TextDisabled(
                "运行期虚拟分辨率/后备缓冲始终 = 实际窗口大小（可拖拽缩放/全屏，虚拟分辨率随之同步）。");
            ImGuiNET.ImGui.TextDisabled(
                "画面清晰度/性能请在「引擎设置 → 渲染管线 → 渲染分辨率」调整（UI 始终按窗口原生像素绘制）。");
            if (designChanged) _app.ApplyProjectWindowSettings();

            string[] adapters = { "LetterBox（保持比例）", "Stretch（拉伸铺满）" };
            int adapterIndex = Math.Max(0, Array.FindIndex(adapters,
                a => a.StartsWith(window.AdapterMode ?? string.Empty, StringComparison.OrdinalIgnoreCase)));
            if (ImGuiNET.ImGui.Combo("适配模式", ref adapterIndex, adapters, adapters.Length))
            {
                window.AdapterMode = adapterIndex == 0
                    ? nameof(ViewportAdapterMode.LetterBox)
                    : nameof(ViewportAdapterMode.Stretch);
                _app.ApplyProjectWindowSettings();
            }
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip(
                    "影响游戏 GUI 设计画布的适配（LetterBox=Fit 保持比例，Stretch=拉伸铺满）以及编辑器/F6 的设计分辨率呈现。\n" +
                    "世界层始终铺满实际窗口（虚拟分辨率=窗口）；世界清晰度/性能由「引擎设置 → 渲染分辨率」控制。");

            bool resizing = window.AllowResizing;
            if (ImGuiNET.ImGui.Checkbox("允许缩放窗口", ref resizing)) window.AllowResizing = resizing;
            bool vsync = window.Vsync;
            if (ImGuiNET.ImGui.Checkbox("垂直同步", ref vsync)) window.Vsync = vsync;
            bool fullscreen = window.FullScreen;
            if (ImGuiNET.ImGui.Checkbox("全屏", ref fullscreen)) window.FullScreen = fullscreen;
            bool hardwareMode = window.HardwareModeSwitch;
            if (ImGuiNET.ImGui.Checkbox("全屏硬件模式切换", ref hardwareMode)) window.HardwareModeSwitch = hardwareMode;

            string[] profiles = { nameof(GraphicsProfile.HiDef), nameof(GraphicsProfile.Reach) };
            int profileIndex = Math.Max(0, Array.FindIndex(profiles,
                p => string.Equals(p, window.GraphicsProfile, StringComparison.OrdinalIgnoreCase)));
            if (ImGuiNET.ImGui.Combo("图形配置", ref profileIndex, profiles, profiles.Length))
                window.GraphicsProfile = profiles[profileIndex];
            ImGuiNET.ImGui.TextDisabled("图形配置仅影响 F5/独立运行，编辑器预览不变。");

            int fps = window.TargetFrameRate;
            if (ImGuiNET.ImGui.DragInt("目标帧率", ref fps, 1f, 0, 1000)) window.TargetFrameRate = fps;

            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.TextDisabled("构建配置（M1a）");
            project.NormalizeBuildProfiles();
            string[] profileNames = project.BuildProfiles.Select(p => p.Name).ToArray();
            int buildProfileIndex = Math.Max(0, Array.FindIndex(profileNames,
                n => string.Equals(n, project.ActiveBuildProfileName, StringComparison.Ordinal)));
            if (ImGuiNET.ImGui.Combo("配置", ref buildProfileIndex, profileNames, profileNames.Length))
                project.ActiveBuildProfileName = profileNames[buildProfileIndex];
            var profile = project.GetActiveBuildProfile();
            // 发布形态已统一为受保护三包（.exe 引擎包/.gpkg 资产包/.spak 脚本包）。
            // 旧工程里的 ScriptMode=PlainFiles / Distribution=Folder 仍可反序列化，但新构建一律按安全三包执行；
            // 面板不再提供明文脚本或普通文件夹输出选项。
            profile.ScriptMode = ScriptPackagingMode.EncryptedPackage;
            profile.Distribution = DistributionMode.EngineGamePackages;
            string profileName = profile.Name;
            if (ImGuiNET.ImGui.InputText("配置名", ref profileName, 64))
            {
                string trimmed = profileName.Trim();
                if (!string.IsNullOrEmpty(trimmed)
                    && !project.BuildProfiles.Any(p => !ReferenceEquals(p, profile)
                        && string.Equals(p.Name, trimmed, StringComparison.Ordinal)))
                {
                    profile.Name = trimmed;
                    project.ActiveBuildProfileName = trimmed;
                }
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("复制配置"))
            {
                var copy = profile.Clone();
                int suffix = 2;
                string baseName = profile.Name + " Copy";
                while (project.BuildProfiles.Any(p =>
                           string.Equals(p.Name, copy.Name, StringComparison.Ordinal)))
                    copy.Name = $"{baseName} {suffix++}";
                project.BuildProfiles.Add(copy);
                project.ActiveBuildProfileName = copy.Name;
            }
            string version = profile.Version ?? string.Empty;
            if (ImGuiNET.ImGui.InputText("版本", ref version, 64)) profile.Version = version;
            string product = profile.ProductName ?? string.Empty;
            if (ImGuiNET.ImGui.InputText("产品名", ref product, 128)) profile.ProductName = product;
            bool prune = profile.PruneUnusedAssets;
            if (ImGuiNET.ImGui.Checkbox("裁剪未引用资源（实验性）", ref prune))
                profile.PruneUnusedAssets = prune;
            bool selfContained = profile.SelfContained;
            if (ImGuiNET.ImGui.Checkbox("自包含发布（win-x64）", ref selfContained))
            {
                profile.SelfContained = selfContained;
                if (!selfContained)
                {
                    profile.SingleFile = false;
                }
            }
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip(
                    "自包含：把 .NET 运行时随引擎负载打进 <项目名>.exe，不再依赖本机 .NET。\n" +
                    "安全输出仍固定为三件套：.exe + .gpkg + .spak；不会输出散落的 DLL 目录。");
            bool singleFile = profile.SingleFile;
            if (!selfContained) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Checkbox("单文件发布", ref singleFile))
                profile.SingleFile = singleFile;
            if (!selfContained) ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.TextDisabled("输出固定为 exe + gpkg + spak；自包含仅决定 .NET 运行时是否写入 exe。");

            string iconPath = profile.IconPath ?? string.Empty;
            if (ImGuiNET.ImGui.InputText("应用图标（.ico）", ref iconPath, 260))
                profile.IconPath = iconPath;
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("选择图标..."))
            {
                using var dlg = new System.Windows.Forms.OpenFileDialog
                {
                    Title = "选择应用图标",
                    Filter = "Windows 图标 (*.ico)|*.ico|所有文件 (*.*)|*.*",
                    CheckFileExists = true,
                    InitialDirectory = _app.Project?.RootPath,
                };
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    string root = _app.Project?.RootPath ?? string.Empty;
                    string picked = dlg.FileName;
                    if (!string.IsNullOrEmpty(root))
                    {
                        string rel = System.IO.Path.GetRelativePath(root, picked);
                        if (!rel.StartsWith("..", StringComparison.Ordinal))
                            picked = rel;
                    }
                    profile.IconPath = picked;
                }
            }
            bool packageAsZip = profile.PackageAsZip;
            if (ImGuiNET.ImGui.Checkbox("同时生成 ZIP 包", ref packageAsZip))
                profile.PackageAsZip = packageAsZip;

            ImGuiNET.ImGui.TextDisabled("输出固定为受保护三包：<项目名>.exe（引擎包+启动器）/ .gpkg（游戏资产）/ .spak（脚本）。");
            ImGuiNET.ImGui.TextDisabled("不再生成 Content/Scenes/Scripts 明文目录；脚本、资产、引擎均加密，面板不再提供明文脚本或普通文件夹输出。");
            ImGuiNET.ImGui.TextDisabled("图标进入资产包并写入 game.json/build-info；ZIP 只压缩三包、不含 Saves。");
            ImGuiNET.ImGui.TextDisabled("裁剪按场景引用做保守闭包；脚本动态资源名可能漏扫，启用后请实测。");
            ImGuiNET.ImGui.TextDisabled("自包含/单文件需本机 .NET SDK 与 Player 源码；构建输出始终走三包（脚本密钥由 Launcher 运行时注入）。");
            ImGuiNET.ImGui.TextDisabled("单文件暂不支持运行时脚本（含加密包）；有脚本请关闭单文件。");
            if (!string.IsNullOrEmpty(_app.LastBuildSummary))
                ImGuiNET.ImGui.TextWrapped(_app.LastBuildSummary);

            ImGuiNET.ImGui.Separator();

            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.TextDisabled("输出目录");
            ImGuiNET.ImGui.TextWrapped(_app.Project != null
                ? PlayBuildPaths.ResolveOutputDirectory(_app.Project.RootPath, _app.Project.Name,
                    PlayBuildPaths.ConfigurationName)
                : PlayBuildPaths.ResolvePlayRoot(AppContext.BaseDirectory));
            if (_app.Project != null)
            {
                ImGuiNET.ImGui.TextDisabled($"资源根：{_app.Project.ContentDir}");
                ImGuiNET.ImGui.TextDisabled($"脚本工程：{_app.Project.CSharpProjectDir}");
            }
            if (ImGuiNET.ImGui.Button("引擎设置...")) _app.Flags.ShowEngineSettings = true;
            ImGuiNET.ImGui.SameLine();
            // 运行期锁定保存。
            if (_app.IsPlaying) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("保存设置"))
            {
                window.Normalize();
                _app.SaveProject();
            }
            if (_app.IsPlaying) ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("构建并运行")) _app.RunGame();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("打开输出目录")) _app.OpenGameOutputDirectory();

            if (_app.IsPlayBuilding)
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.8f, 0.2f, 1f), "构建中…");
            else if (_app.IsGameRunning)
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.3f, 1f, 0.4f, 1f), "游戏运行中");
            if (!string.IsNullOrEmpty(_app.LastPlayError))
                ImGuiNET.ImGui.TextWrapped(_app.LastPlayError);
        }

    }
}
