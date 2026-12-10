using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using StoneEngine.Core;
using StoneEngine.Editor.Data;
using StoneEngine.Rendering.PostProcessing;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 后处理面板：编辑工程级后处理链 —— 内置 Bloom / Color Grading + 自定义 .ppef。
    /// <para>
    /// 每个效果卡片分两列：左列固定放「启用 / 顺序 / 移除」，右列以检查器属性列表形式放参数；
    /// 参数标签固定宽度、控件固定宽度，不再横向拉满。顶部操作按钮固定在右上角。
    /// </para>
    /// </summary>
    public sealed class PostProcessingPanel
    {
        private const float MinWindowWidth = 420f;
        private const float MinWindowHeight = 480f;
        private const float CardControlColumnWidth = 108f;
        private const float PropertyLabelWidth = 82f;
        private const float PropertyValueWidth = 126f;

        private readonly EditorApp _app;
        private bool _open;
        private bool _defaultSizeApplied;

        /// <summary>
        /// 未落盘改动标记。<b>状态存在 <see cref="EditorApp.PostProcessingDirty"/></b>：
        /// 保存工程可能来自菜单/快捷键/其它面板，必须由保存方清零，不能靠本面板每帧回写
        /// （面板停靠成非激活 Tab 时 Draw 会提前 return，改动会静默留在内存里）。
        /// </summary>
        private bool _capturePending;

        private bool Dirty
        {
            get => _app.PostProcessingDirty;
            set
            {
                _app.PostProcessingDirty = value;
                // 改动当帧标记一次回写，避免"每帧都 Capture"（那等于每帧重建整套 JsonElement 字典）。
                _capturePending = value;
            }
        }

        /// <summary>自检专用：把面板压到停靠窄宽（240px）验证 compact 分支。</summary>
        internal bool SelfCheckCompactLayout;
        private int _addAssetIndex;
        private float _propertyValueWidth = PropertyValueWidth;
        private bool _compactProperty;

        public PostProcessingPanel(EditorApp app)
        {
            _app = app;
        }

        /// <summary>窗口是否仍打开（供 EditorUi 同步菜单勾选）。</summary>
        public bool IsOpen => _open;

        /// <summary>打开面板。</summary>
        public void Open()
        {
            _open = true;
            _defaultSizeApplied = false;
        }

        /// <summary>关闭面板。</summary>
        public void Close() => _open = false;

        public void Draw()
        {
            if (!_open) return;

            if (SelfCheckCompactLayout && _app.IsSelfCheck)
            {
                ImGuiNET.ImGui.SetNextWindowSize(new Vector2(240f, 640f), ImGuiNET.ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowSizeConstraints(new Vector2(200f, 400f),
                    new Vector2(260f, 800f));
            }
            else if (!_defaultSizeApplied)
            {
                // 旧版 imgui.ini 可能记住紧凑尺寸；每个会话首次打开给新排版一个合适的窄画布。
                ImGuiNET.ImGui.SetNextWindowSize(new Vector2(480f, 640f), ImGuiNET.ImGuiCond.Always);
                _defaultSizeApplied = true;
            }
            if (!SelfCheckCompactLayout || !_app.IsSelfCheck)
            {
                ImGuiNET.ImGui.SetNextWindowSizeConstraints(
                    new Vector2(MinWindowWidth, MinWindowHeight),
                    new Vector2(float.MaxValue, float.MaxValue));
            }
            ImGuiNET.ImGui.PushStyleVar(ImGuiNET.ImGuiStyleVar.WindowPadding, new Vector2(12f, 12f));
            ImGuiNET.ImGui.PushStyleVar(ImGuiNET.ImGuiStyleVar.ItemSpacing, new Vector2(8f, 7f));

            bool open = ImGuiNET.ImGui.Begin("后处理###PostProcessing", ref _open);
            try
            {
                if (!open) return;

                var effects = _app.PostProcessingEffects;
                if (effects == null)
                {
                    ImGuiNET.ImGui.TextDisabled("渲染器未就绪");
                    return;
                }

                DrawHeader(effects);
                DrawBuiltInCards(effects);
                DrawCustomCards(effects);

                // 本帧有改动 → 回写一次到内存中的工程配置（SaveProject 落盘时还会再捕获一次兜底）。
                if (_capturePending)
                {
                    _capturePending = false;
                    _app.CaptureProjectPostProcessing();
                }
            }
            finally
            {
                ImGuiNET.ImGui.End();
                ImGuiNET.ImGui.PopStyleVar(2);
            }
        }

        /// <summary>顶部：左侧标题/状态，右侧固定两个操作按钮，整体右对齐。</summary>
        private void DrawHeader(PostProcessingEffectCollection effects)
        {
            int customCount = effects.Ordered.OfType<PpefEffect>().Count();
            float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
            if (avail < 360f)
            {
                ImGuiNET.ImGui.Text("后处理链");
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled($"内置 2 · 自定义 {customCount}");
                if (ImGuiNET.ImGui.Button("渲染诊断(5帧)"))
                {
                    // 打印 5 帧内每层图层的 input/output/toScreen 以及最终 blit 的尺寸
                    StoneEngine.Rendering.RenderManager.GeometryDebugFrames = 5;
                    StoneEngine.Core.DebugLog.Info("[诊断] 已开启渲染链诊断 5 帧（看控制台 [RMDraw]/[RMBlit]）");
                }
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled("视口实时预览");
                if (Dirty)
                    ImGuiNET.ImGui.TextColored(new Vector4(0.95f, 0.72f, 0.32f, 1f), "有未保存修改");
                else
                    ImGuiNET.ImGui.TextDisabled("已同步");
                ImGuiNET.ImGui.Spacing();
                float buttonWidth = Math.Clamp((avail - 8f) * 0.5f, 64f, 96f);
                float totalWidth = buttonWidth * 2f + 8f;
                ImGuiNET.ImGui.SetCursorPosX(
                    ImGuiNET.ImGui.GetCursorPosX() + Math.Max(0f, avail - totalWidth));
                if (ImGuiNET.ImGui.Button("刷新资产", new Vector2(buttonWidth, 0f)))
                {
                    _app.CaptureProjectPostProcessing();
                    _app.RefreshCatalog();
                    _app.ApplyProjectPostProcessing();
                    Dirty = false;
                }
                ImGuiNET.ImGui.SameLine();
                if (_app.IsPlaying) ImGuiNET.ImGui.BeginDisabled();
                if (ImGuiNET.ImGui.Button("保存到工程", new Vector2(buttonWidth, 0f)))
                {
                    _app.CaptureProjectPostProcessing();
                    _app.SaveProject();
                    Dirty = false;
                }
                if (_app.IsPlaying) ImGuiNET.ImGui.EndDisabled();
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.Spacing();
                return;
            }

            const ImGuiNET.ImGuiTableFlags flags = ImGuiNET.ImGuiTableFlags.SizingFixedFit
                | ImGuiNET.ImGuiTableFlags.PadOuterX;
            if (!ImGuiNET.ImGui.BeginTable("##pp_header", 2, flags)) return;
            try
            {
                ImGuiNET.ImGui.TableSetupColumn("##title", ImGuiNET.ImGuiTableColumnFlags.WidthStretch);
                ImGuiNET.ImGui.TableSetupColumn("##actions", ImGuiNET.ImGuiTableColumnFlags.WidthFixed, 192f);
                ImGuiNET.ImGui.TableNextRow();

                ImGuiNET.ImGui.TableNextColumn();
                ImGuiNET.ImGui.Text("后处理链");
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled($"内置 2 · 自定义 {customCount}");
                ImGuiNET.ImGui.TextDisabled("视口实时预览");
                if (Dirty)
                    ImGuiNET.ImGui.TextColored(new Vector4(0.95f, 0.72f, 0.32f, 1f), "有未保存修改");
                else
                    ImGuiNET.ImGui.TextDisabled("已同步");

                ImGuiNET.ImGui.TableNextColumn();
                if (ImGuiNET.ImGui.Button("刷新资产", new Vector2(84f, 0f)))
                {
                    _app.CaptureProjectPostProcessing();
                    _app.RefreshCatalog();
                    _app.ApplyProjectPostProcessing();
                    Dirty = false;
                }
                ImGuiNET.ImGui.SameLine();
                if (_app.IsPlaying) ImGuiNET.ImGui.BeginDisabled();
                if (ImGuiNET.ImGui.Button("保存到工程", new Vector2(96f, 0f)))
                {
                    _app.CaptureProjectPostProcessing();
                    _app.SaveProject();
                    Dirty = false;
                }
                if (_app.IsPlaying) ImGuiNET.ImGui.EndDisabled();
            }
            finally { ImGuiNET.ImGui.EndTable(); }

            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawBuiltInCards(PostProcessingEffectCollection effects)
        {
            ImGuiNET.ImGui.TextDisabled("内置效果");
            ImGuiNET.ImGui.Spacing();
            DrawBloomCard(effects);
            DrawGradeCard(effects);
        }

        private void DrawBloomCard(PostProcessingEffectCollection effects)
        {
            if (IsCompactLayout())
            {
                DrawBloomCardCompact(effects);
                return;
            }
            var bloom = PostProcessingEffectCollection.Bloom;
            const ImGuiNET.ImGuiTableFlags flags = ImGuiNET.ImGuiTableFlags.SizingFixedFit
                | ImGuiNET.ImGuiTableFlags.BordersInnerV | ImGuiNET.ImGuiTableFlags.PadOuterX;
            if (!ImGuiNET.ImGui.BeginTable("##bloom_card", 2, flags)) return;
            try
            {
                SetupCardColumns();
                ImGuiNET.ImGui.TableNextRow();
                ImGuiNET.ImGui.TableNextColumn();

                bool enabled = bloom.Enabled;
                if (ImGuiNET.ImGui.Checkbox("启用##bloom", ref enabled))
                {
                    bloom.Enabled = enabled;
                    Dirty = true;
                }
                ImGuiNET.ImGui.TextDisabled("顺序");
                int order = bloom.Order;
                ImGuiNET.ImGui.SetNextItemWidth(64f);
                if (ImGuiNET.ImGui.DragInt("##bloom_order", ref order, 1f, -9999, 9999))
                {
                    bloom.Order = order;
                    effects.InvalidateOrder();
                    Dirty = true;
                }

                ImGuiNET.ImGui.TableNextColumn();
                ImGuiNET.ImGui.Text("Bloom");
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled("内置");
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.Dummy(new Vector2(0f, 3f));

                if (BeginPropertyTable("##bloom_props", compact: false))
                {
                    try
                    {
                        DrawComboProperty("质量", "##bloom_quality", (int)bloom.Quality,
                            new[] { "Off", "Low", "Medium", "High" },
                            v =>
                            {
                                bloom.Quality = (PostProcessingQuality)Math.Clamp(v, 0, 3);
                                Dirty = true;
                            });
                        DrawFloatProperty("阈值", "##bloom_threshold", bloom.Threshold, 0.01f, 0f, 1f,
                            v => { bloom.Threshold = v; Dirty = true; });
                        DrawFloatProperty("强度", "##bloom_intensity", bloom.Intensity, 0.01f, 0f, 4f,
                            v => { bloom.Intensity = v; Dirty = true; });
                        DrawFloatProperty("半径", "##bloom_radius", bloom.Radius, 0.01f, 0f, 8f,
                            v => { bloom.Radius = v; Dirty = true; });
                    }
                    finally { ImGuiNET.ImGui.EndTable(); }
                }
            }
            finally { ImGuiNET.ImGui.EndTable(); }

            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawGradeCard(PostProcessingEffectCollection effects)
        {
            if (IsCompactLayout())
            {
                DrawGradeCardCompact(effects);
                return;
            }
            var grade = PostProcessingEffectCollection.ColorGrading;
            const ImGuiNET.ImGuiTableFlags flags = ImGuiNET.ImGuiTableFlags.SizingFixedFit
                | ImGuiNET.ImGuiTableFlags.BordersInnerV | ImGuiNET.ImGuiTableFlags.PadOuterX;
            if (!ImGuiNET.ImGui.BeginTable("##grade_card", 2, flags)) return;
            try
            {
                SetupCardColumns();
                ImGuiNET.ImGui.TableNextRow();
                ImGuiNET.ImGui.TableNextColumn();

                bool enabled = grade.Enabled;
                if (ImGuiNET.ImGui.Checkbox("启用##grade", ref enabled))
                {
                    grade.Enabled = enabled;
                    Dirty = true;
                }
                ImGuiNET.ImGui.TextDisabled("顺序");
                int order = grade.Order;
                ImGuiNET.ImGui.SetNextItemWidth(64f);
                if (ImGuiNET.ImGui.DragInt("##grade_order", ref order, 1f, -9999, 9999))
                {
                    grade.Order = order;
                    effects.InvalidateOrder();
                    Dirty = true;
                }

                ImGuiNET.ImGui.TableNextColumn();
                ImGuiNET.ImGui.Text("Color Grading");
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled("内置");
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.Dummy(new Vector2(0f, 3f));

                if (BeginPropertyTable("##grade_props", compact: false))
                {
                    try
                    {
                        DrawFloatProperty("曝光", "##grade_exposure", grade.Exposure, 0.01f, 0f, 8f,
                            v => { grade.Exposure = v; Dirty = true; });
                        DrawFloatProperty("对比度", "##grade_contrast", grade.Contrast, 0.01f, 0f, 4f,
                            v => { grade.Contrast = v; Dirty = true; });
                        DrawFloatProperty("饱和度", "##grade_saturation", grade.Saturation, 0.01f, 0f, 4f,
                            v => { grade.Saturation = v; Dirty = true; });
                        DrawFloatProperty("暗角", "##grade_vignette", grade.Vignette, 0.01f, 0f, 1f,
                            v => { grade.Vignette = v; Dirty = true; });
                        DrawColorProperty("色调", "##grade_tint", grade.TintColor,
                            c => { grade.TintColor = c; Dirty = true; });
                    }
                    finally { ImGuiNET.ImGui.EndTable(); }
                }
            }
            finally { ImGuiNET.ImGui.EndTable(); }

            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawCustomCards(PostProcessingEffectCollection effects)
        {
            var custom = effects.Ordered.OfType<PpefEffect>().ToList();
            ImGuiNET.ImGui.TextDisabled($"自定义效果  ({custom.Count})");
            ImGuiNET.ImGui.Spacing();

            for (int i = 0; i < custom.Count; i++)
            {
                ImGuiNET.ImGui.PushID("ppef_" + i);
                try
                {
                    if (DrawCustomCard(effects, custom[i], out bool removed) && removed)
                        return;
                }
                finally { ImGuiNET.ImGui.PopID(); }
            }

            DrawAddPpefRow(effects);
        }

        private bool DrawCustomCard(PostProcessingEffectCollection effects, PpefEffect effect, out bool removed)
        {
            if (IsCompactLayout())
                return DrawCustomCardCompact(effects, effect, out removed);

            removed = false;
            const ImGuiNET.ImGuiTableFlags flags = ImGuiNET.ImGuiTableFlags.SizingFixedFit
                | ImGuiNET.ImGuiTableFlags.BordersInnerV | ImGuiNET.ImGuiTableFlags.PadOuterX;
            if (!ImGuiNET.ImGui.BeginTable("##custom_card", 2, flags)) return false;
            try
            {
                SetupCardColumns();
                ImGuiNET.ImGui.TableNextRow();
                ImGuiNET.ImGui.TableNextColumn();

                bool enabled = effect.Enabled;
                if (ImGuiNET.ImGui.Checkbox("启用##custom", ref enabled))
                {
                    effect.Enabled = enabled;
                    Dirty = true;
                }
                ImGuiNET.ImGui.TextDisabled("顺序");
                int order = effect.Order;
                ImGuiNET.ImGui.SetNextItemWidth(64f);
                if (ImGuiNET.ImGui.DragInt("##custom_order", ref order, 1f, -9999, 9999))
                {
                    effect.Order = order;
                    effects.InvalidateOrder();
                    Dirty = true;
                }
                ImGuiNET.ImGui.Spacing();
                if (ImGuiNET.ImGui.Button("移除", new Vector2(72f, 0f)))
                {
                    effects.Remove(effect);
                    effect.Dispose();
                    effects.InvalidateOrder();
                    Dirty = true;
                    removed = true;
                }

                ImGuiNET.ImGui.TableNextColumn();
                ImGuiNET.ImGui.Text(effect.Name);
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled("自定义");
                if (!string.IsNullOrWhiteSpace(effect.AssetName))
                    ImGuiNET.ImGui.TextDisabled(effect.AssetName);
                if (!string.IsNullOrEmpty(effect.LoadError))
                    ImGuiNET.ImGui.TextColored(new Vector4(1f, 0.55f, 0.3f, 1f), effect.LoadError);
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.Dummy(new Vector2(0f, 3f));

                if (effect.Parameters.Count > 0)
                    DrawPpefPropertyList(effect, compact: false);
            }
            finally { ImGuiNET.ImGui.EndTable(); }

            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Spacing();
            return true;
        }

        private void DrawPpefPropertyList(PpefEffect effect, bool compact)
        {
            if (!BeginPropertyTable("##ppef_props", compact)) return;
            try
            {
                foreach (var parameter in effect.Parameters)
                    DrawPpefProperty(effect, parameter);
            }
            finally { ImGuiNET.ImGui.EndTable(); }
        }

        private void DrawPpefProperty(PpefEffect effect, PpefParameter parameter)
        {
            effect.Values.TryGetValue(parameter.Name, out object? current);
            current ??= parameter.DefaultValue;

            ImGuiNET.ImGui.TableNextRow();
            ImGuiNET.ImGui.TableNextColumn();
            ImGuiNET.ImGui.TextDisabled(parameter.Name);
            ImGuiNET.ImGui.TableNextColumn();

            bool changed = false;
            switch (parameter.Type)
            {
                case PpefParameterType.Float:
                {
                    float value = current is float f ? f : 0f;
                    ImGuiNET.ImGui.SetNextItemWidth(_propertyValueWidth);
                    changed = ImGuiNET.ImGui.DragFloat("##v", ref value, 0.01f);
                    if (changed) effect.SetParameter(parameter.Name, value);
                    break;
                }
                case PpefParameterType.Int:
                {
                    int value = current is int i ? i : 0;
                    ImGuiNET.ImGui.SetNextItemWidth(_propertyValueWidth);
                    changed = ImGuiNET.ImGui.DragInt("##v", ref value, 1f);
                    if (changed) effect.SetParameter(parameter.Name, value);
                    break;
                }
                case PpefParameterType.Bool:
                {
                    bool value = current is bool b && b;
                    changed = ImGuiNET.ImGui.Checkbox("##v", ref value);
                    if (changed) effect.SetParameter(parameter.Name, value);
                    break;
                }
                case PpefParameterType.Vector2:
                {
                    var value = current is XnaVector2 v ? new Vector2(v.X, v.Y) : Vector2.Zero;
                    ImGuiNET.ImGui.SetNextItemWidth(ComplexValueWidth());
                    changed = ImGuiNET.ImGui.DragFloat2("##v", ref value, 0.01f);
                    if (changed) effect.SetParameter(parameter.Name, new XnaVector2(value.X, value.Y));
                    break;
                }
                case PpefParameterType.Vector3:
                {
                    var value = current is XnaVector3 v ? new Vector3(v.X, v.Y, v.Z) : Vector3.Zero;
                    ImGuiNET.ImGui.SetNextItemWidth(ComplexValueWidth());
                    changed = ImGuiNET.ImGui.DragFloat3("##v", ref value, 0.01f);
                    if (changed) effect.SetParameter(parameter.Name, new XnaVector3(value.X, value.Y, value.Z));
                    break;
                }
                case PpefParameterType.Vector4:
                {
                    var value = current is XnaVector4 v ? new Vector4(v.X, v.Y, v.Z, v.W) : Vector4.Zero;
                    ImGuiNET.ImGui.SetNextItemWidth(ComplexValueWidth());
                    changed = ImGuiNET.ImGui.DragFloat4("##v", ref value, 0.01f);
                    if (changed) effect.SetParameter(parameter.Name, new XnaVector4(value.X, value.Y, value.Z, value.W));
                    break;
                }
                case PpefParameterType.Color:
                {
                    var value = current is XnaColor c
                        ? new Vector4(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f)
                        : Vector4.One;
                    ImGuiNET.ImGui.SetNextItemWidth(ComplexValueWidth());
                    changed = ImGuiNET.ImGui.ColorEdit4("##v", ref value);
                    if (changed) effect.SetParameter(parameter.Name, new XnaColor(value.X, value.Y, value.Z, value.W));
                    break;
                }
                case PpefParameterType.Texture:
                {
                    string text = current as string ?? string.Empty;
                    ImGuiNET.ImGui.SetNextItemWidth(ComplexValueWidth());
                    changed = ImGuiNET.ImGui.InputText("##v", ref text, 256);
                    if (changed) effect.SetParameter(parameter.Name, text);
                    break;
                }
            }
            if (changed) Dirty = true;
        }

        private static bool IsCompactLayout()
            => ImGuiNET.ImGui.GetContentRegionAvail().X < 360f;

        /// <summary>停靠/窄面板：不显示左控制列，启用/顺序收到卡片顶部一行，参数仍为属性列表。</summary>
        private void DrawBloomCardCompact(PostProcessingEffectCollection effects)
        {
            var bloom = PostProcessingEffectCollection.Bloom;
            bool enabled = bloom.Enabled;
            if (ImGuiNET.ImGui.Checkbox("启用##bloom_c", ref enabled))
            {
                bloom.Enabled = enabled;
                Dirty = true;
            }
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("顺序");
            ImGuiNET.ImGui.SameLine();
            int order = bloom.Order;
            ImGuiNET.ImGui.SetNextItemWidth(58f);
            if (ImGuiNET.ImGui.DragInt("##bloom_order_c", ref order, 1f, -9999, 9999))
            {
                bloom.Order = order;
                effects.InvalidateOrder();
                Dirty = true;
            }

            ImGuiNET.ImGui.Text("Bloom");
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("内置");
            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.Dummy(new Vector2(0f, 3f));

            if (BeginPropertyTable("##bloom_props_c", compact: true))
            {
                try
                {
                    DrawComboProperty("质量", "##bloom_quality_c", (int)bloom.Quality,
                        new[] { "Off", "Low", "Medium", "High" },
                        v =>
                        {
                            bloom.Quality = (PostProcessingQuality)Math.Clamp(v, 0, 3);
                            Dirty = true;
                        });
                    DrawFloatProperty("阈值", "##bloom_threshold_c", bloom.Threshold, 0.01f, 0f, 1f,
                        v => { bloom.Threshold = v; Dirty = true; });
                    DrawFloatProperty("强度", "##bloom_intensity_c", bloom.Intensity, 0.01f, 0f, 4f,
                        v => { bloom.Intensity = v; Dirty = true; });
                    DrawFloatProperty("半径", "##bloom_radius_c", bloom.Radius, 0.01f, 0f, 8f,
                        v => { bloom.Radius = v; Dirty = true; });
                }
                finally { ImGuiNET.ImGui.EndTable(); }
            }

            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawGradeCardCompact(PostProcessingEffectCollection effects)
        {
            var grade = PostProcessingEffectCollection.ColorGrading;
            bool enabled = grade.Enabled;
            if (ImGuiNET.ImGui.Checkbox("启用##grade_c", ref enabled))
            {
                grade.Enabled = enabled;
                Dirty = true;
            }
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("顺序");
            ImGuiNET.ImGui.SameLine();
            int order = grade.Order;
            ImGuiNET.ImGui.SetNextItemWidth(58f);
            if (ImGuiNET.ImGui.DragInt("##grade_order_c", ref order, 1f, -9999, 9999))
            {
                grade.Order = order;
                effects.InvalidateOrder();
                Dirty = true;
            }

            ImGuiNET.ImGui.Text("Color Grading");
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("内置");
            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.Dummy(new Vector2(0f, 3f));

            if (BeginPropertyTable("##grade_props_c", compact: true))
            {
                try
                {
                    DrawFloatProperty("曝光", "##grade_exposure_c", grade.Exposure, 0.01f, 0f, 8f,
                        v => { grade.Exposure = v; Dirty = true; });
                    DrawFloatProperty("对比度", "##grade_contrast_c", grade.Contrast, 0.01f, 0f, 4f,
                        v => { grade.Contrast = v; Dirty = true; });
                    DrawFloatProperty("饱和度", "##grade_saturation_c", grade.Saturation, 0.01f, 0f, 4f,
                        v => { grade.Saturation = v; Dirty = true; });
                    DrawFloatProperty("暗角", "##grade_vignette_c", grade.Vignette, 0.01f, 0f, 1f,
                        v => { grade.Vignette = v; Dirty = true; });
                    DrawColorProperty("色调", "##grade_tint_c", grade.TintColor,
                        c => { grade.TintColor = c; Dirty = true; });
                }
                finally { ImGuiNET.ImGui.EndTable(); }
            }

            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Spacing();
        }

        private bool DrawCustomCardCompact(PostProcessingEffectCollection effects, PpefEffect effect, out bool removed)
        {
            removed = false;
            bool enabled = effect.Enabled;
            if (ImGuiNET.ImGui.Checkbox("启用##custom_c", ref enabled))
            {
                effect.Enabled = enabled;
                Dirty = true;
            }
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("顺序");
            ImGuiNET.ImGui.SameLine();
            int order = effect.Order;
            ImGuiNET.ImGui.SetNextItemWidth(58f);
            if (ImGuiNET.ImGui.DragInt("##custom_order_c", ref order, 1f, -9999, 9999))
            {
                effect.Order = order;
                effects.InvalidateOrder();
                Dirty = true;
            }

            ImGuiNET.ImGui.PushTextWrapPos(0f);
            ImGuiNET.ImGui.TextWrapped(effect.Name);
            ImGuiNET.ImGui.PopTextWrapPos();
            ImGuiNET.ImGui.TextDisabled("自定义");
            if (!string.IsNullOrWhiteSpace(effect.AssetName))
                ImGuiNET.ImGui.TextWrapped(effect.AssetName);
            if (!string.IsNullOrEmpty(effect.LoadError))
                ImGuiNET.ImGui.TextColored(new Vector4(1f, 0.55f, 0.3f, 1f), effect.LoadError);
            if (ImGuiNET.ImGui.Button("移除", new Vector2(72f, 0f)))
            {
                effects.Remove(effect);
                effect.Dispose();
                effects.InvalidateOrder();
                Dirty = true;
                removed = true;
                return true;
            }

            if (effect.Parameters.Count > 0)
            {
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.Dummy(new Vector2(0f, 3f));
                DrawPpefPropertyList(effect, compact: true);
            }
            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Spacing();
            return true;
        }

        private void DrawAddPpefRow(PostProcessingEffectCollection effects)
        {
            var assets = _app.Catalog?.PostProcessEffects ?? Array.Empty<AssetCatalog.AssetEntry>();
            if (assets.Count > 0)
            {
                var labels = assets.Select(a => a.DisplayName).ToArray();
                _addAssetIndex = Math.Clamp(_addAssetIndex, 0, labels.Length - 1);
                float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
                bool compact = avail < 300f;
                ImGuiNET.ImGui.SetNextItemWidth(compact ? avail : Math.Max(160f, avail - 116f));
                ImGuiNET.ImGui.Combo("##ppef_asset", ref _addAssetIndex, labels, labels.Length);
                if (!compact) ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("添加 .ppef", new Vector2(compact ? Math.Min(104f, avail) : 104f, 0f)))
                {
                    var entry = assets[_addAssetIndex];
                    var warnings = new List<string>();
                    var asset = PpefAsset.LoadFromFile(entry.Uri, entry.Name, warnings);
                    if (asset != null)
                    {
                        effects.Add(new PpefEffect(asset, entry.Name));
                        Dirty = true;
                    }
                    foreach (string w in warnings) StoneEngine.Core.DebugLog.Warn(w);
                }
            }
            else
            {
                ImGuiNET.ImGui.PushTextWrapPos(0f);
                ImGuiNET.ImGui.TextWrapped("Content 下没有 .ppef（新增效果文件后点「刷新资产」）");
                ImGuiNET.ImGui.PopTextWrapPos();
            }
        }

        private static void SetupCardColumns()
        {
            ImGuiNET.ImGui.TableSetupColumn("##controls",
                ImGuiNET.ImGuiTableColumnFlags.WidthFixed, CardControlColumnWidth);
            ImGuiNET.ImGui.TableSetupColumn("##body",
                ImGuiNET.ImGuiTableColumnFlags.WidthStretch);
        }

        private bool BeginPropertyTable(string id, bool compact)
        {
            float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
            _propertyValueWidth = compact
                ? Math.Clamp(avail - 72f, 64f, 126f)
                : PropertyValueWidth;
            _compactProperty = compact;
            const ImGuiNET.ImGuiTableFlags flags = ImGuiNET.ImGuiTableFlags.SizingFixedFit
                | ImGuiNET.ImGuiTableFlags.PadOuterX;
            if (!ImGuiNET.ImGui.BeginTable(id, 2, flags)) return false;
            ImGuiNET.ImGui.TableSetupColumn("##property",
                ImGuiNET.ImGuiTableColumnFlags.WidthFixed, compact ? 64f : PropertyLabelWidth);
            ImGuiNET.ImGui.TableSetupColumn("##value",
                ImGuiNET.ImGuiTableColumnFlags.WidthStretch);
            return true;
        }

        /// <summary>多分量控件仍固定宽度；停靠时随可用宽度收缩，但绝不铺满整行。</summary>
        private float ComplexValueWidth()
        {
            float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
            return _compactProperty
                ? Math.Clamp(avail - 8f, 88f, 140f)
                : Math.Clamp(avail - 8f, 160f, 220f);
        }

        private void DrawFloatProperty(string label, string id, float value, float step, float min, float max,
            Action<float> apply)
        {
            ImGuiNET.ImGui.TableNextRow();
            ImGuiNET.ImGui.TableNextColumn();
            ImGuiNET.ImGui.TextDisabled(label);
            ImGuiNET.ImGui.TableNextColumn();
            ImGuiNET.ImGui.SetNextItemWidth(_propertyValueWidth);
            if (ImGuiNET.ImGui.DragFloat(id, ref value, step, min, max)) apply(value);
        }

        private void DrawComboProperty(string label, string id, int index, string[] items, Action<int> apply)
        {
            ImGuiNET.ImGui.TableNextRow();
            ImGuiNET.ImGui.TableNextColumn();
            ImGuiNET.ImGui.TextDisabled(label);
            ImGuiNET.ImGui.TableNextColumn();
            ImGuiNET.ImGui.SetNextItemWidth(_propertyValueWidth);
            if (ImGuiNET.ImGui.Combo(id, ref index, items, items.Length)) apply(index);
        }

        private void DrawColorProperty(string label, string id, XnaColor color, Action<XnaColor> apply)
        {
            ImGuiNET.ImGui.TableNextRow();
            ImGuiNET.ImGui.TableNextColumn();
            ImGuiNET.ImGui.TextDisabled(label);
            ImGuiNET.ImGui.TableNextColumn();
            var value = new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);
            ImGuiNET.ImGui.SetNextItemWidth(ComplexValueWidth());
            if (ImGuiNET.ImGui.ColorEdit4(id, ref value))
                apply(new XnaColor(value.X, value.Y, value.Z, value.W));
        }
    }
}
