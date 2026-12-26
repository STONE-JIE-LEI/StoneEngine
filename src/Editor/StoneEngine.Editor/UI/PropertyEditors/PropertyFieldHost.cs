using System;
using System.Collections.Generic;
using ImGuiNET;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 面板与 Drawer 之间的协调层：PushID、行外壳、只读/禁用、逐字段异常隔离、统一提交策略。
    /// 面板只负责选字段/排序/外壳；所有写入经 Binding → 现有模型入口。
    /// </summary>
    public sealed class PropertyFieldHost
    {
        private readonly PropertyDrawerRegistry _registry;
        private readonly IPropertyEditorServices _services;
        private readonly PropertyEditCoordinator _coordinator = new();
        private readonly PropertyRowChrome _chrome = new();
        private readonly FieldStateStore _states = new();

        public PropertyFieldHost(
            string scopeKey,
            PropertyDrawerRegistry? registry = null,
            IPropertyEditorServices? services = null)
        {
            ScopeKey = string.IsNullOrWhiteSpace(scopeKey) ? "Default" : scopeKey;
            _registry = registry ?? PropertyDrawerRegistry.CreateDefault();
            _services = services ?? NullPropertyEditorServices.Instance;
        }

        /// <summary>宿主面板标识（"Inspector"/"EngineSettings"/"GuiEditor"...）；参与草稿分桶。</summary>
        public string ScopeKey { get; set; }
        public PropertyDrawerRegistry Registry => _registry;
        public IPropertyEditorServices Services => _services;
        public PropertyEditCoordinator Coordinator => _coordinator;
        public FieldStateStore States => _states;

        /// <summary>画完整行：外壳 + 控件 + 协调。</summary>
        public PropertyFieldResult Draw(IPropertyBinding binding, PropertyFieldOptions? options = null)
            => DrawCore(binding, options, chromeEnabled: true);

        /// <summary>只画值控件并协调，不画行标签/外壳（PPEF、后处理、轨道值列）。</summary>
        public PropertyFieldResult DrawValueOnly(IPropertyBinding binding, PropertyFieldOptions? options = null)
            => DrawCore(binding, options, chromeEnabled: false);

        public PropertyFieldResult DrawValue(IPropertyBinding binding, PropertyFieldOptions? options = null)
            => DrawValueOnly(binding, options);

        /// <summary>
        /// 批量绘制。排序由面板给出（Inspector 需保持既有平铺顺序，不在这里重排）。
        /// groupHeader 非 null 时按 Descriptor.Category 变化回调（EngineSettings 分类分组可用）。
        /// </summary>
        public void DrawList(
            IReadOnlyList<IPropertyBinding> bindings,
            string? scopeKey = null,
            Action<string?>? groupHeader = null)
        {
            if (bindings == null) return;
            string previousScope = ScopeKey;
            if (!string.IsNullOrWhiteSpace(scopeKey)) ScopeKey = scopeKey!;
            try
            {
                bool first = true;
                string? lastGroup = null;
                foreach (IPropertyBinding binding in bindings)
                {
                    if (binding == null) continue;
                    if (groupHeader != null)
                    {
                        string? group = binding.Descriptor.Category;
                        if (first || !string.Equals(group, lastGroup, StringComparison.Ordinal))
                        {
                            groupHeader(group);
                            lastGroup = group;
                        }
                    }
                    first = false;
                    try
                    {
                        Draw(binding);
                    }
                    catch (Exception ex)
                    {
                        DebugLog.Warn($"[PropertyEditors] 字段「{binding.Descriptor.Key}」绘制异常：{ex}");
                        PropertyRowChrome.DrawFieldError($"字段绘制异常：{ex.Message}");
                    }
                }
            }
            finally
            {
                ScopeKey = previousScope;
            }
        }

        private PropertyFieldResult DrawCore(
            IPropertyBinding binding,
            PropertyFieldOptions? options,
            bool chromeEnabled)
        {
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            PropertyFieldDescriptor descriptor = binding.Descriptor;
            PropertyFieldOptions opts = options ?? new PropertyFieldOptions();
            string targetKey = string.IsNullOrWhiteSpace(binding.StateTargetKey)
                ? "_"
                : binding.StateTargetKey;
            string sessionKey = ScopeKey + "\u001f" + targetKey + "\u001f" + descriptor.Key;

            long revision = binding.GetRevision();
            _coordinator.Prepare(sessionKey, revision, binding);
            IFieldTransientState state = _states.Get(ScopeKey, targetKey, descriptor.Key, revision);

            // 必须在任何 ApplyPreview 之前读本帧基准；ExecuteImmediate 据此避免外部刷新后的 old 值写错。
            object? beforeFrame = binding.GetValue();
            bool drawLabel = chromeEnabled
                             && opts.RowStyle != FieldRowStyle.TableRowValueOnly
                             && string.IsNullOrEmpty(opts.InlineCheckboxLabel)
                             && !(descriptor.Kind == PropertyFieldKind.Color
                                  && opts.ColorLayout == ColorRowLayout.SwatchPopupRow
                                  && !descriptor.IsReadOnly);

            var context = new PropertyFieldContext
            {
                Id = descriptor.Key,
                Descriptor = descriptor,
                Value = beforeFrame,
                Options = opts,
                Services = _services,
                State = state,
                Binding = binding,
                Host = this,
            };

            ImGuiNET.ImGui.PushID(sessionKey);
            try
            {
                PropertyRowChromeResult header;
                try
                {
                    header = _chrome.DrawHeader(in context, binding, drawLabel);
                }
                catch (Exception ex)
                {
                    DebugLog.Warn($"[PropertyEditors] 字段「{descriptor.Key}」行外壳异常：{ex}");
                    PropertyRowChrome.DrawFieldError($"字段绘制异常：{ex.Message}");
                    return PropertyFieldResult.Unchanged;
                }

                if (header.Handled)
                {
                    // 只读/还原会中断手势；取消进行中的预览，避免残留旧会话。
                    _coordinator.Discard(sessionKey, cancelBracket: true, binding);
                    return PropertyFieldResult.Unchanged;
                }

                // 只读兜底（如 drawLabel=false 且 chromeEnabled=false 的极端组合）。
                if (descriptor.IsReadOnly)
                {
                    _chrome.DrawReadOnly(in context, opts, disabled: false);
                    return PropertyFieldResult.Unchanged;
                }

                bool clearClicked = header.ClearClicked;
                bool disabled = header.Disabled;
                PropertyFieldResult drawn = PropertyFieldResult.Unchanged;

                try
                {
                    if (disabled) ImGuiNET.ImGui.BeginDisabled();
                    try
                    {
                        ApplyControlWidth(opts);
                        IPropertyFieldDrawer drawer = _registry.Resolve(descriptor);
                        try
                        {
                            drawn = drawer.Draw(in context);
                            if (!string.IsNullOrEmpty(opts.ControlTooltip)
                                && ImGuiNET.ImGui.IsItemHovered())
                                ImGuiNET.ImGui.SetTooltip(opts.ControlTooltip!);
                        }
                        catch (Exception ex)
                        {
                            DebugLog.Warn($"[PropertyEditors] 字段「{descriptor.Key}」Drawer「{drawer.Key}」异常：{ex}");
                            PropertyRowChrome.DrawFieldError($"字段绘制异常：{ex.Message}");
                            drawn = PropertyFieldResult.Unchanged;
                        }
                    }
                    finally
                    {
                        if (disabled) ImGuiNET.ImGui.EndDisabled();
                    }
                }
                catch (Exception ex)
                {
                    DebugLog.Warn($"[PropertyEditors] 字段「{descriptor.Key}」控件包装异常：{ex}");
                    PropertyRowChrome.DrawFieldError($"字段绘制异常：{ex.Message}");
                    drawn = PropertyFieldResult.Unchanged;
                }

                PropertyFieldResult result;
                if (clearClicked)
                    result = PropertyFieldResult.Commit(null);
                else if (drawn.ValueChanged || drawn.Phase != FieldEditPhase.None || drawn.GestureEnded)
                    result = drawn;
                else
                    return PropertyFieldResult.Unchanged;

                return _coordinator.Apply(sessionKey, binding, beforeFrame, result, descriptor.Label);
            }
            finally
            {
                ImGuiNET.ImGui.PopID();
            }
        }

        private static void ApplyControlWidth(PropertyFieldOptions opts)
        {
            // 色块复合行自己管理宽度（内部有 Swatch + 透明 + 标签 + Hex + 复位）。
            if (opts.ColorLayout == ColorRowLayout.SwatchPopupRow) return;
            if (opts.ExplicitControlWidth.HasValue)
            {
                ImGuiNET.ImGui.SetNextItemWidth(opts.ExplicitControlWidth.Value);
                return;
            }
            if (opts.RowStyle == FieldRowStyle.EngineSettingsRow
                || opts.RowStyle == FieldRowStyle.MutedStacked)
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
            // InspectorStacked / TableRowValueOnly / DialogInline 默认不设宽度，沿用 ImGui/调用方现状。
        }
    }
}
