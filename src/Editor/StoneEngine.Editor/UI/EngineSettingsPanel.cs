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

            var targets = EngineSettingsApplier.Describe(_app);
            if (targets.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("当前引擎没有可配置的 EngineGame 组件。");
                return;
            }

            if (string.IsNullOrEmpty(_selectedKey) || targets.All(t => t.Key != _selectedKey))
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
            ImGuiNET.ImGui.EndChild();

            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.BeginChild("##engine_properties",
                new System.Numerics.Vector2(0f, height), ImGuiChildFlags.Borders);
            var selected = targets.First(t => t.Key == _selectedKey);
            DrawTarget(selected, settings);
            ImGuiNET.ImGui.EndChild();

            ImGuiNET.ImGui.Separator();
            // 运行期锁定保存。
            if (_app.IsPlaying) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("保存到工程")) _app.SaveProject();
            if (_app.IsPlaying) ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("应用工程保存值"))
            {
                var warnings = EngineSettingsApplier.Apply(_app, project.EngineSettings);
                foreach (string warning in warnings) DebugLog.Warn(warning);
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("恢复引擎默认"))
            {
                project.EngineSettings = _app.EngineDefaults.Clone();
                if (_app.IsPlaying)
                {
                    var warnings = EngineSettingsApplier.Apply(_app, project.EngineSettings);
                    foreach (string warning in warnings) DebugLog.Warn(warning);
                }
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("刷新")) _selectedKey = null;

            if (_app.IsPlaying)
            {
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.4f, 1f, 0.5f, 1f),
                    "预览运行中：修改会立即应用到当前预览；停止后恢复编辑态。");
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled("配置在 F6 预览 / F5 独立运行时生效；编辑器编辑态不会被修改。");
            }
        }

        private void DrawTarget(EngineSettingsTarget target, EngineSettings settings)
        {
            ImGuiNET.ImGui.TextUnformatted(DisplayName(target.Target.GetType()));
            ImGuiNET.ImGui.TextDisabled(target.Target.GetType().FullName);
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
                ImGuiNET.ImGui.TextDisabled("工程 Content 中没有音频剪辑（.wav/.ogg/.mp3）。");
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
            ImGuiNET.ImGui.TextDisabled("试听结果 = 剪辑音量 × 分类音量 × 主音量；音乐类走 MusicPlayer 时以音乐音量总线为准。");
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

            if (info.Name == "PixelsPerMeterValue")
                ImGuiNET.ImGui.TextDisabled("修改后需重新进入预览/运行。");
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
