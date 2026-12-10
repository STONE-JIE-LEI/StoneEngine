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
            ImGuiNET.ImGui.TextDisabled("窗口 / 虚拟分辨率");
            string title = window.Title ?? string.Empty;
            if (ImGuiNET.ImGui.InputText("窗口标题", ref title, 256))
                window.Title = title;

            int vw = window.VirtualWidth, vh = window.VirtualHeight;
            if (ImGuiNET.ImGui.DragInt("虚拟宽", ref vw, 1f, 64, 16384)) window.VirtualWidth = vw;
            if (ImGuiNET.ImGui.DragInt("虚拟高", ref vh, 1f, 64, 16384)) window.VirtualHeight = vh;
            int ww = window.WindowWidth, wh = window.WindowHeight;
            if (ImGuiNET.ImGui.DragInt("窗口宽", ref ww, 1f, 64, 16384)) window.WindowWidth = ww;
            if (ImGuiNET.ImGui.DragInt("窗口高", ref wh, 1f, 64, 16384)) window.WindowHeight = wh;

            string[] adapters = { nameof(ViewportAdapterMode.LetterBox), nameof(ViewportAdapterMode.Stretch) };
            int adapterIndex = Math.Max(0, Array.FindIndex(adapters,
                a => string.Equals(a, window.AdapterMode, StringComparison.OrdinalIgnoreCase)));
            if (ImGuiNET.ImGui.Combo("适配模式", ref adapterIndex, adapters, adapters.Length))
                window.AdapterMode = adapters[adapterIndex];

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
                    if (profile.ScriptMode == ScriptPackagingMode.EncryptedPackage)
                        profile.ScriptMode = ScriptPackagingMode.PlainFiles;
                }
            }
            bool singleFile = profile.SingleFile;
            if (!selfContained) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Checkbox("单文件发布", ref singleFile))
                profile.SingleFile = singleFile;
            if (!selfContained) ImGuiNET.ImGui.EndDisabled();

            string[] scriptModes = { "明文脚本", "加密包（.spak）" };
            int scriptMode = profile.ScriptMode == ScriptPackagingMode.EncryptedPackage ? 1 : 0;
            if (profile.ScriptMode == ScriptPackagingMode.EncryptedPackage && !selfContained)
                profile.ScriptMode = ScriptPackagingMode.PlainFiles;
            if (ImGuiNET.ImGui.Combo("脚本模式", ref scriptMode, scriptModes, scriptModes.Length))
            {
                if (scriptMode == 1 && !selfContained)
                {
                    ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.6f, 0.2f, 1f),
                        "脚本加密包需要自包含发布。");
                }
                else
                    profile.ScriptMode = scriptMode == 1
                        ? ScriptPackagingMode.EncryptedPackage : ScriptPackagingMode.PlainFiles;
            }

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

            string[] distributions = { "普通文件夹", "引擎包 + 游戏包（.sepkg/.segpkg）" };
            int distribution = profile.Distribution == DistributionMode.EngineGamePackages ? 1 : 0;
            if (ImGuiNET.ImGui.Combo("分发方式", ref distribution, distributions, distributions.Length))
                profile.Distribution = distribution == 1
                    ? DistributionMode.EngineGamePackages : DistributionMode.Folder;
            ImGuiNET.ImGui.TextDisabled("图标会复制为输出根 game.ico 并写入 game.json/build-info；ZIP 不含 Content/Saves/。");
            ImGuiNET.ImGui.TextDisabled("引擎包分发额外产出 <输出>-packages/：Launcher + engine.sepkg + <项目>.segpkg。");
            ImGuiNET.ImGui.TextDisabled("裁剪按场景引用做保守闭包；脚本动态资源名可能漏扫，启用后请实测。");
            ImGuiNET.ImGui.TextDisabled("自包含/单文件需本机 .NET SDK 与 Player 源码；加密包只支持自包含构建。");
            ImGuiNET.ImGui.TextDisabled("单文件暂不支持运行时脚本（含加密包）；有脚本请关闭单文件。");
            if (!string.IsNullOrEmpty(_app.LastBuildSummary))
                ImGuiNET.ImGui.TextWrapped(_app.LastBuildSummary);

            ImGuiNET.ImGui.Separator();
            DrawRenderingSection(project);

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

        /// <summary>
        /// 渲染 / 色彩管线设置区。
        /// <para>
        /// 直接编辑运行时 <see cref="RenderingSettings.Current"/>（tonemap / 曝光 / 光照全局参数即时生效），
        /// 点「保存到工程」写进 <c>.smgproj</c>，下次构建与 F5 沿用。
        /// </para>
        /// <para>
        /// <b>色彩空间与 HDR 只读</b>：它们决定图层 RT 格式（Color / HalfVector4）与纹理解码方式，
        /// 只能在编辑器启动时定（<c>--linear</c>）；运行期改会撕裂整条链，所以这里只展示 + 提示。
        /// </para>
        /// </summary>
        private void DrawRenderingSection(StoneEngine.Editor.Data.EditorProject project)
        {
            if (!ImGuiNET.ImGui.CollapsingHeader("渲染 / 色彩管线", ImGuiTreeNodeFlags.DefaultOpen)) return;

            RenderingSettings s = RenderingSettings.Current;
            Light2DRenderer? light = (_app.RenderManager as StoneEngine.Rendering.RenderManager)
                ?.GetRenderer<Light2DRenderer>();

            // ---- 启动期参数（只读） ----
            ImGuiNET.ImGui.Text($"色彩空间：{(s.IsLinear ? "Linear（HDR + tonemap）" : "Legacy（gamma / 8bit）")}");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("用 --linear 启动可切换##cs"))
                ImGuiNET.ImGui.SetClipboardText("--linear");

            ImGuiNET.ImGui.Text($"HDR 场景链：{(s.IsHdrScene ? "启用（HalfVector4）" : "关闭（8bit）")}");
            ImGuiNET.ImGui.TextDisabled("色彩空间 / HDR 决定 RT 格式，需重启编辑器；它们随构建写入 game.json。");

            ImGuiNET.ImGui.Separator();

            // ---- 热生效参数 ----
            string[] tonemaps = { "Reinhard", "ACES", "Off" };
            int tonemap = s.Tonemap switch
            {
                TonemapMode.Aces => 1,
                TonemapMode.Off => 2,
                _ => 0,
            };
            if (ImGuiNET.ImGui.Combo("Tonemap", ref tonemap, tonemaps, tonemaps.Length))
            {
                s.Tonemap = tonemap switch { 1 => TonemapMode.Aces, 2 => TonemapMode.Off, _ => TonemapMode.Reinhard };
            }
            if (!s.IsLinear)
                ImGuiNET.ImGui.TextDisabled("（Legacy 模式下 tonemap / 曝光不参与输出）");

            float exposure = s.Exposure;
            if (ImGuiNET.ImGui.SliderFloat("曝光", ref exposure, 0.05f, 4f, "%.2f"))
                s.Exposure = exposure;

            // ---- 光照全局 ----
            if (light != null)
            {
                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.TextDisabled("光照全局（场景级，立即生效）");

                bool ambient = light.AmbientLightEnabled;
                if (ImGuiNET.ImGui.Checkbox("启用环境光", ref ambient))
                    light.AmbientLightEnabled = ambient;

                var ambientColor = light.AmbientLightColor;
                var rgb = new System.Numerics.Vector3(ambientColor.R / 255f, ambientColor.G / 255f, ambientColor.B / 255f);
                if (ImGuiNET.ImGui.ColorEdit3("环境光颜色", ref rgb))
                    light.AmbientLightColor = new Microsoft.Xna.Framework.Color(rgb.X, rgb.Y, rgb.Z, 1f);

                float pseudo = light.PseudoNormalStrength;
                if (ImGuiNET.ImGui.SliderFloat("伪法线强度", ref pseudo, 0f, 8f, "%.2f"))
                    light.PseudoNormalStrength = pseudo;
                ImGuiNET.ImGui.TextDisabled("0 = 关闭（推荐）；1~2 给纯色精灵一点方向感；>3 细节贴图会出噪点。");

                string[] qualities = { "Soft（推荐）", "Hard", "Disabled" };
                int quality = light.ShadowQuality switch
                {
                    ShadowQuality.Hard => 1,
                    ShadowQuality.Disabled => 2,
                    _ => 0,
                };
                if (ImGuiNET.ImGui.Combo("阴影质量", ref quality, qualities, qualities.Length))
                {
                    light.ShadowQuality = quality switch { 1 => ShadowQuality.Hard, 2 => ShadowQuality.Disabled, _ => ShadowQuality.Soft };
                }

                int dirDistance = light.DirectionalShadowDistance;
                if (ImGuiNET.ImGui.DragInt("平行光阴影距离(px)", ref dirDistance, 8f, 64, 2048))
                    light.DirectionalShadowDistance = dirDistance;
            }

            ImGuiNET.ImGui.Separator();
            if (ImGuiNET.ImGui.Button("保存到工程 (Ctrl+Alt+S)"))
                _app.SaveRenderingSettingsToProject();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("从工程重新读取"))
            {
                (project.Rendering ??= new RenderingSettingsSnapshot()).ApplyTo(s);
                ImGuiNET.ImGui.TextDisabled("已重新应用工程值（色彩空间仍需重启生效）。");
            }
            ImGuiNET.ImGui.TextDisabled("保存后：F5 构建会把当前设置写入 game.json，Player 启动时应用。");

            // ---- 设计分辨率差异（视口与 Player 不一致的另一个来源） ----
            var window = project.PlayWindow;
            if (window != null)
            {
                int vw = _app.VirtualResolution.Width, vh = _app.VirtualResolution.Height;
                ImGuiNET.ImGui.TextDisabled($"编辑器设计分辨率：{vw}×{vh}（跟随视口面板尺寸）");
                ImGuiNET.ImGui.TextDisabled($"工程设计分辨率：{window.VirtualWidth}×{window.VirtualHeight}（Player 实际使用）");
                if (vw != window.VirtualWidth || vh != window.VirtualHeight)
                {
                    ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.65f, 0.2f, 1f),
                        "两者不同：相机 Zoom 相同时世界尺寸一致，但光斑/阴影的画面占比、以及按像素计的参数" +
                        "（平行光阴影距离、AO 半径）在两边的观感会有差异。");
                }
            }
        }
    }
}
