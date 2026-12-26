using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StoneEngine.Editor.Gui;
using StoneEngine.Editor.UI.PropertyEditors;
using StoneEngine.GUI;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 组合实例的 per-instance 覆盖编辑（S2b）。
    /// <para>
    /// ★ 只编辑 <see cref="GuiNodeData.Overrides"/>；整份覆盖表通过 <see cref="GuiEditSession.EditOverrides"/>
    /// 入撤销栈（一条命令 = 一次编辑，Do/Undo 各存深拷贝）。
    /// </para>
    /// <para>
    /// ★ 编辑缓冲 <c>_ovDraft</c>：字段改动先写草稿，再整体写回实例 —— 这样「勾上覆盖但还没改值」
    /// 也能在撤销栈里表现为一步，而不是每敲一个字符一条记录（文本/数值在激活帧快照、失焦帧入栈）。
    /// </para>
    /// </summary>
    public sealed partial class GuiEditorPanel
    {
        private static readonly System.Numerics.Vector4 OverrideWarn = new(1f, 0.55f, 0.25f, 1f);

        private GuiNodeData? _ovOwner;
        private string _ovTarget = string.Empty;
        private GuiNodeOverride? _ovDraft;
        private List<GuiNodeOverride>? _ovBefore;
        private bool _ovPickerOpen;
        private GuiNodeData? _ovPickerOwner;
        private string _ovPickerSearch = string.Empty;
        private string _tplCacheName = string.Empty;
        private DateTime _tplCacheStamp;
        private GuiTreeAsset? _tplCache;

        // ==================================================================
        // 模板读取（按文件 mtime 缓存：.comc 一保存，下次展开就是新结构）
        // ==================================================================

        private GuiTreeAsset? GetTemplateAsset(string? controlName)
        {
            string canonical = GuiComposite.NormalizeTemplateName(controlName);
            if (canonical.Length == 0) return null;
            CompositeControlInfo? info = _app.FindCompositeControl(canonical);
            if (info == null) return null;
            DateTime stamp;
            try
            {
                stamp = File.GetLastWriteTimeUtc(info.Uri);
            }
            catch (Exception)
            {
                stamp = DateTime.MinValue;
            }
            if (_tplCache != null && _tplCacheName.Length > 0
                && string.Equals(_tplCacheName, canonical, StringComparison.OrdinalIgnoreCase)
                && _tplCacheStamp == stamp)
            {
                return _tplCache;
            }
            string? text = _app.ResolveCompositeControlText(canonical);
            if (string.IsNullOrWhiteSpace(text)) return null;
            GuiTreeAsset? asset = GuiTreeSerializer.FromJson(text!, null, GuiAssetKind.CompositeControl);
            _tplCache = asset;
            _tplCacheName = canonical;
            _tplCacheStamp = stamp;
            return asset;
        }

        /// <summary>按覆盖路径在模板里定位节点（路径语义与构建/扫描同一份：<see cref="GuiComposite.FindTemplateNode"/>）。</summary>
        private static GuiNodeData? FindTemplateTarget(GuiTreeAsset? asset, string path)
            => GuiComposite.FindTemplateNode(asset?.Root, path);

        // ==================================================================
        // 检查器：实例覆盖区
        // ==================================================================

        private void DrawOverrideSection(GuiNodeData node)
        {
            if (ImGuiNET.ImGui.CollapsingHeader("实例覆盖##gui_overrides", ImGuiNET.ImGuiTreeNodeFlags.DefaultOpen) == false)
                return;
            GuiTreeAsset? template = GetTemplateAsset(GuiComposite.GetTemplateName(node));
            if (template?.Root == null)
            {
                ImGuiNET.ImGui.TextColored(OverrideWarn,
                    "模板无法解析：不能编辑实例覆盖（先修复「组合控件」）。");
                return;
            }
            int count = node.Overrides?.Count ?? 0;
            ImGuiNET.ImGui.TextDisabled($"共 {count} 项 · 只存差异，模板更新对未覆盖项继续生效");

            int removeAt = -1;
            for (int i = 0; i < count; i++)
            {
                GuiNodeOverride patch = node.Overrides![i];
                ImGuiNET.ImGui.PushID("ovrow_" + i);
                bool active = ReferenceEquals(_ovOwner, node)
                              && string.Equals(_ovTarget, patch.Target, StringComparison.Ordinal);
                float width = Math.Max(120f, ImGuiNET.ImGui.GetContentRegionAvail().X - 56f);
                string label = patch.Target + "   " + SummarizeOverride(patch);
                if (patch.Removed == true) ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.Text, OverrideWarn);
                if (ImGuiNET.ImGui.Selectable(label, active, ImGuiNET.ImGuiSelectableFlags.None,
                        new System.Numerics.Vector2(width, 0f)))
                {
                    BeginOverrideEdit(node, patch.Target);
                }
                if (patch.Removed == true) ImGuiNET.ImGui.PopStyleColor();
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("移除")) removeAt = i;
                ImGuiNET.ImGui.PopID();
            }
            if (removeAt >= 0 && node.Overrides != null && removeAt < node.Overrides.Count)
            {
                string target = node.Overrides[removeAt].Target;
                _session.EditOverrides(node,
                    list => list.RemoveAll(p => string.Equals(p.Target, target, StringComparison.Ordinal)),
                    "移除覆盖 " + target);
                if (ReferenceEquals(_ovOwner, node)
                    && string.Equals(_ovTarget, target, StringComparison.Ordinal))
                {
                    _ovOwner = null;
                    _ovTarget = string.Empty;
                    _ovDraft = null;
                }
            }

            float fullWidth = ImGuiNET.ImGui.GetContentRegionAvail().X;
            if (ImGuiNET.ImGui.Button("选择覆盖目标…", new System.Numerics.Vector2(fullWidth, 0f)))
            {
                _ovPickerOwner = node;
                _ovPickerSearch = string.Empty;
                _ovPickerOpen = true;
            }

            if (ReferenceEquals(_ovOwner, node) && _ovDraft != null)
            {
                DrawOverrideFields(node, _ovDraft, template);
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled("未选择覆盖目标");
            }
        }

        /// <summary>切换到某个覆盖目标：草稿 = 现有补丁的克隆（没有就新建空补丁）。</summary>
        private void BeginOverrideEdit(GuiNodeData node, string target)
        {
            _ovOwner = node;
            _ovTarget = target;
            GuiNodeOverride? existing = node.Overrides?.FirstOrDefault(p =>
                string.Equals(p.Target, target, StringComparison.Ordinal));
            _ovDraft = existing?.Clone() ?? new GuiNodeOverride { Target = target };
            _ovBefore = null;
        }

        private void DrawOverrideFields(GuiNodeData node, GuiNodeOverride draft, GuiTreeAsset template)
        {
            GuiNodeData? target = FindTemplateTarget(template, draft.Target);
            if (target == null)
            {
                ImGuiNET.ImGui.TextColored(OverrideWarn,
                    $"目标「{draft.Target}」在模板里不存在（模板可能已改名/删除，补丁仍保留）。");
                return;
            }
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.TextUnformatted($"目标：{draft.Target}   ({target.Type})");
            BoolRow(node, draft, "removed", "删除该控件",
                p => p.Removed, (p, v) => p.Removed = v, false);
            if (draft.Removed == true)
            {
                ImGuiNET.ImGui.TextDisabled("已标记删除");
                return;
            }

            if (TypeHasText(target.Type))
                TextRow(node, draft, "text", "文本", p => p.Text, (p, v) => p.Text = v, target.Text);
            BoolRow(node, draft, "visible", "可见", p => p.Visible, (p, v) => p.Visible = v, target.Visible);
            BoolRow(node, draft, "enabled", "启用", p => p.Enabled, (p, v) => p.Enabled = v, target.Enabled);
            IntRow(node, draft, "x", "X", p => p.X, (p, v) => p.X = v, target.X, -16384, 16384);
            IntRow(node, draft, "y", "Y", p => p.Y, (p, v) => p.Y = v, target.Y, -16384, 16384);
            IntRow(node, draft, "w", "宽", p => p.Width, (p, v) => p.Width = v, target.Width, 1, 16384);
            IntRow(node, draft, "h", "高", p => p.Height, (p, v) => p.Height = v, target.Height, 1, 16384);
            ColorRow(node, draft, "background", "背景色",
                p => p.BackgroundColor, (p, v) => p.BackgroundColor = v, target.BackgroundColor);
            FloatRow(node, draft, "fontSize", "字号（0=继承）",
                p => p.FontSize, (p, v) => p.FontSize = v, target.FontSize, 0f, 200f);
            BoolRow(node, draft, "inputTransparent", "输入穿透",
                p => p.InputTransparent, (p, v) => p.InputTransparent = v, target.InputTransparent ?? false);
            TextRow(node, draft, "tooltip", "悬停提示",
                p => p.ToolTip, (p, v) => p.ToolTip = v, target.ToolTip ?? string.Empty);
            AnchorRow(node, draft, target.Anchor ?? string.Empty);
            FontRow(node, draft, target.Font ?? string.Empty);

            IReadOnlyList<GuiPropertyDef> defs = GuiPropertySchema.For(target.Type);
            if (defs.Count > 0)
            {
                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.TextDisabled("类型专属属性");
                foreach (GuiPropertyDef def in defs) DrawOverrideSchemaRow(node, draft, def, target);
            }

            IReadOnlyList<(string Key, string Label)> eventDefs = GuiEventKeys.For(target.Type);
            if (eventDefs.Count > 0)
            {
                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.TextDisabled("事件");
                foreach ((string key, string label) in eventDefs)
                    DrawOverrideEventRow(node, draft, key, label, target);
            }
        }

        // ==================================================================
        // 字段行：勾选 = 是否覆盖（勾上先取模板值，取消则回到「跟随模板」）
        // ==================================================================

        /// <summary>覆盖草稿字段的稳定状态键：会话 + 宿主节点 + 覆盖目标 + 行 id（隔离文本草稿/手势槽）。</summary>
        private string OverrideFieldTarget(GuiNodeData node, GuiNodeOverride draft, string id)
            => "GuiOverride/" + (_session.Uri ?? (_compositeMode ? "composite" : "graph"))
               + "/" + node.GetHashCode() + "/" + draft.Target + "/" + id;

        private void BoolRow(GuiNodeData node, GuiNodeOverride draft, string id, string label,
            Func<GuiNodeOverride, bool?> get, Action<GuiNodeOverride, bool?> set, bool templateValue)
        {
            bool has = get(draft).HasValue;
            ImGuiNET.ImGui.PushID("ovb_" + id);
            bool next = has;
            if (ImGuiNET.ImGui.Checkbox("##on", ref next) && next != has)
            {
                set(draft, next ? templateValue : (bool?)null);
                PushDraft(node, draft, "覆盖 " + label);
                has = next;
            }
            ImGuiNET.ImGui.PopID();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled(label);
            ImGuiNET.ImGui.SameLine();
            if (!has)
            {
                ImGuiNET.ImGui.TextDisabled("跟随模板：" + (templateValue ? "是" : "否"));
            }
            else
            {
                var descriptor = new PropertyFieldDescriptor
                {
                    Key = "override.bool." + id, Label = label,
                    ValueType = typeof(bool), Kind = PropertyFieldKind.Bool,
                };
                var binding = new GuiOverrideCommitBinding<bool>(
                    descriptor, OverrideFieldTarget(node, draft, id),
                    () => get(draft) ?? false,
                    v =>
                    {
                        set(draft, v);
                        PushDraft(node, draft, "覆盖 " + label);
                    });
                _propertyFields.DrawValueOnly(binding, new PropertyFieldOptions
                {
                    RowStyle = FieldRowStyle.TableRowValueOnly,
                    ShowClearButton = false, ShowRevertOverrideButton = false,
                });
                bool shown = get(draft) ?? false;
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled(shown ? "是" : "否");
            }
            ImGuiNET.ImGui.Spacing();
        }

        private void IntRow(GuiNodeData node, GuiNodeOverride draft, string id, string label,
            Func<GuiNodeOverride, int?> get, Action<GuiNodeOverride, int?> set, int templateValue,
            int min, int max)
        {
            if (!ToggleRowHeader(node, draft, "ovi_" + id, label, get(draft).HasValue,
                    "跟随模板：" + templateValue, out bool has,
                    on => set(draft, on ? templateValue : (int?)null)))
            {
                ImGuiNET.ImGui.Spacing();
                return;
            }
            if (!has)
            {
                ImGuiNET.ImGui.Spacing();
                return;
            }
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "override.int." + id, Label = label,
                ValueType = typeof(int), Kind = PropertyFieldKind.Int,
                Min = min, Max = max, Step = 1,
            };
            var binding = new GuiOverrideBinding<int>(
                _session, node, descriptor, OverrideFieldTarget(node, draft, id),
                () => get(draft) ?? templateValue,
                v =>
                {
                    set(draft, v);
                    WriteDraftLive(node, draft);
                    _session.NotifyProperties("覆盖 " + label);
                },
                "覆盖 " + label);
            _propertyFields.DrawValueOnly(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = -1f,
                NumericMode = NumericFieldMode.Drag,
                NumericStepOverride = 1,
                ShowClearButton = false, ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        private void FloatRow(GuiNodeData node, GuiNodeOverride draft, string id, string label,
            Func<GuiNodeOverride, float?> get, Action<GuiNodeOverride, float?> set, float templateValue,
            float min, float max)
        {
            if (!ToggleRowHeader(node, draft, "ovf_" + id, label, get(draft).HasValue,
                    "跟随模板：" + templateValue.ToString("0.###"), out bool has,
                    on => set(draft, on ? templateValue : (float?)null)))
            {
                ImGuiNET.ImGui.Spacing();
                return;
            }
            if (!has)
            {
                ImGuiNET.ImGui.Spacing();
                return;
            }
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "override.float." + id, Label = label,
                ValueType = typeof(float), Kind = PropertyFieldKind.Float,
                Min = min, Max = max, Step = 0.5,
            };
            var binding = new GuiOverrideBinding<float>(
                _session, node, descriptor, OverrideFieldTarget(node, draft, id),
                () => get(draft) ?? templateValue,
                v =>
                {
                    set(draft, v);
                    WriteDraftLive(node, draft);
                    _session.NotifyProperties("覆盖 " + label);
                },
                "覆盖 " + label);
            _propertyFields.DrawValueOnly(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = -1f,
                NumericMode = NumericFieldMode.Drag,
                NumericStepOverride = 0.5,
                ShowClearButton = false, ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        private void TextRow(GuiNodeData node, GuiNodeOverride draft, string id, string label,
            Func<GuiNodeOverride, string?> get, Action<GuiNodeOverride, string?> set, string templateValue)
        {
            if (!ToggleRowHeader(node, draft, "ovt_" + id, label, get(draft) != null,
                    "跟随模板：" + DisplayValue(templateValue), out bool has,
                    on => set(draft, on ? templateValue : null)))
            {
                ImGuiNET.ImGui.Spacing();
                return;
            }
            if (!has)
            {
                ImGuiNET.ImGui.Spacing();
                return;
            }
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "override.text." + id, Label = label,
                ValueType = typeof(string), Kind = PropertyFieldKind.String,
                MaxLength = 4096,
            };
            var binding = new GuiOverrideBinding<string>(
                _session, node, descriptor, OverrideFieldTarget(node, draft, id),
                () => get(draft) ?? string.Empty,
                v =>
                {
                    set(draft, v);
                    WriteDraftLive(node, draft);
                    _session.NotifyProperties("覆盖 " + label);
                },
                "覆盖 " + label);
            _propertyFields.DrawValueOnly(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = -1f,
                MaxLengthOverride = 4096,
                ShowClearButton = false, ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        private void ColorRow(GuiNodeData node, GuiNodeOverride draft, string id, string label,
            Func<GuiNodeOverride, string?> get, Action<GuiNodeOverride, string?> set, string templateValue)
        {
            if (!ToggleRowHeader(node, draft, "ovc_" + id, label, get(draft) != null,
                    "跟随模板：" + (string.IsNullOrEmpty(templateValue) ? "（主题默认）" : templateValue),
                    out bool has, on => set(draft, on ? templateValue : null)))
            {
                ImGuiNET.ImGui.Spacing();
                return;
            }
            if (!has)
            {
                ImGuiNET.ImGui.Spacing();
                return;
            }
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "override.color." + id, Label = label,
                ValueType = typeof(Microsoft.Xna.Framework.Color), Kind = PropertyFieldKind.Color,
            };
            var binding = new GuiOverrideBinding<Microsoft.Xna.Framework.Color>(
                _session, node, descriptor, OverrideFieldTarget(node, draft, id),
                () =>
                {
                    string stored = get(draft) ?? string.Empty;
                    return GuiColors.TryParse(stored, out var parsed)
                        ? parsed
                        : StoneEngine.GUI.UITheme.Surface;
                },
                v =>
                {
                    set(draft, GuiColors.Format(v));
                    WriteDraftLive(node, draft);
                    _session.NotifyProperties("覆盖 " + label);
                },
                "覆盖 " + label);
            _propertyFields.DrawValueOnly(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = -1f,
                ColorLayout = ColorRowLayout.DirectColorEdit,
                ColorFlags = ImGuiNET.ImGuiColorEditFlags.AlphaBar |
                             ImGuiNET.ImGuiColorEditFlags.AlphaPreviewHalf |
                             ImGuiNET.ImGuiColorEditFlags.NoInputs,
                ShowClearButton = false, ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        /// <summary>
        /// 行首「覆盖」勾选。返回 false = 本帧刚切换状态（调用方别再画编辑控件）；
        /// <paramref name="has"/> 返回切换后的状态。
        /// </summary>
        private bool ToggleRowHeader(GuiNodeData node, GuiNodeOverride draft, string id, string label,
            bool hasValue, string followText, out bool has, Action<bool> onToggle)
        {
            has = hasValue;
            ImGuiNET.ImGui.PushID(id);
            bool next = hasValue;
            bool toggled = ImGuiNET.ImGui.Checkbox("##on", ref next) && next != hasValue;
            ImGuiNET.ImGui.PopID();
            if (toggled)
            {
                onToggle(next);
                PushDraft(node, draft, "覆盖 " + label);
                has = next;
            }
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled(label);
            if (!has)
            {
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled(followText);
                return false;
            }
            if (toggled) return false;
            return true;
        }

        /// <summary>文本/数值控件：激活帧快照、失焦帧把整份覆盖表补成一条撤销命令。</summary>
        private void TrackDraftEdit(GuiNodeData node, string label)
        {
            if (ImGuiNET.ImGui.IsItemActivated())
                _ovBefore = GuiOverrideCommand.Clone(node.Overrides);
            if (ImGuiNET.ImGui.IsItemDeactivatedAfterEdit())
                _session.CommitOverrides(node, _ovBefore, "覆盖 " + label);
        }

        // ==================================================================
        // 类型专属属性 / 事件
        // ==================================================================

        /// <summary>覆盖：锚定（<c>AnchorStyles</c> 是 Flags ⇒ 逐位勾选；空串 = 默认左上）。</summary>
        private void AnchorRow(GuiNodeData node, GuiNodeOverride draft, string templateAnchor)
        {
            bool has = draft.Anchor != null;
            ImGuiNET.ImGui.PushID("ova_anchor");
            bool next = has;
            if (ImGuiNET.ImGui.Checkbox("##on", ref next) && next != has)
            {
                // 勾上先播模板值；模板本身无锚定 ⇒ 播种 TopLeft（否则勾上立刻变空串，看不出变化）。
                draft.Anchor = next
                    ? (string.IsNullOrWhiteSpace(templateAnchor) ? "TopLeft" : templateAnchor)
                    : null;
                PushDraft(node, draft, "覆盖 锚定");
                has = next;
            }
            ImGuiNET.ImGui.PopID();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("锚定");
            if (!has)
            {
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled("跟随模板：" + GuiAnchors.Label(templateAnchor));
                ImGuiNET.ImGui.Spacing();
                return;
            }
            StoneEngine.GUI.AnchorStyles flags =
                GuiAnchors.TryParse(draft.Anchor, out StoneEngine.GUI.AnchorStyles parsed)
                    ? parsed
                    : StoneEngine.GUI.AnchorStyles.TopLeft;
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "override.anchor",
                Label = "锚定",
                ValueType = typeof(StoneEngine.GUI.AnchorStyles),
                Kind = PropertyFieldKind.Flags,
                EnumType = typeof(StoneEngine.GUI.AnchorStyles),
            };
            var binding = new GuiOverrideCommitBinding<object>(
                descriptor,
                OverrideFieldTarget(node, draft, "anchor"),
                () => (object)flags,
                v =>
                {
                    var edited = v is StoneEngine.GUI.AnchorStyles anchor
                        ? anchor
                        : StoneEngine.GUI.AnchorStyles.TopLeft;
                    draft.Anchor = GuiAnchors.Format(edited);
                    PushDraft(node, draft, "覆盖 锚定");
                });
            _propertyFields.DrawValueOnly(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = -1f,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            ImGuiNET.ImGui.Spacing();
        }

        /// <summary>覆盖：控件字体（空串 = 回归继承）。</summary>
        private void FontRow(GuiNodeData node, GuiNodeOverride draft, string templateFont)
        {
            bool has = draft.Font != null;
            ImGuiNET.ImGui.PushID("ovf_font");
            bool next = has;
            if (ImGuiNET.ImGui.Checkbox("##on", ref next) && next != has)
            {
                draft.Font = next ? templateFont : null;
                PushDraft(node, draft, "覆盖 控件字体");
                has = next;
            }
            ImGuiNET.ImGui.PopID();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("控件字体");
            if (!has)
            {
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled("跟随模板：" +
                                            (templateFont.Length == 0 ? "（继承资产）" : templateFont));
                ImGuiNET.ImGui.Spacing();
                return;
            }
            IReadOnlyList<string> fonts = ListFontAssets();
            var choices = new List<PropertyChoice> { new(string.Empty, "（继承资产）") };
            foreach (string name in fonts) choices.Add(new PropertyChoice(name, name));
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "override.font",
                Label = "控件字体",
                ValueType = typeof(string),
                Kind = PropertyFieldKind.Choice,
                Choices = choices,
            };
            var binding = new GuiOverrideCommitBinding<string>(
                descriptor,
                OverrideFieldTarget(node, draft, "font"),
                () => draft.Font ?? string.Empty,
                v =>
                {
                    draft.Font = v ?? string.Empty;
                    PushDraft(node, draft, "覆盖 控件字体");
                });
            _propertyFields.DrawValueOnly(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.TableRowValueOnly,
                ExplicitControlWidth = -1f,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            if (fonts.Count == 0) ImGuiNET.ImGui.TextDisabled("Content 里没有 .ttf/.otf 字体资产");
            ImGuiNET.ImGui.Spacing();
        }

        private void DrawOverrideSchemaRow(GuiNodeData node, GuiNodeOverride draft, GuiPropertyDef def,
            GuiNodeData templateNode)
        {
            if (def.NotWritable)
            {
                ImGuiNET.ImGui.TextDisabled("· " + def.Label + "（该控件不绘制此属性）");
                return;
            }
            string templateValue = GuiPropertySchema.GetValue(templateNode, def);
            bool has = draft.Properties != null && draft.Properties.ContainsKey(def.Key);
            // 模板没值 + 文本类属性 → 没有「可回退的默认」，不允许覆盖（避免空串=删键把勾选吞掉）。
            bool canOverride = templateValue.Length > 0
                               || def.Kind is GuiPropertyKind.Bool or GuiPropertyKind.Int
                                   or GuiPropertyKind.Float or GuiPropertyKind.Enum;
            string follow = templateValue.Length == 0 ? "跟随模板：" : "跟随模板：" + templateValue;
            if (!canOverride)
            {
                ImGuiNET.ImGui.TextDisabled("· " + def.Label + "（模板未设置，无法覆盖）");
                return;
            }
            if (!ToggleRowHeader(node, draft, "ovs_" + def.Key, def.Label, has, follow, out bool on,
                    enabled => SetSchemaValue(draft, def, enabled ? templateValue : null)))
            {
                ImGuiNET.ImGui.Spacing();
                return;
            }
            string current = draft.Properties != null && draft.Properties.TryGetValue(def.Key, out string? v)
                ? v
                : templateValue;
            string target = OverrideFieldTarget(node, draft, "schema." + def.Key);
            switch (def.Kind)
            {
                case GuiPropertyKind.Bool:
                {
                    var boolDescriptor = new PropertyFieldDescriptor
                    {
                        Key = "override.schema.bool." + def.Key, Label = def.Label,
                        ValueType = typeof(bool), Kind = PropertyFieldKind.Bool,
                    };
                    var boolBinding = new GuiOverrideCommitBinding<bool>(
                        boolDescriptor, target,
                        () => GuiPropertySchema.ParseBool(current),
                        v =>
                        {
                            SetSchemaValue(draft, def, v ? "true" : "false");
                            PushDraft(node, draft, "覆盖 " + def.Label);
                        });
                    _propertyFields.DrawValueOnly(boolBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ShowClearButton = false, ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case GuiPropertyKind.Int:
                {
                    int min = (int)def.Min;
                    int max = def.Max > def.Min ? (int)def.Max : int.MaxValue;
                    var intDescriptor = new PropertyFieldDescriptor
                    {
                        Key = "override.schema.int." + def.Key, Label = def.Label,
                        ValueType = typeof(int), Kind = PropertyFieldKind.Int,
                        Min = min, Max = max, Step = 1,
                    };
                    var intBinding = new GuiOverrideBinding<int>(
                        _session, node, intDescriptor, target,
                        () => GuiPropertySchema.ParseInt(current),
                        v =>
                        {
                            SetSchemaValue(draft, def, GuiPropertySchema.FormatInt(v));
                            WriteDraftLive(node, draft);
                            _session.NotifyProperties("覆盖 " + def.Label);
                        },
                        "覆盖 " + def.Label);
                    _propertyFields.DrawValueOnly(intBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = -1f,
                        NumericMode = NumericFieldMode.Drag,
                        NumericStepOverride = 1,
                        ShowClearButton = false, ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case GuiPropertyKind.Float:
                {
                    float min = (float)def.Min;
                    float max = def.Max > def.Min ? (float)def.Max : float.MaxValue;
                    var floatDescriptor = new PropertyFieldDescriptor
                    {
                        Key = "override.schema.float." + def.Key, Label = def.Label,
                        ValueType = typeof(float), Kind = PropertyFieldKind.Float,
                        Min = min, Max = max, Step = 0.5,
                    };
                    var floatBinding = new GuiOverrideBinding<float>(
                        _session, node, floatDescriptor, target,
                        () => GuiPropertySchema.ParseFloat(current),
                        v =>
                        {
                            SetSchemaValue(draft, def, GuiPropertySchema.FormatFloat(v));
                            WriteDraftLive(node, draft);
                            _session.NotifyProperties("覆盖 " + def.Label);
                        },
                        "覆盖 " + def.Label);
                    _propertyFields.DrawValueOnly(floatBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = -1f,
                        NumericMode = NumericFieldMode.Drag,
                        NumericStepOverride = 0.5,
                        ShowClearButton = false, ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case GuiPropertyKind.Color:
                {
                    var colorDescriptor = new PropertyFieldDescriptor
                    {
                        Key = "override.schema.color." + def.Key, Label = def.Label,
                        ValueType = typeof(Microsoft.Xna.Framework.Color), Kind = PropertyFieldKind.Color,
                    };
                    var colorBinding = new GuiOverrideBinding<Microsoft.Xna.Framework.Color>(
                        _session, node, colorDescriptor, target,
                        () => GuiColors.TryParse(current, out var parsed)
                            ? parsed
                            : StoneEngine.GUI.UITheme.Surface,
                        v =>
                        {
                            SetSchemaValue(draft, def, GuiColors.Format(v));
                            WriteDraftLive(node, draft);
                            _session.NotifyProperties("覆盖 " + def.Label);
                        },
                        "覆盖 " + def.Label);
                    _propertyFields.DrawValueOnly(colorBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = -1f,
                        ColorLayout = ColorRowLayout.DirectColorEdit,
                        ColorFlags = ImGuiNET.ImGuiColorEditFlags.AlphaBar |
                                     ImGuiNET.ImGuiColorEditFlags.AlphaPreviewHalf |
                                     ImGuiNET.ImGuiColorEditFlags.NoInputs,
                        ShowClearButton = false, ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case GuiPropertyKind.Enum:
                {
                    var enumChoices = new List<PropertyChoice>(def.Options.Count);
                    foreach (string option in def.Options)
                        enumChoices.Add(new PropertyChoice(option, option));
                    var enumDescriptor = new PropertyFieldDescriptor
                    {
                        Key = "override.schema.enum." + def.Key, Label = def.Label,
                        ValueType = typeof(string), Kind = PropertyFieldKind.Choice,
                        Choices = enumChoices,
                    };
                    var enumBinding = new GuiOverrideCommitBinding<string>(
                        enumDescriptor, target,
                        () => string.IsNullOrEmpty(current) ? def.DefaultValue : current,
                        v =>
                        {
                            SetSchemaValue(draft, def, v);
                            PushDraft(node, draft, "覆盖 " + def.Label);
                        });
                    _propertyFields.DrawValueOnly(enumBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = -1f,
                        EmptyChoiceLabel = def.DefaultValue,
                        ShowClearButton = false, ShowRevertOverrideButton = false,
                    });
                    break;
                }
                default:
                {
                    bool multiline = def.Kind == GuiPropertyKind.MultiLine;
                    var textDescriptor = new PropertyFieldDescriptor
                    {
                        Key = "override.schema.text." + def.Key, Label = def.Label,
                        ValueType = typeof(string),
                        Kind = multiline ? PropertyFieldKind.MultilineText : PropertyFieldKind.String,
                        MaxLength = 4096,
                    };
                    var textBinding = new GuiOverrideBinding<string>(
                        _session, node, textDescriptor, target,
                        () => current,
                        v =>
                        {
                            SetSchemaValue(draft, def, v);
                            WriteDraftLive(node, draft);
                            _session.NotifyProperties("覆盖 " + def.Label);
                        },
                        "覆盖 " + def.Label);
                    _propertyFields.DrawValueOnly(textBinding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ExplicitControlWidth = -1f,
                        MaxLengthOverride = 4096,
                        MultilineHeight = multiline ? 60f : 96f,
                        ShowClearButton = false, ShowRevertOverrideButton = false,
                    });
                    break;
                }
            }
            ImGuiNET.ImGui.Spacing();
        }

        /// <summary>
        /// 事件覆盖三态：跟随模板（补丁里没有该键）/ 解绑（值为空串）/ 换方法（值为方法名）。
        /// <para>★ 补丁打在模板克隆上，删键就是「模板绑定消失」，所以空串天然表达解绑，不需要额外字段。</para>
        /// </summary>
        private void DrawOverrideEventRow(GuiNodeData node, GuiNodeOverride draft, string key, string label,
            GuiNodeData templateNode)
        {
            const string followValue = "__follow__";
            const string unbindValue = "__unbind__";
            string templateMethod = templateNode.Events != null
                                    && templateNode.Events.TryGetValue(key, out string? tm) ? tm : string.Empty;
            string? patched = null;
            bool hasPatch = draft.Events != null && draft.Events.TryGetValue(key, out patched);
            bool unbound = hasPatch && string.IsNullOrEmpty(patched);

            var choices = new List<PropertyChoice>
            {
                new(followValue, "跟随模板：" + (templateMethod.Length == 0 ? "（无）" : templateMethod)),
            };
            if (templateMethod.Length > 0 || unbound)
                choices.Add(new PropertyChoice(unbindValue, "（解绑）"));
            IReadOnlyList<StoneEngine.SceneAssets.EventMethodOption> options =
                InspectorPanel.EventCallbackOptions(() => Array.Empty<Type>());
            foreach (StoneEngine.SceneAssets.EventMethodOption option in options)
            {
                string item = option.DisplayName
                              + (string.IsNullOrEmpty(option.SourceType) ? string.Empty
                                  : "  · " + option.SourceType);
                choices.Add(new PropertyChoice(option.Name, item));
            }
            string current = !hasPatch ? followValue : unbound ? unbindValue : patched!;
            var descriptor = new PropertyFieldDescriptor
            {
                Key = "override.event." + key,
                Label = label,
                ValueType = typeof(string),
                Kind = PropertyFieldKind.Choice,
                Choices = choices,
            };
            var binding = new GuiOverrideCommitBinding<string>(
                descriptor,
                OverrideFieldTarget(node, draft, "ev_" + key),
                () => current,
                v =>
                {
                    if (string.Equals(v, followValue, StringComparison.Ordinal))
                    {
                        EditEvent(draft, key, null);
                        PushDraft(node, draft, "覆盖事件 " + label);
                    }
                    else if (string.Equals(v, unbindValue, StringComparison.Ordinal))
                    {
                        EditEvent(draft, key, string.Empty);
                        PushDraft(node, draft, "解绑事件 " + label);
                    }
                    else
                    {
                        EditEvent(draft, key, v);
                        PushDraft(node, draft, "覆盖事件 " + label);
                    }
                });
            _propertyFields.Draw(binding, new PropertyFieldOptions
            {
                RowStyle = FieldRowStyle.MutedStacked,
                ExplicitControlWidth = -1f,
                ShowClearButton = false,
                ShowRevertOverrideButton = false,
            });
            if (options.Count == 0) ImGuiNET.ImGui.TextDisabled("没有可用的 [EventCallback] 方法");
            ImGuiNET.ImGui.Spacing();
        }

        /// <summary>写事件补丁：null = 跟随模板（删键）；空串 = 解绑；其它 = 方法名。</summary>
        private static void EditEvent(GuiNodeOverride draft, string key, string? method)
        {
            if (method == null)
            {
                draft.Events?.Remove(key);
            }
            else
            {
                draft.Events ??= new Dictionary<string, string>(StringComparer.Ordinal);
                draft.Events[key] = method;
            }
            if (draft.Events is { Count: 0 }) draft.Events = null;
        }

        private static void SetSchemaValue(GuiNodeOverride draft, GuiPropertyDef def, string? value)
        {
            draft.Properties ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(value)) draft.Properties.Remove(def.Key);
            else draft.Properties[def.Key] = value!;
            if (draft.Properties.Count == 0) draft.Properties = null;
        }

        // ==================================================================
        // 提交 / 摘要
        // ==================================================================

        /// <summary>把草稿写进实例并作为一条撤销命令（非文本类的即时改动走这里）。</summary>
        private void PushDraft(GuiNodeData node, GuiNodeOverride draft, string name)
        {
            _session.EditOverrides(node, list => WriteDraft(list, draft), name);
        }

        /// <summary>把草稿实时写进实例（不产生撤销记录；文本/拖拽过程中用）。</summary>
        private static void WriteDraftLive(GuiNodeData node, GuiNodeOverride draft)
        {
            List<GuiNodeOverride> list = node.Overrides ?? new List<GuiNodeOverride>();
            WriteDraft(list, draft);
            node.Overrides = list.Count == 0 ? null : list;
        }

        private static void WriteDraft(List<GuiNodeOverride> list, GuiNodeOverride draft)
        {
            int at = list.FindIndex(p => string.Equals(p.Target, draft.Target, StringComparison.Ordinal));
            if (draft.IsEmpty)
            {
                if (at >= 0) list.RemoveAt(at);
                return;
            }
            GuiNodeOverride copy = draft.Clone();
            if (at >= 0) list[at] = copy;
            else list.Add(copy);
        }

        private static string SummarizeOverride(GuiNodeOverride patch)
        {
            var parts = new List<string>();
            if (patch.Removed == true) parts.Add("删除");
            if (patch.Text != null) parts.Add("文本=" + DisplayValue(patch.Text));
            if (patch.Visible.HasValue) parts.Add("可见=" + (patch.Visible.Value ? "是" : "否"));
            if (patch.Enabled.HasValue) parts.Add("启用=" + (patch.Enabled.Value ? "是" : "否"));
            if (patch.Width.HasValue || patch.Height.HasValue) parts.Add("尺寸");
            if (patch.X.HasValue || patch.Y.HasValue) parts.Add("位置");
            if (patch.BackgroundColor != null) parts.Add("背景=" + patch.BackgroundColor);
            if (patch.FontSize.HasValue) parts.Add("字号=" + patch.FontSize.Value.ToString("0.###"));
            if (patch.InputTransparent.HasValue)
                parts.Add("穿透=" + (patch.InputTransparent.Value ? "是" : "否"));
            if (patch.ToolTip != null) parts.Add("提示=" + DisplayValue(patch.ToolTip));
            if (patch.Anchor != null) parts.Add("锚定=" + GuiAnchors.Label(patch.Anchor));
            if (patch.Font != null) parts.Add("字体=" + DisplayValue(patch.Font));
            if (patch.Properties is { Count: > 0 }) parts.Add("属性 " + patch.Properties.Count);
            if (patch.Events is { Count: > 0 })
            {
                int unbind = patch.Events.Count(kv => string.IsNullOrEmpty(kv.Value));
                int rebind = patch.Events.Count - unbind;
                if (rebind > 0) parts.Add("事件 " + rebind);
                if (unbind > 0) parts.Add("解绑 " + unbind);
            }
            return parts.Count == 0 ? "（未设置字段）" : string.Join(" · ", parts);
        }

        private static string DisplayValue(string? value)
        {
            if (string.IsNullOrEmpty(value)) return "（空）";
            string single = value!.Replace("\r", " ").Replace("\n", " ");
            return single.Length <= 16 ? single : single[..16] + "…";
        }

        // ==================================================================
        // 控件树：覆盖条目（伪子节点）
        // ==================================================================

        private void DrawOverrideTreeRows(GuiNodeData node, int depth)
        {
            int count = node.Overrides?.Count ?? 0;
            ImGuiNET.ImGui.PushID("ovtree_" + node.GetHashCode());
            for (int i = 0; i < count; i++)
            {
                GuiNodeOverride patch = node.Overrides![i];
                bool active = ReferenceEquals(_ovOwner, node)
                              && string.Equals(_ovTarget, patch.Target, StringComparison.Ordinal);
                string label = new string(' ', depth * 2) + "[覆盖] " + patch.Target
                               + (patch.Removed == true ? "  (删除)" : string.Empty);
                bool removed = patch.Removed == true;
                if (removed) ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.Text, OverrideWarn);
                if (ImGuiNET.ImGui.Selectable(label + "##ovnode_" + i, active))
                {
                    _session.Select(node);
                    BeginOverrideEdit(node, patch.Target);
                }
                if (removed) ImGuiNET.ImGui.PopStyleColor();
                if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip(SummarizeOverride(patch));
            }
            string addLabel = new string(' ', depth * 2) + "+ 添加覆盖…";
            if (ImGuiNET.ImGui.Selectable(addLabel + "##ovadd", false))
            {
                _session.Select(node);
                _ovPickerOwner = node;
                _ovPickerSearch = string.Empty;
                _ovPickerOpen = true;
            }
            ImGuiNET.ImGui.PopID();
        }

        /// <summary>
        /// 自检：选中实例并打开「选择覆盖目标」窗口，让后续真帧把覆盖面板/选择器实际绘制一遍
        /// （ImGui 的 ID 栈/Begin-End 配对只有真画一次才暴露）。
        /// </summary>
        internal void SelfCheckOpenOverridePicker(GuiNodeData node)
        {
            if (node == null) return;
            _session.Select(node);
            _ovPickerOwner = node;
            _ovPickerSearch = string.Empty;
            _ovPickerOpen = true;
            BeginOverrideEdit(node, node.Overrides?.Count > 0 ? node.Overrides[0].Target : string.Empty);
            _ovDraft ??= new GuiNodeOverride { Target = GuiComposite.RootOverrideTarget };
        }

        // ==================================================================
        // 覆盖目标选择器（独立窗口，不用 BeginPopupModal）
        // ==================================================================

        private void DrawOverrideTargetPicker()
        {
            if (!_ovPickerOpen || _ovPickerOwner == null) return;
            bool open = _ovPickerOpen;
            ImGuiNET.ImGui.SetNextWindowSize(new System.Numerics.Vector2(440f, 480f), ImGuiNET.ImGuiCond.FirstUseEver);
            if (!ImGuiNET.ImGui.Begin("选择覆盖目标###gui_override_picker", ref open))
            {
                _ovPickerOpen = open;
                ImGuiNET.ImGui.End();
                return;
            }
            try
            {
                GuiNodeData owner = _ovPickerOwner;
                ImGuiNET.ImGui.TextDisabled("模板：" + (GuiComposite.GetTemplateName(owner) ?? "（未设置）"));
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                ImGuiNET.ImGui.InputTextWithHint("##ovp_search", "搜索控件名/类型…", ref _ovPickerSearch, 64);
                ImGuiNET.ImGui.Separator();
                GuiTreeAsset? template = GetTemplateAsset(GuiComposite.GetTemplateName(owner));
                if (template?.Root == null)
                {
                    ImGuiNET.ImGui.TextColored(OverrideWarn, "模板无法解析：先修复组合控件引用。");
                }
                else
                {
                    if (ImGuiNET.ImGui.Selectable("（根面板）.   " + template.Root.Type + "###ovp_root",
                            string.Equals(_ovTarget, GuiComposite.RootOverrideTarget, StringComparison.Ordinal)))
                    {
                        PickOverrideTarget(owner, GuiComposite.RootOverrideTarget);
                    }
                    DrawPickerRows(template.Root, string.Empty, 1);
                }
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) _ovPickerOpen = false;
            }
        }

        private void DrawPickerRows(GuiNodeData node, string prefix, int depth)
        {
            foreach (GuiNodeData child in node.Children ?? new List<GuiNodeData>())
            {
                string path = prefix.Length == 0 ? child.Name : prefix + "/" + child.Name;
                bool hit = _ovPickerSearch.Length == 0
                           || path.Contains(_ovPickerSearch, StringComparison.OrdinalIgnoreCase)
                           || child.Type.Contains(_ovPickerSearch, StringComparison.OrdinalIgnoreCase);
                if (hit)
                {
                    bool overridden = _ovPickerOwner?.Overrides?.Any(p =>
                        string.Equals(p.Target, path, StringComparison.Ordinal)) == true;
                    string label = new string(' ', depth * 2) + path + "   " + child.Type
                                   + (overridden ? "   [已覆盖]" : string.Empty);
                    if (ImGuiNET.ImGui.Selectable(label + "###ovp_" + path, false))
                        PickOverrideTarget(_ovPickerOwner, path);
                }
                // 命中自己时也要下钻（孙节点可能有单独的覆盖点），未命中才用「子孙命中」剪枝。
                DrawPickerRows(child, path, depth + 1);
            }
        }

        private void PickOverrideTarget(GuiNodeData? owner, string path)
        {
            if (owner == null) return;
            _session.Select(owner);
            BeginOverrideEdit(owner, path);
            _ovPickerOpen = false;
        }
    }
}
