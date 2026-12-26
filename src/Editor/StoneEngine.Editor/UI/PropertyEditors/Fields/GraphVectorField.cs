using System;
using ImGuiNET;
using StoneEngine.Editor.UI.Graph;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// Graph 条件行旧式向量编辑器：标签「值（N 维向量）」在上，X/Z 标签 + 两个 80px InputFloat 一行
    /// （与旧 DrawConditionValueEditor 完全同布局；step=0 不显示 +/- 按钮）；值为逗号分隔字符串。
    /// 只产出预览值/手势结束，不接触载荷与命令栈。
    /// </summary>
    public sealed class GraphVectorField : IPropertyFieldDrawer
    {
        public const string DrawerKey = "graph.condition.vector";
        private const string ActiveSlot = "graph.vector.active";

        public string Key => DrawerKey;

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null && descriptor.CustomDrawerKey == DrawerKey;

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            int components = descriptor.Kind switch
            {
                PropertyFieldKind.Vector2 => 2,
                PropertyFieldKind.Vector3 => 3,
                PropertyFieldKind.Vector4 => 4,
                _ => 0,
            };
            if (components == 0) return PropertyFieldResult.Unchanged;
            IFieldTransientState state = context.State ?? new FieldTransientState();
            string current = context.Value as string ?? string.Empty;
            Span<float> values = stackalloc float[4];
            GraphConditionList.TryParseVector(current, components, values);

            ImGuiNET.ImGui.TextDisabled($"值（{components} 维向量）");
            bool changed = false;
            bool anyActive = false;
            for (int c = 0; c < components; c++)
            {
                if ((c & 1) != 0) ImGuiNET.ImGui.SameLine();
                else ImGuiNET.ImGui.TextDisabled(GraphConditionList.ComponentLabel(c));
                float v = values[c];
                ImGuiNET.ImGui.SetNextItemWidth(80f);
                if (ImGuiNET.ImGui.InputFloat($"##cond_vv{c}", ref v, 0f, 0f, "%.4g"))
                {
                    values[c] = v;
                    changed = true;
                }
                if (ImGuiNET.ImGui.IsItemActive()) anyActive = true;
            }

            bool gestureEnded = FieldGestureState.Update(state, ActiveSlot, anyActive);
            if (changed)
            {
                string formatted = GraphConditionList.FormatVector(values, components);
                return new PropertyFieldResult(formatted, true, FieldEditPhase.Preview, gestureEnded);
            }
            return gestureEnded ? PropertyFieldResult.EndGesture() : PropertyFieldResult.Unchanged;
        }
    }
}
