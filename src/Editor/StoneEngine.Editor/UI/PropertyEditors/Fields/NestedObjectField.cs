using ImGuiNET;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 嵌套对象字段（builtin.nested）：保留旧标签+类型名折叠头、14px 缩进、null 时的
    /// 「创建实例」入口，以及深层容器的 MaxContainerDepth 闸门。成员经同一 Host 递归，
    /// 标量成员恢复「白标签 + 控件」的旧外观；复合成员由各自 Drawer 画折叠头。
    /// </summary>
    public sealed class NestedObjectField : IPropertyFieldDrawer
    {
        public string Key => "builtin.nested";

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null && descriptor.Kind == PropertyFieldKind.Nested;

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            if (context.Binding is not INestedPropertyBinding nested || context.Host is not { } host)
            {
                ImGuiNET.ImGui.TextDisabled("（嵌套字段缺少结构化绑定）");
                return PropertyFieldResult.Unchanged;
            }

            PropertyFieldDescriptor descriptor = context.Descriptor;
            if (nested.IsNull)
            {
                ImGuiNET.ImGui.TextDisabled($"{descriptor.Label}（null）");
                DrawHoverTip(descriptor.HoverTip);
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("创建实例"))
                    nested.CreateInstance();
                return PropertyFieldResult.Unchanged;
            }

            if (context.Options.ForceOpen)
                ImGuiNET.ImGui.SetNextItemOpen(true, ImGuiCond.Always);
            bool open = ImGuiNET.ImGui.CollapsingHeader($"{descriptor.Label}（{descriptor.ValueType.Name}）##nested");
            DrawHoverTip(descriptor.HoverTip);
            if (!open) return PropertyFieldResult.Unchanged;

            ImGuiNET.ImGui.Indent(14f);
            try
            {
                foreach (IPropertyBinding member in nested.GetMemberBindings())
                {
                    PropertyFieldDescriptor memberDescriptor = member.Descriptor;
                    bool composite = memberDescriptor.Kind == PropertyFieldKind.Sequence
                                     || memberDescriptor.Kind == PropertyFieldKind.Nested;
                    if (composite)
                    {
                        if (nested.Depth + 1 < ScenePropertyReflection.MaxContainerDepth)
                        {
                            // 旧嵌套里子容器不重复 RowLabel，只画自己的 CollapsingHeader。
                            host.DrawValueOnly(member, PropertyFieldOptionsPresets.ForNestedMember(memberDescriptor));
                        }
                        else
                        {
                            ImGuiNET.ImGui.TextDisabled($"{memberDescriptor.Label}（容器/嵌套需专用面板）");
                        }
                    }
                    else
                    {
                        host.Draw(member, PropertyFieldOptionsPresets.ForNestedMember(memberDescriptor));
                    }
                }
            }
            finally
            {
                ImGuiNET.ImGui.Unindent(14f);
            }
            return PropertyFieldResult.Unchanged;
        }

        private static void DrawHoverTip(string? hoverTip)
        {
            if (string.IsNullOrEmpty(hoverTip)) return;
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("(?)");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip(hoverTip);
        }
    }
}
