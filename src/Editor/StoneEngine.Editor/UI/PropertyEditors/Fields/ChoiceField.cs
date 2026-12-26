using System;
using System.Collections.Generic;
using ImGuiNET;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// Choice 下拉（builtin.choice）：显示 <see cref="PropertyChoice.Label"/>，写回 <see cref="PropertyChoice.Value"/>。
    /// 用 BeginCombo 手动循环（仅展开时 EndCombo，try/finally 保证配对）；当前值不在候选时保底显示原值
    /// （空则“(未知)”），不自动改写模型。选定当前项按 Commit 返回，由协调器按值相等过滤。
    /// </summary>
    public sealed class ChoiceField : IPropertyFieldDrawer
    {
        public ChoiceField()
        {
            Key = "builtin.choice";
        }

        public string Key { get; }

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null && descriptor.Kind == PropertyFieldKind.Choice;

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            IReadOnlyList<PropertyChoice>? choices = descriptor.Choices;
            string current = context.Value as string ?? context.Value?.ToString() ?? string.Empty;

            // 默认预览：当前值不在候选时显示原值（旧 Graph 的下拉即按文本显示）；空值用未知/调用方占位。
            PropertyFieldOptions options = context.Options ?? new PropertyFieldOptions();
            string preview = string.IsNullOrEmpty(current)
                ? (string.IsNullOrEmpty(options.EmptyChoiceLabel) ? "(未知)" : options.EmptyChoiceLabel!)
                : current;
            int currentIndex = -1;
            if (choices != null)
            {
                for (int i = 0; i < choices.Count; i++)
                {
                    PropertyChoice choice = choices[i];
                    if (!string.Equals(choice.Value, current, StringComparison.Ordinal)) continue;
                    currentIndex = i;
                    preview = string.IsNullOrEmpty(choice.Label) ? choice.Value : choice.Label;
                    break;
                }
            }

            bool picked = false;
            string? pickedValue = null;

            if (ImGuiNET.ImGui.BeginCombo("##v", preview))
            {
                try
                {
                    if (choices != null)
                    {
                        for (int i = 0; i < choices.Count; i++)
                        {
                            PropertyChoice choice = choices[i];
                            string label = string.IsNullOrEmpty(choice.Label) ? choice.Value : choice.Label;
                            bool selected = i == currentIndex;
                            // 候选可能重名/重值：下标拼进隐藏后缀保证弹窗内 ID 唯一；Host 已隔离字段。
                            if (ImGuiNET.ImGui.Selectable($"{label}##v{i}", selected))
                            {
                                picked = true;
                                pickedValue = choice.Value;
                            }
                            string? tooltip = choice.Tooltip;
                            if (!string.IsNullOrEmpty(tooltip) && ImGuiNET.ImGui.IsItemHovered())
                                ImGuiNET.ImGui.SetTooltip(tooltip);
                            if (selected) ImGuiNET.ImGui.SetItemDefaultFocus();
                        }
                    }
                }
                finally
                {
                    ImGuiNET.ImGui.EndCombo();
                }
            }

            return picked ? PropertyFieldResult.Commit(pickedValue) : PropertyFieldResult.Unchanged;
        }
    }
}
