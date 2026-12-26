using ImGuiNET;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// Bool 字段（builtin.bool）：Checkbox。勾选是离散动作，旧 Inspector 每次切换立即写回，
    /// 因此直接产出 Commit（协调器按 ExecuteImmediate/PreviewThenPush 自行决定如何落值/入栈）。
    /// </summary>
    public sealed class BoolField : IPropertyFieldDrawer
    {
        public BoolField()
        {
            Key = "builtin.bool";
        }

        public string Key { get; }

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null && descriptor.Kind == PropertyFieldKind.Bool;

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            PropertyFieldOptions options = context.Options ?? new PropertyFieldOptions();
            bool value = context.Value is bool current && current;

            // Host 已按字段 PushID 隔离；默认用隐藏 ID，InlineCheckboxLabel 时把旧行内文案画在 Checkbox 上。
            string checkboxLabel = string.IsNullOrEmpty(options.InlineCheckboxLabel)
                ? "##v"
                : options.InlineCheckboxLabel!;
            bool changed = ImGuiNET.ImGui.Checkbox(checkboxLabel, ref value);

            // GUI 旧 BoolField 在复选框右侧显示 是/否（Inspector 不显示，默认 false）。
            if (options.ShowBoolYesNoSuffix)
            {
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled(value ? "是" : "否");
            }

            return changed ? PropertyFieldResult.Commit(value) : PropertyFieldResult.Unchanged;
        }
    }
}
