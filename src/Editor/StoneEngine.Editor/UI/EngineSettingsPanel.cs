using System;
using System.Collections.Generic;
using System.Linq;
using ImGuiNET;
using Microsoft.Xna.Framework;
using StoneEngine.Audio;
using StoneEngine.Core;
using StoneEngine.Runtime;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 引擎级组件属性检查器：自动枚举 <see cref="EngineGame.Components"/> 中带
    /// <c>[SceneProperty]</c> 的组件（物理/音频/场景/粒子/输入/脚本/渲染），
    /// 编辑结果写入工程 <see cref="EngineSettings"/>，仅在 F6/F5 运行期应用。
    /// </summary>
    public sealed class EngineSettingsPanel
    {
        private readonly EditorApp _app;
        private string? _selectedKey;
        private string? _previewAudioClip;
        private string _previewAudioMessage = "";

        public EngineSettingsPanel(EditorApp app) => _app = app;

        public void Draw()
        {
            // 取证：把面板拉到前台（否则被同停靠区的「视口」标签盖住，整窗截图看不到内容）。
            if (_app.IsPanelShot && _app.PanelShotId == "engine") ImGuiNET.ImGui.SetNextWindowFocus();
            if (!_app.Flags.ShowEngineSettings) return;
            bool open = _app.Flags.ShowEngineSettings;
            if (!ImGuiNET.ImGui.Begin("引擎设置", ref open))
            {
                if (!open) _app.Flags.ShowEngineSettings = false;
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
                if (!open) _app.Flags.ShowEngineSettings = false;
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

            // ★ 2026-12-13：渲染相关组件不再单列，统一并入「渲染管线」面板 （避免"渲染"两处入口）。
            var allTargets = EngineSettingsApplier.Describe(_app);
            static bool IsRenderTarget(EngineSettingsTarget t)
                => t.Target is StoneEngine.Rendering.RenderManager
                   || (t.Target.GetType().Namespace?.StartsWith("StoneEngine.Rendering", StringComparison.Ordinal) ?? false);
            var renderTargets = allTargets.Where(IsRenderTarget).ToList();
            var targets = allTargets.Where(t => !IsRenderTarget(t)).ToList();
            if (targets.Count == 0 && renderTargets.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("当前引擎没有可配置的 EngineGame 组件。");
                return;
            }

            if (_app.IsPanelShot && _app.PanelShotId == "engine" && _selectedKey != RenderKey) _selectedKey = RenderKey;
            if (string.IsNullOrEmpty(_selectedKey) || (targets.All(t => t.Key != _selectedKey) && _selectedKey != RenderKey))
                _selectedKey = targets[0].Key;

            EngineSettings settings = project.EngineSettings ??= new EngineSettings();
            float footer = ImGuiNET.ImGui.GetFrameHeightWithSpacing() * 2f + 10f;
            float height = Math.Max(120f, ImGuiNET.ImGui.GetContentRegionAvail().Y - footer);

            ImGuiNET.ImGui.BeginChild("##engine_targets",
                new System.Numerics.Vector2(230f, height), ImGuiChildFlags.Borders);
            foreach (var target in targets)
            {
                string label = DisplayName(target.Target.GetType());
                if (ImGuiNET.ImGui.Selectable(label,
                        string.Equals(_selectedKey, target.Key, StringComparison.Ordinal)))
                {
                    _selectedKey = target.Key;
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip($"{DisplayName(target.Target.GetType())}\n{target.Target.GetType().FullName}");
            }
            ImGuiNET.ImGui.Separator();
            if (ImGuiNET.ImGui.Selectable("渲染管线", string.Equals(_selectedKey, RenderKey, StringComparison.Ordinal)))
                _selectedKey = RenderKey;
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("色彩 / 光照 / 后处理 / 精灵与文字");
            ImGuiNET.ImGui.EndChild();

            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.BeginChild("##engine_properties",
                new System.Numerics.Vector2(0f, height), ImGuiChildFlags.Borders);
            if (string.Equals(_selectedKey, RenderKey, StringComparison.Ordinal))
            {
                DrawRenderingSettings(project, renderTargets);
            }
            else
            {
                var selected = targets.First(t => t.Key == _selectedKey);
                DrawTarget(selected, settings);
            }
            ImGuiNET.ImGui.EndChild();

            ImGuiNET.ImGui.Separator();
            // 运行期锁定保存。
            if (_app.IsPlaying) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("保存到工程")) _app.SaveProject();
            if (_app.IsPlaying) ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("应用工程保存值"))
            {
                // 2026-12-22：此前只应用 EngineSettings 组件，不应用 Project.Rendering → 渲染管线页
                // 的“保存值”点了没反应（假保存的同一根因）。现在两条保存源一起应用。
                var warnings = EngineSettingsApplier.Apply(_app, project.EngineSettings);
                foreach (string warning in warnings) DebugLog.Warn(warning);
                string? restartHint = _app.ApplyProjectRenderingSettingsForPanel();
                _app.ShowToast(restartHint ?? "已应用工程保存的引擎与渲染设置", 2.5f);
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("恢复引擎默认"))
            {
                project.EngineSettings = _app.EngineDefaults.Clone();
                project.Rendering = new StoneEngine.Core.RenderingSettingsSnapshot();
                var warnings = EngineSettingsApplier.Apply(_app, project.EngineSettings);
                foreach (string warning in warnings) DebugLog.Warn(warning);
                string? restartHint = _app.ApplyProjectRenderingSettingsForPanel();
                _app.ShowToast(restartHint ?? "已恢复引擎默认设置", 2.5f);
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("刷新")) _selectedKey = null;

            if (_app.IsPlaying)
            {
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.4f, 1f, 0.5f, 1f), "预览运行中：修改立即生效");
            }
        }

        private const string RenderKey = "__render__";

        /// <summary>
        /// 渲染面板（2026-12-13 从「运行设置」迁入「引擎设置」）。
        /// <para>
        /// 组织原则（用户定调）：<b>按渲染器分子面板，只放真实可调的旋钮</b>，没有旋钮的渲染器不占位置。
        /// 色彩管线是全局（决定图层 RT 格式）；光照 / 后处理 / 精灵文字各自独立。
        /// </para>
        /// </summary>
        private void DrawRenderingSettings(StoneEngine.Editor.Data.EditorProject project, System.Collections.Generic.List<EngineSettingsTarget> renderTargets)
        {
            ImGuiNET.ImGui.TextUnformatted("渲染");
            ImGuiNET.ImGui.Separator();

            StoneEngine.Core.RenderingSettings s = StoneEngine.Core.RenderingSettings.Current;
            var rm = _app.RenderManager as StoneEngine.Rendering.RenderManager;

            // ---------- ⓪ 渲染分辨率（task-20：世界层 RT 内部分辨率；UI 原生 1:1 不受影响） ----------
            DrawRenderResolutionSection(s);

            // ---------- ① 色彩管线（全局） ----------
            if (ImGuiNET.ImGui.CollapsingHeader("色彩管线###render_pipeline", ImGuiTreeNodeFlags.DefaultOpen))
            {
                ImGuiNET.ImGui.Indent();
                ImGuiNET.ImGui.Text($"色彩空间：{(s.IsLinear ? "Linear（HDR + tonemap）" : "Legacy（gamma / 8bit）")}");
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("复制 --linear##cs"))
                    ImGuiNET.ImGui.SetClipboardText("--linear");
                ImGuiNET.ImGui.Text($"HDR 场景链：{(s.IsHdrScene ? "HalfVector4" : "8bit")}");

                string[] tonemaps = { "Reinhard", "ACES", "Off" };
                int tonemap = s.Tonemap switch
                {
                    StoneEngine.Core.TonemapMode.Aces => 1,
                    StoneEngine.Core.TonemapMode.Off => 2,
                    _ => 0,
                };
                if (ImGuiNET.ImGui.Combo("Tonemap", ref tonemap, tonemaps, tonemaps.Length))
                {
                    s.Tonemap = tonemap switch
                    {
                        1 => StoneEngine.Core.TonemapMode.Aces,
                        2 => StoneEngine.Core.TonemapMode.Off,
                        _ => StoneEngine.Core.TonemapMode.Reinhard,
                    };
                }
                float exposure = s.Exposure;
                if (ImGuiNET.ImGui.SliderFloat("曝光", ref exposure, 0.05f, 4f, "%.2f"))
                    s.Exposure = exposure;

                bool stencil = s.StencilEnabled;
                if (ImGuiNET.ImGui.Checkbox("启用模板位（Stencil）", ref stencil))
                    s.StencilEnabled = stencil;
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("图层 RT 改用 Depth24Stencil8（默认关）");
                ImGuiNET.ImGui.Unindent();
            }

            // ---------- ② 光照 ----------
            StoneEngine.Rendering.Lighting.Light2DRenderer? light =
                rm?.GetRenderer<StoneEngine.Rendering.Lighting.Light2DRenderer>();
            if (light != null
                && ImGuiNET.ImGui.CollapsingHeader("光照###render_light", ImGuiTreeNodeFlags.DefaultOpen))
            {
                ImGuiNET.ImGui.Indent();
                bool ambient = light.AmbientLightEnabled;
                if (ImGuiNET.ImGui.Checkbox("启用环境光", ref ambient))
                    light.AmbientLightEnabled = ambient;
                Microsoft.Xna.Framework.Color ambientColor = light.AmbientLightColor;
                var rgb = new System.Numerics.Vector3(ambientColor.R / 255f, ambientColor.G / 255f, ambientColor.B / 255f);
                if (ImGuiNET.ImGui.ColorEdit3("环境光颜色", ref rgb))
                    light.AmbientLightColor = new Microsoft.Xna.Framework.Color(rgb.X, rgb.Y, rgb.Z, 1f);

                float pseudo = light.PseudoNormalStrength;
                if (ImGuiNET.ImGui.SliderFloat("伪法线强度", ref pseudo, 0f, 8f, "%.2f"))
                    light.PseudoNormalStrength = pseudo;

                string[] qualities = { "Soft", "Hard", "Disabled" };
                int quality = light.ShadowQuality switch
                {
                    StoneEngine.Rendering.Lighting.Shadows.ShadowQuality.Hard => 1,
                    StoneEngine.Rendering.Lighting.Shadows.ShadowQuality.Disabled => 2,
                    _ => 0,
                };
                if (ImGuiNET.ImGui.Combo("阴影质量", ref quality, qualities, qualities.Length))
                {
                    light.ShadowQuality = quality switch
                    {
                        1 => StoneEngine.Rendering.Lighting.Shadows.ShadowQuality.Hard,
                        2 => StoneEngine.Rendering.Lighting.Shadows.ShadowQuality.Disabled,
                        _ => StoneEngine.Rendering.Lighting.Shadows.ShadowQuality.Soft,
                    };
                }
                int dirDistance = light.DirectionalShadowDistance;
                if (ImGuiNET.ImGui.DragInt("平行光阴影距离(px)", ref dirDistance, 8f, 64, 2048))
                    light.DirectionalShadowDistance = dirDistance;
                ImGuiNET.ImGui.Unindent();
            }

            // ---------- ③ 后处理 ----------
            StoneEngine.Rendering.PostProcessing.PostProcessingRenderer? post =
                rm?.GetRenderer<StoneEngine.Rendering.PostProcessing.PostProcessingRenderer>();
            if (post != null
                && ImGuiNET.ImGui.CollapsingHeader("后处理###render_post", ImGuiTreeNodeFlags.DefaultOpen))
            {
                ImGuiNET.ImGui.Indent();
                if (post.Effects.Count == 0)
                    ImGuiNET.ImGui.TextDisabled("（无效果）");
                foreach (StoneEngine.Rendering.PostProcessing.PostProcessingEffect baseEffect in post.Effects.Ordered)
                {
                    bool enabled = baseEffect.Enabled;
                    if (ImGuiNET.ImGui.Checkbox($"{baseEffect.Name}##effect_{baseEffect.Name}", ref enabled))
                        baseEffect.Enabled = enabled;
                    ImGuiNET.ImGui.Indent();
                    if (baseEffect is StoneEngine.Rendering.PostProcessing.BloomEffect bloom)
                    {
                        float threshold = bloom.Threshold;
                        if (ImGuiNET.ImGui.SliderFloat($"阈值##{baseEffect.Name}", ref threshold, 0f, 2f, "%.2f"))
                            bloom.Threshold = threshold;
                        float intensity = bloom.Intensity;
                        if (ImGuiNET.ImGui.SliderFloat($"强度##{baseEffect.Name}", ref intensity, 0f, 3f, "%.2f"))
                            bloom.Intensity = intensity;
                        float radius = bloom.Radius;
                        if (ImGuiNET.ImGui.SliderFloat($"半径##{baseEffect.Name}", ref radius, 0.5f, 4f, "%.2f"))
                            bloom.Radius = radius;
                    }
                    else if (baseEffect is StoneEngine.Rendering.PostProcessing.ColorGradingEffect grade)
                    {
                        float contrast = grade.Contrast;
                        if (ImGuiNET.ImGui.SliderFloat($"对比度##{baseEffect.Name}", ref contrast, 0.5f, 2f, "%.2f"))
                            grade.Contrast = contrast;
                        float saturation = grade.Saturation;
                        if (ImGuiNET.ImGui.SliderFloat($"饱和度##{baseEffect.Name}", ref saturation, 0f, 2f, "%.2f"))
                            grade.Saturation = saturation;
                        float vignette = grade.Vignette;
                        if (ImGuiNET.ImGui.SliderFloat($"暗角##{baseEffect.Name}", ref vignette, 0f, 1f, "%.2f"))
                            grade.Vignette = vignette;
                    }
                    ImGuiNET.ImGui.Unindent();
                }
                ImGuiNET.ImGui.Unindent();
            }

            // ---------- ④ 精灵 / 文字 ----------
            if (ImGuiNET.ImGui.CollapsingHeader("精灵 / 文字###render_sprite"))
            {
                ImGuiNET.ImGui.Indent();
                int msaa = StoneEngine.Rendering.RenderManager.MultiSampleCount;
                if (ImGuiNET.ImGui.DragInt("多重采样(MSAA)", ref msaa, 1f, 0, 8))
                    StoneEngine.Rendering.RenderManager.MultiSampleCount = Math.Clamp(msaa, 0, 8);

                bool cull = StoneEngine.Rendering.FrustumCulling2D.Options.Enabled;
                if (ImGuiNET.ImGui.Checkbox("视锥剔除", ref cull))
                    StoneEngine.Rendering.FrustumCulling2D.Options.Enabled = cull;
                string[] modes = { "AABB", "OBB", "None" };
                int modeIndex = StoneEngine.Rendering.FrustumCulling2D.Options.Mode switch
                {
                    StoneEngine.Rendering.CullingMode.Aabb => 0,
                    StoneEngine.Rendering.CullingMode.Obb => 1,
                    _ => 2,
                };
                if (ImGuiNET.ImGui.Combo("剔除精度", ref modeIndex, modes, modes.Length))
                {
                    StoneEngine.Rendering.FrustumCulling2D.Options.Mode = modeIndex switch
                    {
                        0 => StoneEngine.Rendering.CullingMode.Aabb,
                        1 => StoneEngine.Rendering.CullingMode.Obb,
                        _ => StoneEngine.Rendering.CullingMode.None,
                    };
                }
                float padding = StoneEngine.Rendering.FrustumCulling2D.Options.PaddingPixels;
                if (ImGuiNET.ImGui.DragFloat("剔除余量(px)", ref padding, 1f, 0f, 256f, "%.0f"))
                    StoneEngine.Rendering.FrustumCulling2D.Options.PaddingPixels = MathF.Max(0f, padding);
                ImGuiNET.ImGui.Unindent();
            }

            ImGuiNET.ImGui.Separator();
            if (_app.IsPlaying) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("保存渲染设置到工程"))
                _app.SaveRenderingSettingsToProject();
            if (_app.IsPlaying) ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("从工程重新读取"))
            {
                (project.Rendering ??= new StoneEngine.Core.RenderingSettingsSnapshot()).ApplyTo(s);
                _app.ShowToast("已从工程重新读取渲染设置", 2f);
            }
            // 引擎里的渲染组件（RenderManager / 各渲染器的 [SceneProperty]）并入本面板，避免两个"渲染"入口。
            if (renderTargets.Count > 0)
            {
                ImGuiNET.ImGui.Separator();
                foreach (EngineSettingsTarget target in renderTargets)
                {
                    string header = "渲染组件：" + DisplayName(target.Target.GetType()) + "###render_comp_" + target.Key;
                    if (!ImGuiNET.ImGui.CollapsingHeader(header)) continue;
                    ImGuiNET.ImGui.Indent();
                    DrawTarget(target, project.EngineSettings ??= new EngineSettings());
                    ImGuiNET.ImGui.Unindent();
                }
            }

        }

        /// <summary>
        /// 渲染分辨率 UI（task-20）：Native / Scale（0.25–4.0）/ FixedHeight（≥180，快捷 360p/540p/720p/1080p）。
        /// <para>
        /// 直接写 <see cref="StoneEngine.Core.RenderingSettings.Current"/>（与曝光/色彩设置同一约定）：
        /// <see cref="StoneEngine.EngineGame.GetRenderResolutionFor"/> 实时读取 ⇒ 下一帧世界 RT 生效；
        /// 「保存渲染设置到工程」/Ctrl+Alt+S/F5 快照经 <c>RenderingSettingsSnapshot.From</c> 自动带入 .smgproj/game.json。
        /// 只影响世界层（场景/后处理）；UI 仍按窗口原生像素后置绘制，不受渲染分辨率影响。
        /// </para>
        /// </summary>
        private void DrawRenderResolutionSection(StoneEngine.Core.RenderingSettings s)
        {
            if (!ImGuiNET.ImGui.CollapsingHeader("渲染分辨率###render_resolution", ImGuiTreeNodeFlags.DefaultOpen))
                return;
            ImGuiNET.ImGui.Indent();

            string mode = StoneEngine.Core.RenderResolutionMath.NormalizeMode(s.RenderResolutionMode);
            string[] modes = { "原生", "比例缩放", "固定高度" };
            int modeIndex = mode == StoneEngine.Core.RenderResolutionMath.ModeScale ? 1
                : mode == StoneEngine.Core.RenderResolutionMath.ModeFixedHeight ? 2 : 0;
            if (ImGuiNET.ImGui.Combo("渲染分辨率模式", ref modeIndex, modes, modes.Length))
            {
                s.RenderResolutionMode = modeIndex == 1 ? StoneEngine.Core.RenderResolutionMath.ModeScale
                    : modeIndex == 2 ? StoneEngine.Core.RenderResolutionMath.ModeFixedHeight
                    : StoneEngine.Core.RenderResolutionMath.ModeNative;
                if (s.RenderResolutionMode == StoneEngine.Core.RenderResolutionMath.ModeFixedHeight
                    && StoneEngine.Core.RenderResolutionMath.NormalizeFixedHeight(s.RenderResolutionHeight) <= 0)
                    s.RenderResolutionHeight = 720;
                s.NormalizeRenderResolution();
                mode = s.RenderResolutionMode;
            }

            if (mode == StoneEngine.Core.RenderResolutionMath.ModeScale)
            {
                float scale = StoneEngine.Core.RenderResolutionMath.NormalizeScale(s.RenderResolutionScale);
                float percent = scale * 100f;
                if (ImGuiNET.ImGui.SliderFloat("渲染比例", ref percent,
                        StoneEngine.Core.RenderResolutionMath.MinScale * 100f,
                        StoneEngine.Core.RenderResolutionMath.MaxScale * 100f, "%.0f%%"))
                {
                    s.RenderResolutionScale = StoneEngine.Core.RenderResolutionMath.NormalizeScale(percent / 100f);
                    s.NormalizeRenderResolution();
                }
                foreach (float preset in new[] { 0.5f, 0.75f, 1f, 1.5f, 2f })
                {
                    ImGuiNET.ImGui.SameLine();
                    if (ImGuiNET.ImGui.SmallButton($"{preset * 100f:0}%##rr_scale_{preset:0.00}"))
                    {
                        s.RenderResolutionMode = StoneEngine.Core.RenderResolutionMath.ModeScale;
                        s.RenderResolutionScale = preset;
                        s.NormalizeRenderResolution();
                    }
                }
            }
            else if (mode == StoneEngine.Core.RenderResolutionMath.ModeFixedHeight)
            {
                int height = StoneEngine.Core.RenderResolutionMath.NormalizeFixedHeight(s.RenderResolutionHeight);
                if (height <= 0) height = 720;
                if (ImGuiNET.ImGui.DragInt("渲染高度(px)", ref height, 4f, 180, 4320))
                {
                    s.RenderResolutionHeight = Math.Clamp(height, StoneEngine.Core.RenderResolutionMath.MinFixedHeight, 4320);
                    s.NormalizeRenderResolution();
                }
                foreach (int preset in new[] { 360, 540, 720, 1080 })
                {
                    ImGuiNET.ImGui.SameLine();
                    if (ImGuiNET.ImGui.SmallButton($"{preset}p##rr_h_{preset}"))
                    {
                        s.RenderResolutionMode = StoneEngine.Core.RenderResolutionMath.ModeFixedHeight;
                        s.RenderResolutionHeight = preset;
                        s.NormalizeRenderResolution();
                    }
                }
            }

            // 仅保留一行紧凑运行值（数据而非提示文案）。
            StoneEngine.Core.Size2 surface = new(_app.VirtualResolution.Width, _app.VirtualResolution.Height);
            if (surface.Width <= 0 || surface.Height <= 0)
                surface = new StoneEngine.Core.Size2(1280, 720);
            StoneEngine.Core.Size2 render = _app.GetRenderResolutionFor(surface);
            float actualPercent = surface.Width > 0 ? render.Width * 100f / surface.Width : 100f;
            string status = $"世界 RT {render.Width}×{render.Height}（{actualPercent:0}%）";
            if (_app.ViewportTarget is { } vt && vt.Width > 0 && vt.Height > 0
                && (vt.Width != surface.Width || vt.Height != surface.Height))
            {
                StoneEngine.Core.Size2 viewRender = _app.GetRenderResolutionFor(
                    new StoneEngine.Core.Size2(vt.Width, vt.Height));
                status += $" · 视口 RT {viewRender.Width}×{viewRender.Height}";
            }
            ImGuiNET.ImGui.TextDisabled(status);
            ImGuiNET.ImGui.Unindent();
        }

        private void DrawTarget(EngineSettingsTarget target, EngineSettings settings)
        {
            ImGuiNET.ImGui.TextUnformatted(DisplayName(target.Target.GetType()));
            ImGuiNET.ImGui.Separator();

            foreach (var group in target.Properties
                         .GroupBy(p => string.IsNullOrWhiteSpace(p.Category) ? "常规" : p.Category)
                         .OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                string header = $"{group.Key}##grp_{target.Key}_{group.Key}";
                if (!ImGuiNET.ImGui.CollapsingHeader(header, ImGuiTreeNodeFlags.DefaultOpen))
                    continue;

                ImGuiNET.ImGui.Indent();
                foreach (var info in group.OrderBy(p => p.Order).ThenBy(p => p.Name, StringComparer.Ordinal))
                    DrawProperty(target, settings, info);
                ImGuiNET.ImGui.Unindent();
            }

            if (target.Target is AudioSystem)
                DrawAudioPreview();
        }

        /// <summary>
        /// 分类音量预听：选一个已导入的音频剪辑，用 SFX/Music/Voice/UI 分类各播一次，
        /// 听到的就是「剪辑音量 × 分类音量 × 主音量」的实际结果。
        /// 编辑态若音频系统未初始化则只提示，不抛异常。
        /// </summary>
        private void DrawAudioPreview()
        {
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.TextUnformatted("分类音量预听");
            var clips = _app.Catalog.AudioClips;
            if (clips.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("无音频剪辑");
                return;
            }

            var labels = clips.Select(c => c.DisplayName).ToArray();
            int selected = Array.FindIndex(clips.ToArray(), c =>
                string.Equals(c.Name, _previewAudioClip, StringComparison.Ordinal));
            if (selected < 0) selected = 0;
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.Combo("##audio_preview_clip", ref selected, labels, labels.Length))
                _previewAudioClip = clips[selected].Name;

            string clipName = _previewAudioClip ?? clips[selected].Name;
            _previewAudioClip = clipName;

            if (ImGuiNET.ImGui.Button("SFX 试听")) PreviewAudio(clipName, AudioCategoryName.SFX);
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("Music 试听")) PreviewAudio(clipName, AudioCategoryName.Music);
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("Voice 试听")) PreviewAudio(clipName, AudioCategoryName.Voice);
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("UI 试听")) PreviewAudio(clipName, AudioCategoryName.UI);

            if (!string.IsNullOrEmpty(_previewAudioMessage))
                ImGuiNET.ImGui.TextDisabled(_previewAudioMessage);
        }

        private void PreviewAudio(string clipName, AudioCategoryName category)
        {
            AudioSystem? system = StoneEngine.Audio.Audio.System;
            if (system == null)
            {
                _previewAudioMessage = "音频系统未初始化（先 F6 预览或 F5 运行一次）。";
                return;
            }

            var entry = _app.Catalog.AudioClips.FirstOrDefault(a =>
                string.Equals(a.Name, clipName, StringComparison.Ordinal));
            if (entry == null)
            {
                _previewAudioMessage = $"找不到剪辑《{clipName}》。";
                return;
            }

            try
            {
                if (system.GetClip(clipName) == null)
                    system.RegisterClip(clipName, entry.Uri);
                system.PlayByName(clipName, category, 1f, 0f, 0f, false);
                _previewAudioMessage = $"{category}：{entry.DisplayName} @ {system.GetVolume(category):0.00}";
            }
            catch (Exception ex)
            {
                _previewAudioMessage = $"试听失败：{ex.GetType().Name}: {ex.Message}";
            }
        }

        private void DrawProperty(EngineSettingsTarget target, EngineSettings settings, ScenePropertyInfo info)
        {
            string id = $"##engine_{target.Key}_{info.Name}";
            bool writable = info.CanWriteEffective;
            if (!writable) ImGuiNET.ImGui.BeginDisabled();

            object? current = ResolveValue(target, settings, info);
            Type type = Nullable.GetUnderlyingType(info.PropertyType) ?? info.PropertyType;

            ImGuiNET.ImGui.TextUnformatted(info.Label);
            ImGuiNET.ImGui.SetNextItemWidth(-1f);

            object? newValue = null;
            bool changed = false;

            if (type == typeof(bool))
            {
                bool v = current is bool b && b;
                if (writable && ImGuiNET.ImGui.Checkbox(id, ref v)) { newValue = v; changed = true; }
                else if (!writable) ImGuiNET.ImGui.TextUnformatted(v ? "true" : "false");
            }
            else if (type == typeof(int))
            {
                int v = current is int i ? i : 0;
                if (writable && ImGuiNET.ImGui.DragInt(id, ref v, 1f, (int)info.Min, (int)info.Max))
                {
                    newValue = v;
                    changed = true;
                }
                else if (!writable)
                {
                    ImGuiNET.ImGui.TextUnformatted(v.ToString());
                }
            }
            else if (type == typeof(float))
            {
                float v = current is float f ? f : 0f;
                float step = info.Step > 0 ? (float)info.Step : 0.01f;
                if (writable && ImGuiNET.ImGui.DragFloat(id, ref v, step, (float)info.Min, (float)info.Max, "%.3f"))
                {
                    newValue = v;
                    changed = true;
                }
                else if (!writable)
                {
                    ImGuiNET.ImGui.TextUnformatted(v.ToString("0.###"));
                }
            }
            else if (type == typeof(double))
            {
                double v = current is double d ? d : 0.0;
                double step = info.Step > 0 ? info.Step : 0.01;
                if (writable && ImGuiNET.ImGui.InputDouble(id, ref v, step, 0d, "%.6f"))
                {
                    newValue = v;
                    changed = true;
                }
                else if (!writable)
                {
                    ImGuiNET.ImGui.TextUnformatted(v.ToString("0.######"));
                }
            }
            else if (type == typeof(string))
            {
                string v = current as string ?? string.Empty;
                if (writable && ImGuiNET.ImGui.InputText(id, ref v, 512)) { newValue = v; changed = true; }
                else if (!writable) ImGuiNET.ImGui.TextUnformatted(v);
            }
            else if (type.IsEnum)
            {
                string[] names = Enum.GetNames(type);
                int index = Math.Max(0, Array.IndexOf(names, current?.ToString() ?? string.Empty));
                if (writable && ImGuiNET.ImGui.Combo(id, ref index, names, names.Length))
                {
                    newValue = Enum.Parse(type, names[index]);
                    changed = true;
                }
                else if (!writable)
                {
                    ImGuiNET.ImGui.TextUnformatted(current?.ToString() ?? "（空）");
                }
            }
            else if (type == typeof(Vector2))
            {
                Vector2 v = current is Vector2 vec ? vec : Vector2.Zero;
                var nv = new System.Numerics.Vector2(v.X, v.Y);
                if (writable && ImGuiNET.ImGui.DragFloat2(id, ref nv, 0.1f))
                {
                    newValue = new Vector2(nv.X, nv.Y);
                    changed = true;
                }
                else if (!writable)
                {
                    ImGuiNET.ImGui.TextUnformatted($"{v.X:0.###}, {v.Y:0.###}");
                }
            }
            else if (type == typeof(Vector3))
            {
                Vector3 v = current is Vector3 vec ? vec : Vector3.Zero;
                var nv = new System.Numerics.Vector3(v.X, v.Y, v.Z);
                if (writable && ImGuiNET.ImGui.DragFloat3(id, ref nv, 0.1f))
                {
                    newValue = new Vector3(nv.X, nv.Y, nv.Z);
                    changed = true;
                }
                else if (!writable)
                {
                    ImGuiNET.ImGui.TextUnformatted($"{v.X:0.###}, {v.Y:0.###}, {v.Z:0.###}");
                }
            }
            else if (type == typeof(XnaColor))
            {
                XnaColor v = current is XnaColor c ? c : XnaColor.White;
                var nv = new System.Numerics.Vector4(v.R / 255f, v.G / 255f, v.B / 255f, v.A / 255f);
                if (writable && ImGuiNET.ImGui.ColorEdit4(id, ref nv))
                {
                    newValue = new XnaColor(nv.X, nv.Y, nv.Z, nv.W);
                    changed = true;
                }
                else if (!writable)
                {
                    ImGuiNET.ImGui.TextUnformatted($"#{v.R:X2}{v.G:X2}{v.B:X2}{v.A:X2}");
                }
            }
            else if (type == typeof(XnaRectangle))
            {
                XnaRectangle v = current is XnaRectangle r ? r : XnaRectangle.Empty;
                if (writable)
                {
                    int x = v.X, y = v.Y, w = v.Width, h = v.Height;
                    if (ImGuiNET.ImGui.DragInt(id + "x", ref x)) { v.X = x; newValue = v; changed = true; }
                    if (ImGuiNET.ImGui.DragInt(id + "y", ref y)) { v.Y = y; newValue = v; changed = true; }
                    if (ImGuiNET.ImGui.DragInt(id + "w", ref w)) { v.Width = w; newValue = v; changed = true; }
                    if (ImGuiNET.ImGui.DragInt(id + "h", ref h)) { v.Height = h; newValue = v; changed = true; }
                }
                else
                {
                    ImGuiNET.ImGui.TextUnformatted($"{v.X},{v.Y},{v.Width},{v.Height}");
                }
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled($"（不支持编辑的类型：{type.Name}）");
            }

            if (!writable) ImGuiNET.ImGui.EndDisabled();

            if (changed && newValue != null)
            {
                if (EngineSettingsApplier.Set(settings, target.Key, info, newValue))
                    _app.ApplyEngineSettingLive(target.Target, info, newValue);
                else
                    DebugLog.Warn($"[引擎设置] 无法写入 {target.Key}.{info.Name}（类型 {type.Name}）");
            }
        }

        private object? ResolveValue(EngineSettingsTarget target, EngineSettings settings, ScenePropertyInfo info)
        {
            if (EngineSettingsApplier.TryGet(settings, target.Key, info, out object? stored)) return stored;
            if (EngineSettingsApplier.TryGet(_app.EngineDefaults, target.Key, info, out object? fallback)) return fallback;
            return ScenePropertyReflection.GetValue(target.Target, info);
        }

        private static string DisplayName(Type type)
        {
            string full = type.FullName ?? type.Name;
            return full switch
            {
                "StoneEngine.SceneManager" => "场景管理器",
                "StoneEngine.Physics.PhysicsController" => "物理",
                "StoneEngine.Audio.AudioSystem" => "音频",
                "StoneEngine.Particles.ParticleWorld" => "粒子总系统",
                "StoneEngine.InputPipeline" => "输入",
                "StoneEngine.Script.ScriptManager" => "脚本",
                "StoneEngine.Rendering.RenderManager" => "渲染",
                _ => type.Name,
            };
        }
    }
}
