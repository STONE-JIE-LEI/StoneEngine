using System;
using ImGuiNET;
using StoneEngine.Editor.UI;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// Canvas 九宫格四边输入的专用 Drawer：保留旧 DragInt 的「控件 + 右侧中文标签」外观
    /// （标签由 ImGui DragInt 自己画），数值语义/手势由 CanvasPropertyBinding 负责。
    /// </summary>
    public sealed class NineSliceCutField : IPropertyFieldDrawer
    {
        public const string DrawerKey = "canvas.nineSlice.cut";

        public string Key => DrawerKey;

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null
               && string.Equals(descriptor.CustomDrawerKey, DrawerKey, StringComparison.Ordinal);

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            int value = context.Value is int current ? current : 0;
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            bool changed = ImGuiNET.ImGui.DragInt($"{descriptor.Label}##{context.Id}", ref value,
                0.5f, (int)descriptor.Min, (int)descriptor.Max);
            bool deactivated = ImGuiNET.ImGui.IsItemDeactivatedAfterEdit();
            if (changed)
                return new PropertyFieldResult(value, true, FieldEditPhase.Preview, deactivated);
            if (deactivated)
                return PropertyFieldResult.EndGesture();
            return PropertyFieldResult.Unchanged;
        }
    }

    /// <summary>
    /// Canvas 九宫格中央填充模式：保留旧的三段 ButtonGroup（中央拉伸/中央平铺/中空），
    /// 点击变化走 Commit → CanvasCommitBinding.ExecuteImmediate → CommitProperty 单条快照。
    /// </summary>
    public sealed class NineSliceCenterField : IPropertyFieldDrawer
    {
        public const string DrawerKey = "canvas.nineSlice.center";
        private static readonly string[] Labels = { "中央拉伸", "中央平铺", "中空" };

        public string Key => DrawerKey;

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null
               && string.Equals(descriptor.CustomDrawerKey, DrawerKey, StringComparison.Ordinal);

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            int mode = context.Value is int current ? current : 0;
            int clicked = EditorUiKit.ButtonGroup(Labels, Labels.Length, mode);
            return clicked >= 0 && clicked != mode
                ? PropertyFieldResult.Commit(clicked)
                : PropertyFieldResult.Unchanged;
        }
    }
}
