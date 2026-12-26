using System;
using ImGuiNET;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 序列字段（builtin.sequence）：保留旧 CollapsingHeader（标签含元素数量）、缩进 14、
    /// 每行元素 + 「移除」、底部「+ 添加」。子元素经同一个 PropertyFieldHost 递归绘制；
    /// 增删/子字段写入由 ISequencePropertyBinding 整属性提交，不在控件里碰模型。
    /// </summary>
    public sealed class SequenceField : IPropertyFieldDrawer
    {
        public string Key => "builtin.sequence";

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null && descriptor.Kind == PropertyFieldKind.Sequence;

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            if (context.Binding is not ISequencePropertyBinding sequence || context.Host is not { } host)
            {
                ImGuiNET.ImGui.TextDisabled("（容器字段缺少结构化绑定）");
                return PropertyFieldResult.Unchanged;
            }

            PropertyFieldDescriptor descriptor = context.Descriptor;
            if (context.Options.ForceOpen)
                ImGuiNET.ImGui.SetNextItemOpen(true, ImGuiCond.Always);
            bool open = ImGuiNET.ImGui.CollapsingHeader($"{descriptor.Label}（{sequence.Count}）##seq");
            DrawHoverTip(descriptor.HoverTip);
            if (!open) return PropertyFieldResult.Unchanged;

            ImGuiNET.ImGui.Indent(14f);
            try
            {
                var elements = sequence.GetElementBindings();
                for (int i = 0; i < elements.Count; i++)
                {
                    IPropertyBinding child = elements[i];
                    PropertyFieldDescriptor childDescriptor = child.Descriptor;
                    ImGuiNET.ImGui.PushID("seq_el_" + i);
                    try
                    {
                        bool composite = childDescriptor.Kind == PropertyFieldKind.Sequence
                                         || childDescriptor.Kind == PropertyFieldKind.Nested;
                        if (composite && sequence.Depth + 1 >= ScenePropertyReflection.MaxContainerDepth)
                        {
                            ImGuiNET.ImGui.TextDisabled($"（{childDescriptor.ValueType.Name}）");
                        }
                        else
                        {
                            // 元素没有可见行标签；容器元素由自己的 Drawer 画折叠头。
                            host.DrawValueOnly(child, PropertyFieldOptionsPresets.ForSequenceElement(childDescriptor));
                        }

                        ImGuiNET.ImGui.SameLine();
                        string? actionLabel = sequence.GetElementActionLabel(i);
                        if (!string.IsNullOrEmpty(actionLabel))
                        {
                            if (ImGuiNET.ImGui.SmallButton(actionLabel!))
                            {
                                sequence.RunElementAction(i);
                                return PropertyFieldResult.Unchanged;
                            }
                            ImGuiNET.ImGui.SameLine();
                        }

                        if (ImGuiNET.ImGui.SmallButton("移除"))
                        {
                            sequence.RemoveElement(i);
                            return PropertyFieldResult.Unchanged;
                        }
                    }
                    finally
                    {
                        ImGuiNET.ImGui.PopID();
                    }
                }

                if (ImGuiNET.ImGui.SmallButton("+ 添加"))
                {
                    sequence.AddElement();
                    return PropertyFieldResult.Unchanged;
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
