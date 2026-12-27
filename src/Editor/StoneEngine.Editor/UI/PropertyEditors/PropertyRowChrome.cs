using System;
using System.Numerics;
using ImGuiNET;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>行外壳绘制结果：Host 据此决定是否继续画控件、是否作为清除提交。</summary>
    public readonly record struct PropertyRowChromeResult(
        bool Handled,
        bool ClearClicked,
        bool Disabled);

    /// <summary>
    /// 行外壳：标签 / (?) / EnabledWhen 禁用 / 模板覆盖 [覆盖]+还原 / Nullable 清除 / 只读文本。
    /// 所有 BeginDisabled 都以 try/finally 配对；还原按钮在禁用态仍可点，避免「永远点不到」。
    /// </summary>
    public sealed class PropertyRowChrome
    {
        private static readonly Vector4 InspectorLabelColor =
            StoneEngine.Editor.UI.EditorUiTheme.Text;
        private static readonly Vector4 ErrorColor =
            StoneEngine.Editor.UI.EditorUiTheme.Danger;

        public PropertyRowChromeResult DrawHeader(
            in PropertyFieldContext context,
            IPropertyBinding binding,
            bool drawLabel)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            PropertyFieldOptions options = context.Options ?? new PropertyFieldOptions();
            bool readOnly = descriptor.IsReadOnly;
            bool enabled = descriptor.IsEnabled;
            bool styleEngine = options.RowStyle == FieldRowStyle.EngineSettingsRow;
            bool labelDim = styleEngine ? (!enabled || readOnly) : (!enabled && !readOnly);
            bool overridden = binding is ITemplateRevertibleBinding revertible && revertible.IsOverridden;
            string labelText = descriptor.Label + (overridden ? "   [覆盖]" : string.Empty);

            if (drawLabel)
            {
                DrawLabel(in context, options, labelText, labelDim);

                // Nullable 的清除按钮与模板「还原」都放在属性标题行（与 Inspector 旧布局一致）。
                if (overridden && options.ShowRevertOverrideButton && binding is ITemplateRevertibleBinding tr)
                {
                    ImGuiNET.ImGui.SameLine();
                    if (ImGuiNET.ImGui.SmallButton("还原##revert"))
                    {
                        tr.RevertOverride();
                        return new PropertyRowChromeResult(Handled: true, ClearClicked: false, Disabled: false);
                    }
                    if (ImGuiNET.ImGui.IsItemHovered())
                    {
                        ImGuiNET.ImGui.SetTooltip(tr.OverrideTooltip
                            ?? "把该属性还原为模板里的值（会移除这条覆盖，可撤销）");
                    }
                }
            }

            if (readOnly)
            {
                DrawReadOnly(in context, options, styleEngine);
                return new PropertyRowChromeResult(Handled: true, ClearClicked: false, Disabled: false);
            }

            bool clearClicked = false;
            if (drawLabel && options.ShowClearButton && descriptor.IsNullable && context.Value != null)
            {
                // 旧 Inspector：清除按钮在标题行、位于还原之后；禁用态按钮同样不可点。
                ImGuiNET.ImGui.SameLine();
                if (!enabled) ImGuiNET.ImGui.BeginDisabled();
                try
                {
                    if (ImGuiNET.ImGui.Button("清除##clear")) clearClicked = true;
                }
                finally
                {
                    if (!enabled) ImGuiNET.ImGui.EndDisabled();
                }
            }

            return new PropertyRowChromeResult(Handled: false, ClearClicked: clearClicked, Disabled: !enabled);
        }

        /// <summary>绘制只读文本；格式化口径由 Options.ReadOnlyFormatter 优先（EngineSettings 保留旧文案）。</summary>
        public void DrawReadOnly(in PropertyFieldContext context, PropertyFieldOptions options, bool disabled)
        {
            string text;
            try
            {
                text = options.ReadOnlyFormatter != null
                    ? options.ReadOnlyFormatter(context.Value, context.Descriptor.ValueType)
                    : (context.Services ?? NullPropertyEditorServices.Instance)
                        .FormatReadOnly(context.Value, context.Descriptor.ValueType);
            }
            catch (Exception ex)
            {
                StoneEngine.Core.DebugLog.Warn($"[PropertyEditors] 只读格式化失败 {context.Descriptor.Key}：{ex.Message}");
                text = context.Value?.ToString() ?? "（无）";
            }

            if (disabled) ImGuiNET.ImGui.BeginDisabled();
            try
            {
                ImGuiNET.ImGui.TextUnformatted(text);
            }
            finally
            {
                if (disabled) ImGuiNET.ImGui.EndDisabled();
            }
        }

        private static void DrawLabel(
            in PropertyFieldContext context,
            PropertyFieldOptions options,
            string labelText,
            bool dim)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            switch (options.RowStyle)
            {
                case FieldRowStyle.MutedStacked:
                {
                    ImGuiNET.ImGui.TextDisabled(labelText);
                    if (!string.IsNullOrEmpty(descriptor.HoverTip) && ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip(descriptor.HoverTip);
                    if (!string.IsNullOrEmpty(options.InlineHint))
                        ImGuiNET.ImGui.TextDisabled(options.InlineHint);
                    break;
                }
                case FieldRowStyle.EngineSettingsRow:
                {
                    if (dim) ImGuiNET.ImGui.BeginDisabled();
                    try
                    {
                        ImGuiNET.ImGui.TextUnformatted(labelText);
                    }
                    finally
                    {
                        if (dim) ImGuiNET.ImGui.EndDisabled();
                    }
                    break;
                }
                case FieldRowStyle.DialogInline:
                case FieldRowStyle.InlineFixedLabel:
                {
                    float startX = ImGuiNET.ImGui.GetCursorPosX();
                    if (dim) ImGuiNET.ImGui.BeginDisabled();
                    try
                    {
                        ImGuiNET.ImGui.TextUnformatted(labelText);
                        DrawHoverTipIcon(descriptor.HoverTip);
                    }
                    finally
                    {
                        if (dim) ImGuiNET.ImGui.EndDisabled();
                    }
                    ImGuiNET.ImGui.SameLine();
                    if (options.LabelWidth > 0f)
                        ImGuiNET.ImGui.SetCursorPosX(startX + options.LabelWidth);
                    break;
                }
                case FieldRowStyle.InspectorStacked:
                default:
                {
                    if (dim) ImGuiNET.ImGui.BeginDisabled();
                    try
                    {
                        ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.Text, InspectorLabelColor);
                        ImGuiNET.ImGui.TextUnformatted(labelText);
                        ImGuiNET.ImGui.PopStyleColor();
                        DrawHoverTipIcon(descriptor.HoverTip);
                    }
                    finally
                    {
                        if (dim) ImGuiNET.ImGui.EndDisabled();
                    }
                    break;
                }
            }
        }

        private static void DrawHoverTipIcon(string? hoverTip)
        {
            if (string.IsNullOrEmpty(hoverTip)) return;
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("(?)");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip(hoverTip);
        }

        /// <summary>Host 的异常提示行（字段异常隔离时调用，保持红字风格）。</summary>
        public static void DrawFieldError(string message)
        {
            ImGuiNET.ImGui.TextColored(ErrorColor, message);
        }
    }
}
